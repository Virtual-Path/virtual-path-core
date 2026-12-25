"""IFC importer (IfcOpenShell): spatial hierarchy + tessellated products.

* Project / Site / Building / Storey / Space become metadata nodes (``project``, ``site``,
  ``building``, ``storey``, ``space``); contained products become ``component`` /
  ``assembly`` nodes.
* Products with a geometric representation are tessellated with ``ifcopenshell.geom`` in world
  coordinates, scaled from file units to millimetres and rotated from Z-up to Y-up.
* One material hint per product: the dominant surface style colour + transparency.
* Spatial containers (project/site/building/storey/space) carry no direct geometry; their
  triangle counts and bounding boxes aggregate their descendants.
"""

from __future__ import annotations

import math
from collections import Counter
from pathlib import Path
from typing import Any, Callable, Dict, List, Optional, Set, Tuple

import numpy as np

from .errors import DependencyMissingError, InvalidInputError
from .scene import ConversionResult, Geometry, MaterialHint, SceneNode
from .util import compute_vertex_normals, rgb_to_hex, zup_to_yup

ProgressFn = Callable[[str, float, str], None]

_KIND_BY_CLASS: Dict[str, str] = {
    "IfcProject": "project",
    "IfcSite": "site",
    "IfcBuilding": "building",
    "IfcBuildingStorey": "storey",
    "IfcSpace": "space",
    "IfcExternalSpatialElement": "region",
    "IfcExternalSpatialStructureElement": "region",
    "IfcElementAssembly": "assembly",
}

_SPATIAL_CLASSES = {
    "IfcProject",
    "IfcSite",
    "IfcBuilding",
    "IfcBuildingStorey",
    "IfcSpace",
    "IfcExternalSpatialElement",
    "IfcExternalSpatialStructureElement",
}

#: Products that never carry renderable geometry in an IFC model.
_NON_RENDERABLE_CLASSES = {
    "IfcOpeningElement",
    "IfcFeatureElementSubtraction",
    "IfcFeatureElementAddition",
    "IfcFeatureElement",
    "IfcGrid",
    "IfcAnnotation",
    "IfcProxy",
}

_INSTALL_HINT = (
    "Run: tools/cad-convert/.venv/Scripts/python.exe -m pip install -r tools/cad-convert/requirements-ifc.txt"
)


def _require_ifcopenshell():
    try:
        import ifcopenshell
        import ifcopenshell.geom
        import ifcopenshell.util.element  # noqa: F401
        import ifcopenshell.util.unit
    except ImportError as exc:  # pragma: no cover - exercised only without the optional dependency
        raise DependencyMissingError(
            "IFC converter dependency missing — pip install -r requirements-ifc.txt (ifcopenshell)",
            hint=_INSTALL_HINT,
        ) from exc
    return ifcopenshell


def _unit_label(unit_scale_m: float) -> str:
    known = [
        (0.001, "mm"),
        (0.01, "cm"),
        (0.1, "dm"),
        (1.0, "m"),
        (0.0254, "inch"),
        (0.3048, "ft"),
    ]
    for scale, label in known:
        if abs(unit_scale_m - scale) <= 1e-9 * max(1.0, scale):
            return label
    return f"custom({unit_scale_m:g} m)"


def _element_name(element: Any) -> str:
    try:
        name = element.Name
        if name:
            return str(name)
    except Exception:
        pass
    try:
        return f"{element.is_a()} #{element.id()}"
    except Exception:
        return element.is_a()


def _direct_children(element: Any) -> List[Any]:
    children: List[Any] = []
    seen: Set[int] = set()

    def add(child: Any) -> None:
        try:
            key = child.id()
        except Exception:
            key = id(child)
        if key not in seen:
            seen.add(key)
            children.append(child)

    try:
        for rel in getattr(element, "IsDecomposedBy", ()) or ():
            for child in rel.RelatedObjects or ():
                add(child)
    except Exception:
        pass
    try:
        for rel in getattr(element, "ContainsElements", ()) or ():
            for child in rel.RelatedElements or ():
                add(child)
    except Exception:
        pass
    return children


def _material_hint(geometry: Any, face_count: int) -> Optional[MaterialHint]:
    materials = list(getattr(geometry, "materials", []) or [])
    if not materials:
        return None
    index = 0
    ids = list(getattr(geometry, "material_ids", []) or [])
    if len(ids) == face_count and ids:
        counts = Counter(int(i) for i in ids)
        index = counts.most_common(1)[0][0]
    if index < 0 or index >= len(materials):
        index = 0
    material = materials[index]
    try:
        colour = material.diffuse
        r = float(colour.r())
        g = float(colour.g())
        b = float(colour.b())
    except Exception:
        return None
    if not all(math.isfinite(v) for v in (r, g, b)):
        return None
    hex_color = rgb_to_hex((r * 255.0, g * 255.0, b * 255.0))
    opacity = 1.0
    try:
        if material.has_transparency():
            transparency = float(material.transparency)
            if math.isfinite(transparency):
                opacity = max(0.0, min(1.0, 1.0 - transparency))
    except Exception:
        pass
    try:
        name = str(material.name or "")
    except Exception:
        name = ""
    return MaterialHint(name=name or "IFC material", base_color=hex_color, opacity=opacity)


def convert_ifc(
    path: Path,
    deflection: float = 1.0,
    progress: Optional[ProgressFn] = None,
) -> ConversionResult:
    ifcopenshell = _require_ifcopenshell()
    path = Path(path)

    def report(stage: str, value: float, message: str) -> None:
        if progress is not None:
            progress(stage, value, message)

    report("parse", 0.08, "Reading IFC model")
    try:
        model = ifcopenshell.open(str(path))
    except Exception as exc:
        raise InvalidInputError(f"Unable to read IFC file '{path.name}': {exc}") from exc

    warnings: List[str] = []
    try:
        unit_scale_m = float(ifcopenshell.util.unit.calculate_unit_scale(model))
    except Exception:
        unit_scale_m = 1.0
        warnings.append("IFC project unit could not be determined; file units were assumed to be metres.")
    if not math.isfinite(unit_scale_m) or unit_scale_m <= 0:
        unit_scale_m = 1.0
    to_mm = unit_scale_m * 1000.0
    source_units = _unit_label(unit_scale_m)

    settings = ifcopenshell.geom.settings()
    try:
        settings.set(settings.USE_WORLD_COORDS, True)
    except Exception:
        pass
    try:
        settings.set(settings.WELD_VERTICES, True)
    except Exception:
        pass
    setting_names = set(settings.setting_names())
    if "mesher-linear-deflection" in setting_names:
        try:
            settings.set("mesher-linear-deflection", max(1e-5, float(deflection) / to_mm))
        except Exception:
            pass
    if "mesher-angular-deflection" in setting_names:
        try:
            settings.set("mesher-angular-deflection", 0.35)
        except Exception:
            pass

    report("parse", 0.15, "Building IFC spatial hierarchy")
    used_ids: Set[str] = set()
    warnings_from_elements: List[str] = []
    warning_counter = Counter()
    product_counter = {"considered": 0, "with_geometry": 0}
    visited_elements: Set[int] = set()

    def make_id(element: Any) -> str:
        guid = ""
        try:
            guid = str(element.GlobalId or "")
        except Exception:
            guid = ""
        base = f"ifc:{guid}" if guid else f"ifc:{element.is_a()}#{element.id()}"
        candidate = base
        suffix = 1
        while candidate in used_ids:
            suffix += 1
            candidate = f"{base}#{suffix}"
        used_ids.add(candidate)
        return candidate

    def tessellate(element: Any, node: SceneNode) -> None:
        try:
            shape = ifcopenshell.geom.create_shape(settings, element)
            geometry = shape.geometry
            verts = np.asarray(geometry.verts, dtype=np.float64).reshape(-1, 3)
            faces = np.asarray(geometry.faces, dtype=np.int64).reshape(-1, 3)
        except Exception as exc:
            product_counter["considered"] += 1
            warning_counter["tessellation_failed"] += 1
            if len(warnings_from_elements) < 25:
                warnings_from_elements.append(
                    f"IFC {element.is_a()} '{node.name}' ({node.source_id}) could not be tessellated: {exc}"
                )
            return
        product_counter["considered"] += 1
        if verts.size == 0 or faces.size == 0:
            return
        positions = zup_to_yup(verts * to_mm)
        indices = faces.astype(np.uint32).reshape(-1, 3)
        normals = compute_vertex_normals(positions, indices.reshape(-1))
        node.geometry = Geometry(positions=positions, indices=indices, normals=normals)
        node.material = _material_hint(geometry, len(indices))
        product_counter["with_geometry"] += 1

    def build(element: Any) -> Optional[SceneNode]:
        try:
            express_id = element.id()
        except Exception:
            return None
        if express_id in visited_elements:
            return None
        visited_elements.add(express_id)

        class_name = element.is_a()
        if class_name in _NON_RENDERABLE_CLASSES:
            return None
        node = SceneNode(
            id=make_id(element),
            name=_element_name(element),
            kind=_KIND_BY_CLASS.get(class_name, "component"),
            source_id=f"{class_name}#{express_id}",
            class_name=class_name,
        )

        if class_name in _SPATIAL_CLASSES:
            # Spatial nodes are pure containers; products attached below them are tessellated.
            for child in _direct_children(element):
                child_node = build(child)
                if child_node is not None:
                    node.children.append(child_node)
            return node

        # Product element: geometry-bearing if it has a representation; type-level decomposition
        # (e.g. IfcElementAssembly -> parts) still recurses so parts keep their own geometry.
        if getattr(element, "Representation", None) is not None and class_name not in _NON_RENDERABLE_CLASSES:
            tessellate(element, node)
        for child in _direct_children(element):
            child_node = build(child)
            if child_node is not None:
                node.children.append(child_node)
        return node

    root = SceneNode(
        id="root",
        name=path.stem or "IFC",
        kind="root",
        source_id=f"ifc:{path.stem}",
        class_name="IFC",
    )

    projects = list(model.by_type("IfcProject"))
    if not projects:
        warnings.append("The IFC model has no IfcProject; products were attached directly to the root node.")
    for project in projects:
        project_node = build(project)
        if project_node is not None:
            root.children.append(project_node)

    # Products outside any spatial container would be lost otherwise: attach them to the root.
    orphans: List[SceneNode] = []
    total_products = 0
    for product in model.by_type("IfcProduct"):
        if product.is_a() in _SPATIAL_CLASSES or product.is_a() in _NON_RENDERABLE_CLASSES:
            continue
        total_products += 1
        if product.id() in visited_elements:
            continue
        if getattr(product, "Representation", None) is None:
            continue
        orphan_node = build(product)
        if orphan_node is not None:
            orphans.append(orphan_node)
    if orphans:
        for orphan in orphans:
            root.children.append(orphan)
        warnings.append(
            f"{len(orphans)} IFC product(s) were not contained in a spatial structure and were attached to the root node."
        )

    report("convert", 0.80, "IFC tessellation complete")
    if warning_counter:
        warnings.extend(warnings_from_elements)
        if warning_counter["tessellation_failed"] > len(warnings_from_elements):
            warnings.append(
                f"... and {warning_counter['tessellation_failed'] - len(warnings_from_elements)} more tessellation failure(s)."
            )
    if total_products == 0:
        warnings.append("The IFC model contains no product elements.")
    elif product_counter["with_geometry"] == 0:
        warnings.append("No IFC product produced triangle geometry; check that the model has geometric representations.")

    return ConversionResult(
        source_format="ifc",
        source_units=source_units,
        source_unit_scale_to_mm=float(to_mm),
        root=root,
        deflection=float(deflection),
        warnings=warnings,
        block_placeholders=[],
        layers=[],
        entities=int(total_products),
        skipped_entities=int(max(0, total_products - product_counter["with_geometry"])),
    )
