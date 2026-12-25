"""STEP importer (OpenCASCADE via ``cadquery-ocp``): XCAF names / colours / layers / assembly tree.

The file is read with ``STEPCAFControl_Reader`` into an XCAF document. Product names, surface
colours and layer assignments come from the XCAF tools; assemblies are traversed recursively and
component placements accumulated. Each leaf shape is tessellated with ``BRepMesh_IncrementalMesh``
(deflection in millimetres), transformed to world coordinates, converted from Z-up to Y-up and
emitted as one glTF mesh per component.

OCCT converts STEP length units to the cascade unit (set to millimetres below), so the output is
always millimetres. Source units are still detected from the file text for the metadata.
"""

from __future__ import annotations

import re
from pathlib import Path
from typing import Any, Callable, Dict, List, Optional, Tuple

import numpy as np

from .errors import DependencyMissingError, InvalidInputError
from .scene import ConversionResult, Geometry, MaterialHint, SceneNode
from .util import compute_vertex_normals, rgb_to_hex, zup_to_yup

ProgressFn = Callable[[str, float, str], None]

_INSTALL_HINT = (
    "Run: tools/cad-convert/.venv/Scripts/python.exe -m pip install -r tools/cad-convert/requirements-step.txt"
)

_DEFAULT_STEP_COLOR = "#b4bcc8"


def _require_ocp() -> Dict[str, Any]:
    """Import the OpenCASCADE bindings lazily so DXF-only installs keep working."""
    try:
        from OCP.BRep import BRep_Tool
        from OCP.BRepMesh import BRepMesh_IncrementalMesh
        from OCP.IFSelect import IFSelect_RetDone
        from OCP.Interface import Interface_Static
        from OCP.Quantity import Quantity_Color
        from OCP.STEPCAFControl import STEPCAFControl_Reader
        from OCP.TCollection import TCollection_ExtendedString
        from OCP.TDataStd import TDataStd_Name
        from OCP.TDF import TDF_Label
        from OCP.TDocStd import TDocStd_Document
        from OCP.TopAbs import TopAbs_FACE, TopAbs_REVERSED
        from OCP.TopExp import TopExp_Explorer
        from OCP.TopLoc import TopLoc_Location
        from OCP.TopoDS import TopoDS, TopoDS_Shape
        from OCP.XCAFDoc import (
            XCAFDoc_ColorCurv,
            XCAFDoc_ColorGen,
            XCAFDoc_ColorSurf,
            XCAFDoc_DocumentTool,
        )
    except ImportError as exc:
        raise DependencyMissingError(
            "STEP converter dependency missing — pip install -r requirements-step.txt (cadquery-ocp)",
            hint=_INSTALL_HINT,
        ) from exc

    label_sequence_cls: Any = None
    try:
        from OCP.collections import Sequence_TDF_Label as label_sequence_cls  # type: ignore[no-redef]
    except Exception:
        try:
            from OCP.TDF import TDF_LabelSequence as label_sequence_cls  # type: ignore[no-redef]
        except Exception as exc:  # pragma: no cover - only for unusual OCP builds
            raise DependencyMissingError(
                "STEP converter dependency is unusable: TDF label sequence type not found in OCP.",
                hint=_INSTALL_HINT,
            ) from exc

    return {
        "BRep_Tool": BRep_Tool,
        "BRepMesh_IncrementalMesh": BRepMesh_IncrementalMesh,
        "IFSelect_RetDone": IFSelect_RetDone,
        "Interface_Static": Interface_Static,
        "Quantity_Color": Quantity_Color,
        "STEPCAFControl_Reader": STEPCAFControl_Reader,
        "TCollection_ExtendedString": TCollection_ExtendedString,
        "TDataStd_Name": TDataStd_Name,
        "TDF_Label": TDF_Label,
        "TDocStd_Document": TDocStd_Document,
        "TopAbs_FACE": TopAbs_FACE,
        "TopAbs_REVERSED": TopAbs_REVERSED,
        "TopExp_Explorer": TopExp_Explorer,
        "TopLoc_Location": TopLoc_Location,
        "TopoDS": TopoDS,
        "TopoDS_Shape": TopoDS_Shape,
        "XCAFDoc_ColorCurv": XCAFDoc_ColorCurv,
        "XCAFDoc_ColorGen": XCAFDoc_ColorGen,
        "XCAFDoc_ColorSurf": XCAFDoc_ColorSurf,
        "XCAFDoc_DocumentTool": XCAFDoc_DocumentTool,
        "LabelSequence": label_sequence_cls,
    }


def _detect_step_units(text: str) -> Tuple[str, float]:
    """Best-effort source length unit detection from the STEP file text."""
    upper = text.upper()
    if re.search(r"CONVERSION_BASED_UNIT\s*\(\s*'INCH'", upper):
        return "inch", 25.4
    if re.search(r"CONVERSION_BASED_UNIT\s*\(\s*'FOOT'", upper):
        return "ft", 304.8
    if re.search(r"CONVERSION_BASED_UNIT\s*\(\s*'YARD'", upper):
        return "yd", 914.4
    si = re.search(r"SI_UNIT\s*\(\s*([^,]+?)\s*,\s*\.METRE\.\s*\)", upper)
    if si:
        prefix = si.group(1).strip()
        table = {
            ".MILLI.": ("mm", 1.0),
            ".CENTI.": ("cm", 10.0),
            ".DECI.": ("dm", 100.0),
            "$": ("m", 1000.0),
            ".MICRO.": ("um", 0.001),
            ".KILO.": ("km", 1000000.0),
        }
        if prefix in table:
            return table[prefix]
    return "unknown", 1.0


def _matrix_from_trsf(trsf: Any) -> np.ndarray:
    """4x4 homogeneous matrix from a gp_Trsf."""
    m = np.eye(4, dtype=np.float64)
    for row in range(1, 4):
        for col in range(1, 5):
            m[row - 1, col - 1] = float(trsf.Value(row, col))
    return m


def _label_name(label: Any, name_cls: Any) -> str:
    try:
        attr = name_cls()
        if label.FindAttribute(name_cls.GetID_s(), attr):
            return str(attr.Get().ToExtString() or "").strip()
    except Exception:
        pass
    return ""


def _clean_name(name: str, fallback: str) -> str:
    name = (name or "").strip()
    if not name:
        return fallback
    if name.lower().startswith("open cascade step translator"):
        return fallback
    return name


def _label_entry(label: Any) -> str:
    try:
        from OCP.TDF import TDF_Tool

        entry = TDF_Tool.Entry_s(label)
        if entry:
            return str(entry)
    except Exception:
        pass
    try:
        return f"tag{label.Tag()}"
    except Exception:
        return "0"


def convert_step(
    path: Path,
    deflection: float = 1.0,
    progress: Optional[ProgressFn] = None,
) -> ConversionResult:
    ocp = _require_ocp()
    path = Path(path)

    def report(stage: str, value: float, message: str) -> None:
        if progress is not None:
            progress(stage, value, message)

    warnings: List[str] = []
    try:
        head = path.open("rb").read(2 * 1024 * 1024)
    except OSError as exc:
        raise InvalidInputError(f"Unable to read STEP file '{path.name}': {exc}") from exc
    text = head.decode("latin-1", errors="replace")
    source_units, unit_scale_mm = _detect_step_units(text)
    if source_units == "unknown":
        warnings.append(
            "STEP length unit could not be recognised in the file header; OpenCASCADE unit conversion to millimetres was applied."
        )

    report("parse", 0.10, "Reading STEP file")
    try:
        doc = ocp["TDocStd_Document"](ocp["TCollection_ExtendedString"]("XmlOcaf"))
        reader = ocp["STEPCAFControl_Reader"]()
        reader.SetNameMode(True)
        reader.SetColorMode(True)
        reader.SetLayerMode(True)
        try:
            ocp["Interface_Static"].SetCVal_s("xstep.cascade.unit", "MM")
        except Exception:
            pass
        status = reader.ReadFile(str(path))
        if status != ocp["IFSelect_RetDone"]:
            raise InvalidInputError(
                f"Unable to read STEP file '{path.name}': OpenCASCADE returned status {status}."
            )
        if not reader.Transfer(doc):
            raise InvalidInputError(f"Unable to transfer STEP file '{path.name}' into the XCAF document.")
    except InvalidInputError:
        raise
    except Exception as exc:
        raise InvalidInputError(f"Unable to read STEP file '{path.name}': {exc}") from exc

    report("parse", 0.25, "Traversing STEP assembly tree")
    shape_tool = ocp["XCAFDoc_DocumentTool"].ShapeTool_s(doc.Main())
    color_tool = ocp["XCAFDoc_DocumentTool"].ColorTool_s(doc.Main())
    layer_tool = ocp["XCAFDoc_DocumentTool"].LayerTool_s(doc.Main())
    seq_cls = ocp["LabelSequence"]
    label_cls = ocp["TDF_Label"]
    shape_cls = ocp["TopoDS_Shape"]
    face_fn = getattr(ocp["TopoDS"], "Face_s", None) or getattr(ocp["TopoDS"], "Face")
    tri_fn = getattr(ocp["BRep_Tool"], "Triangulation_s", None) or getattr(ocp["BRep_Tool"], "Triangulation")
    colour_types = (ocp["XCAFDoc_ColorGen"], ocp["XCAFDoc_ColorSurf"], ocp["XCAFDoc_ColorCurv"])

    color_cache: Dict[str, Optional[str]] = {}
    layer_stats: Dict[str, Dict[str, Any]] = {}
    node_counter = {"value": 0}
    triangle_total = {"value": 0}
    failures = {"count": 0}
    warnings_from_shapes: List[str] = []

    def get_shape(label: Any) -> Optional[Any]:
        shape = shape_cls()
        try:
            if shape_tool.GetShape_s(label, shape) and not shape.IsNull():
                return shape
        except Exception:
            pass
        return None

    def find_color(shape: Optional[Any]) -> Optional[str]:
        if shape is None:
            return None
        key = None
        try:
            key = str(shape.TShape().this)
        except Exception:
            key = None
        if key is not None and key in color_cache:
            return color_cache[key]
        colour = ocp["Quantity_Color"]()
        result: Optional[str] = None
        for colour_type in colour_types:
            try:
                if color_tool.GetColor(shape, colour_type, colour):
                    result = rgb_to_hex((colour.Red() * 255.0, colour.Green() * 255.0, colour.Blue() * 255.0))
                    break
            except Exception:
                continue
        if key is not None:
            color_cache[key] = result
        return result

    def layer_names(label: Any) -> List[str]:
        names: List[str] = []
        try:
            seq = seq_cls()
            if layer_tool.GetLayers(label, seq):
                for i in range(1, seq.Length() + 1):
                    name = _label_name(seq.Value(i), ocp["TDataStd_Name"])
                    if name and name not in names:
                        names.append(name)
        except Exception:
            pass
        return names

    def tessellate(shape: Any, node: SceneNode) -> None:
        try:
            ocp["BRepMesh_IncrementalMesh"](shape, float(deflection), False, 0.35, True)
        except Exception as exc:
            failures["count"] += 1
            if len(warnings_from_shapes) < 20:
                warnings_from_shapes.append(f"STEP shape '{node.name}' could not be meshed: {exc}")
            return
        all_positions: List[np.ndarray] = []
        all_indices: List[np.ndarray] = []
        vertex_offset = 0
        explorer = ocp["TopExp_Explorer"](shape, ocp["TopAbs_FACE"])
        while explorer.More():
            try:
                face = face_fn(explorer.Current())
                location = ocp["TopLoc_Location"]()
                triangulation = tri_fn(face, location)
                if triangulation is None:
                    raise ValueError("face has no triangulation")
                nodes = int(triangulation.NbNodes())
                triangles = int(triangulation.NbTriangles())
                if nodes > 0 and triangles > 0:
                    local = np.empty((nodes, 3), dtype=np.float64)
                    for i in range(nodes):
                        point = triangulation.Node(i + 1)
                        local[i, 0] = point.X()
                        local[i, 1] = point.Y()
                        local[i, 2] = point.Z()
                    matrix = _matrix_from_trsf(location.Transformation())
                    world = local @ matrix[:3, :3].T + matrix[:3, 3]
                    tris = np.empty((triangles, 3), dtype=np.int64)
                    reversed_face = face.Orientation() == ocp["TopAbs_REVERSED"]
                    for t in range(triangles):
                        tri = triangulation.Triangle(t + 1)
                        try:
                            values = tri.Get()
                            i1, i2, i3 = int(values[0]), int(values[1]), int(values[2])
                        except Exception:
                            i1, i2, i3 = int(tri.Value(1)), int(tri.Value(2)), int(tri.Value(3))
                        if reversed_face:
                            i2, i3 = i3, i2
                        tris[t, 0] = i1 - 1
                        tris[t, 1] = i2 - 1
                        tris[t, 2] = i3 - 1
                    all_positions.append(world)
                    all_indices.append(tris + vertex_offset)
                    vertex_offset += nodes
            except Exception as exc:
                failures["count"] += 1
                if len(warnings_from_shapes) < 20:
                    warnings_from_shapes.append(f"STEP face of '{node.name}' could not be tessellated: {exc}")
            finally:
                explorer.Next()
        if not all_positions:
            return
        positions_zup = np.concatenate(all_positions, axis=0)
        indices = np.concatenate(all_indices, axis=0).astype(np.uint32).reshape(-1, 3)
        positions = zup_to_yup(positions_zup)
        normals = compute_vertex_normals(positions, indices)
        node.geometry = Geometry(positions=positions, indices=indices, normals=normals)
        tri_count = int(len(indices))
        triangle_total["value"] += tri_count
        if node.layer:
            entry = layer_stats.setdefault(
                node.layer,
                {"name": node.layer, "color": _DEFAULT_STEP_COLOR, "visible": True, "entityCount": 0, "triangleCount": 0},
            )
            entry["entityCount"] += 1
            entry["triangleCount"] += tri_count

    def next_node_id(parent_id: Optional[str]) -> str:
        index = node_counter["value"]
        node_counter["value"] += 1
        return f"step:{index}" if parent_id is None else f"{parent_id}.{index}"

    def build_label(
        label: Any,
        parent_id: Optional[str],
        parent_location: Any,
        inherited_color: Optional[str],
        depth: int,
        fallback_name: str,
    ) -> Optional[SceneNode]:
        if depth > 64:
            return None
        raw_name = _label_name(label, ocp["TDataStd_Name"])
        entry = _label_entry(label)
        try:
            is_assembly = bool(shape_tool.IsAssembly_s(label))
        except Exception:
            is_assembly = False

        if is_assembly:
            components = seq_cls()
            try:
                shape_tool.GetComponents_s(label, components)
            except Exception:
                components = None
            child_count = int(components.Length()) if components is not None else 0
            node_id = next_node_id(parent_id)
            node = SceneNode(
                id=node_id,
                name=_clean_name(raw_name, fallback_name),
                kind="assembly",
                source_id=f"step:{entry}",
                class_name="Assembly",
                layer=(layer_names(label) or [None])[0],
            )
            own_color = find_color(get_shape(label)) or inherited_color
            if components is not None:
                for i in range(1, child_count + 1):
                    comp_label = components.Value(i)
                    ref_label = label_cls()
                    try:
                        resolved = shape_tool.GetReferredShape_s(comp_label, ref_label)
                    except Exception:
                        resolved = False
                    if not resolved:
                        ref_label = comp_label
                    try:
                        comp_location = shape_tool.GetLocation_s(comp_label)
                    except Exception:
                        comp_location = ocp["TopLoc_Location"]()
                    combined = parent_location.Multiplied(comp_location)
                    comp_color = find_color(get_shape(comp_label)) or own_color
                    child = build_label(
                        ref_label,
                        node_id,
                        combined,
                        comp_color,
                        depth + 1,
                        f"{node.name} component {i}" if node.name else f"Component {i}",
                    )
                    if child is not None:
                        node.children.append(child)
            return node

        shape = get_shape(label)
        if shape is None:
            return None
        if not parent_location.IsIdentity():
            try:
                shape = shape.Moved(parent_location)
            except Exception:
                pass
        node_id = next_node_id(parent_id)
        node = SceneNode(
            id=node_id,
            name=_clean_name(raw_name, fallback_name),
            kind="component",
            source_id=f"step:{entry}",
            class_name="Component",
            layer=(layer_names(label) or [None])[0],
        )
        # Surface colour on the label, then inherited assembly colour, then the default grey.
        color = find_color(get_shape(label)) or find_color(shape) or inherited_color or _DEFAULT_STEP_COLOR
        node.material = MaterialHint(name=node.name or "STEP material", base_color=color)
        tessellate(shape, node)
        return node

    root = SceneNode(
        id="root",
        name=path.stem or "STEP",
        kind="root",
        source_id=f"step:{path.name}",
        class_name="STEP",
    )

    free_labels = seq_cls()
    try:
        shape_tool.GetFreeShapes(free_labels)
    except Exception as exc:
        raise InvalidInputError(f"Unable to enumerate STEP shapes in '{path.name}': {exc}") from exc
    total_free = int(free_labels.Length())
    if total_free == 0:
        warnings.append("The STEP file contains no shapes.")
    identity = ocp["TopLoc_Location"]()
    for i in range(1, total_free + 1):
        label = free_labels.Value(i)
        fallback = path.stem if total_free == 1 else f"{path.stem} ({i})"
        node = build_label(label, None, identity, None, 0, fallback)
        if node is not None:
            root.children.append(node)
        report("tessellate", 0.30 + 0.55 * (i / max(1, total_free)), f"Tessellated STEP shape {i}/{total_free}")

    report("tessellate", 0.85, "STEP tessellation complete")
    if warnings_from_shapes:
        warnings.extend(warnings_from_shapes)
    if failures["count"] > len(warnings_from_shapes):
        warnings.append(f"{failures['count'] - len(warnings_from_shapes)} additional STEP tessellation error(s) occurred.")
    if total_free and triangle_total["value"] == 0 and not warnings:
        warnings.append("No triangle geometry could be generated from the STEP file.")

    layers_json = [layer_stats[name] for name in layer_stats]
    return ConversionResult(
        source_format="step",
        source_units=source_units,
        source_unit_scale_to_mm=unit_scale_mm,
        root=root,
        deflection=float(deflection),
        warnings=warnings,
        block_placeholders=[],
        layers=layers_json,
        entities=int(node_counter["value"]),
        skipped_entities=int(failures["count"]),
    )
