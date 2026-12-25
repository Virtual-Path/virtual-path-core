"""DXF importer (ezdxf): 2D floor plans -> flat ribbon/fill geometry at Y = 0.

* Layers become nodes with their ACI / true colour as material hint.
* LINE, (LW)POLYLINE, CIRCLE, ARC, ELLIPSE, SPLINE, HATCH boundaries are flattened to
  polylines and extruded into thin ribbons so they stay visible in a 3D viewer.
* SOLID, TRACE and 3DFACE become filled triangles.
* TEXT / MTEXT are recorded as annotations (metadata only, no glyph geometry).
* Block INSERTs are NOT expanded: they become placeholder nodes plus a flat
  ``blockPlaceholders`` list for the M8 equipment-placeholder alignment.
"""

from __future__ import annotations

import math
from collections import Counter
from pathlib import Path
from typing import Any, Callable, Dict, List, Optional, Tuple

import numpy as np

from .errors import DependencyMissingError, InvalidInputError
from .scene import ConversionResult, Geometry, MaterialHint, SceneNode
from .util import (
    bbox_of_points,
    clean_float,
    compute_vertex_normals,
    normalize_hex,
    rgb_to_hex,
    zup_to_yup,
)

ProgressFn = Callable[[str, float, str], None]

#: DXF $INSUNITS -> (unit name, millimetres per unit). Codes follow the DXF reference.
_INSUNITS: Dict[int, Tuple[str, float]] = {
    1: ("inch", 25.4),
    2: ("ft", 304.8),
    3: ("mi", 1609344.0),
    4: ("mm", 1.0),
    5: ("cm", 10.0),
    6: ("m", 1000.0),
    7: ("km", 1000000.0),
    8: ("microinch", 0.0000254),
    9: ("mil", 0.0254),
    10: ("yd", 914.4),
    11: ("angstrom", 1e-7),
    12: ("nm", 1e-6),
    13: ("um", 0.001),
    14: ("dm", 100.0),
    15: ("dam", 10000.0),
    16: ("hm", 100000.0),
    17: ("gm", 1e12),
    20: ("parsec", 3.0856775814913673e19),
    21: ("us_survey_ft", 304.8006096012192),
    22: ("us_survey_inch", 25.400050800101603),
    23: ("us_survey_yd", 914.4018288036576),
    24: ("us_survey_mile", 1609347.2186944373),
}

#: Ribbon width as a fraction of the drawing diagonal, clamped to [1, 30] mm.
_STROKE_FRACTION = 0.002
_STROKE_MIN_MM = 1.0
_STROKE_MAX_MM = 30.0

_CURVE_TYPES = {"LINE", "LWPOLYLINE", "POLYLINE", "CIRCLE", "ARC", "ELLIPSE", "SPLINE"}
_FILL_TYPES = {"SOLID", "TRACE", "3DFACE"}
_TEXT_TYPES = {"TEXT", "MTEXT"}
_ANNOTATION_ONLY_TYPES = {
    "DIMENSION",
    "LEADER",
    "MLEADER",
    "MULTILEADER",
    "ATTDEF",
    "ATTRIB",
    "POINT",
    "VIEWPORT",
    "XLINE",
    "RAY",
    "IMAGE",
    "WIPEOUT",
    "OLE2FRAME",
    "ACAD_TABLE",
    "TOLERANCE",
}


def _require_ezdxf():
    try:
        import ezdxf  # noqa: F401
        from ezdxf import colors as ezcolors  # noqa: F401
        from ezdxf import path as ezpath  # noqa: F401
    except ImportError as exc:  # pragma: no cover - exercised only without deps
        raise DependencyMissingError(
            "DXF converter dependency missing — pip install -r requirements.txt (ezdxf)",
            hint="Run: tools/cad-convert/.venv/Scripts/python.exe -m pip install -r tools/cad-convert/requirements.txt",
        ) from exc
    import ezdxf
    from ezdxf import colors as ezcolors
    from ezdxf import path as ezpath

    return ezdxf, ezcolors, ezpath


def _layer_hex(layer: Any, ezcolors: Any) -> str:
    rgb = None
    try:
        rgb = layer.rgb
    except Exception:
        rgb = None
    if rgb is None:
        try:
            aci = abs(int(layer.dxf.get("color", 7) or 7))
            if aci < 1 or aci > 255:
                aci = 7
            rgb = ezcolors.aci2rgb(aci)
        except Exception:
            rgb = (180, 188, 200)
    return normalize_hex(rgb_to_hex(rgb))


def _layer_visible(layer: Any) -> bool:
    try:
        if layer.is_off():
            return False
        if layer.is_frozen():
            return False
    except Exception:
        pass
    return True


def _path_points(path_obj: Any, ezpath: Any, flatten_mm: float) -> np.ndarray:
    pts = [(float(v.x), float(v.y), float(v.z)) for v in path_obj.flattening(flatten_mm, segments=4)]
    return np.asarray(pts, dtype=np.float64).reshape(-1, 3)


def _ribbon(points: np.ndarray, width: float) -> Tuple[np.ndarray, np.ndarray]:
    """Extrude a 3D polyline (DXF frame) into a flat ribbon of ``width`` mm (XY plane)."""
    pts = np.asarray(points, dtype=np.float64).reshape(-1, 3)
    if len(pts) < 2:
        return np.zeros((0, 3)), np.zeros((0, 3), dtype=np.uint32)
    cleaned = [pts[0]]
    for p in pts[1:]:
        if float(np.linalg.norm(p - cleaned[-1])) > 1e-9:
            cleaned.append(p)
    if len(cleaned) < 2:
        return np.zeros((0, 3)), np.zeros((0, 3), dtype=np.uint32)
    hw = width * 0.5
    positions: List[Tuple[float, float, float]] = []
    indices: List[Tuple[int, int, int]] = []
    for a, b in zip(cleaned[:-1], cleaned[1:]):
        dx = b[0] - a[0]
        dy = b[1] - a[1]
        seg = math.hypot(dx, dy)
        if seg < 1e-9:
            continue
        nx = -dy / seg * hw
        ny = dx / seg * hw
        base = len(positions)
        # A = a - n, B = a + n, C = b + n, D = b - n; CCW when seen from +Z.
        positions.extend(
            [
                (a[0] - nx, a[1] - ny, a[2]),
                (a[0] + nx, a[1] + ny, a[2]),
                (b[0] + nx, b[1] + ny, b[2]),
                (b[0] - nx, b[1] - ny, b[2]),
            ]
        )
        indices.append((base, base + 3, base + 2))
        indices.append((base, base + 2, base + 1))
    if not indices:
        return np.zeros((0, 3)), np.zeros((0, 3), dtype=np.uint32)
    return np.asarray(positions, dtype=np.float64), np.asarray(indices, dtype=np.uint32)


def _fan_triangles(points: np.ndarray) -> Tuple[np.ndarray, np.ndarray]:
    """Triangulate a convex (or mildly concave) planar polygon as a fan, forcing +Z winding."""
    pts = np.asarray(points, dtype=np.float64).reshape(-1, 3)
    if len(pts) < 3:
        return np.zeros((0, 3)), np.zeros((0, 3), dtype=np.uint32)
    # Drop the duplicate closing vertex of closed polygons.
    if len(pts) > 3 and float(np.linalg.norm(pts[0] - pts[-1])) < 1e-9:
        pts = pts[:-1]
    if len(pts) < 3:
        return np.zeros((0, 3)), np.zeros((0, 3), dtype=np.uint32)
    area = 0.0
    for i in range(len(pts)):
        a = pts[i]
        b = pts[(i + 1) % len(pts)]
        area += a[0] * b[1] - b[0] * a[1]
    if abs(area) < 1e-12:
        return np.zeros((0, 3)), np.zeros((0, 3), dtype=np.uint32)
    order = list(range(len(pts)))
    if area < 0:
        order.reverse()
    idx = []
    for i in range(1, len(order) - 1):
        idx.append((order[0], order[i], order[i + 1]))
    return pts, np.asarray(idx, dtype=np.uint32)


def _combine(parts: List[Tuple[np.ndarray, np.ndarray]]) -> Optional[Geometry]:
    positions: List[np.ndarray] = []
    indices: List[np.ndarray] = []
    offset = 0
    for pos, idx in parts:
        if pos.size == 0 or idx.size == 0:
            continue
        positions.append(pos)
        indices.append(idx.astype(np.int64) + offset)
        offset += len(pos)
    if not positions:
        return None
    all_pos = np.concatenate(positions, axis=0)
    all_idx = np.concatenate(indices, axis=0).reshape(-1, 3)
    yup = zup_to_yup(all_pos)
    normals = compute_vertex_normals(yup, all_idx)
    return Geometry(positions=yup, indices=all_idx.astype(np.uint32), normals=normals)


def convert_dxf(
    path: Path,
    deflection: float = 1.0,
    progress: Optional[ProgressFn] = None,
) -> ConversionResult:
    ezdxf, ezcolors, ezpath = _require_ezdxf()
    path = Path(path)

    def report(stage: str, value: float, message: str) -> None:
        if progress is not None:
            progress(stage, value, message)

    report("parse", 0.10, "Reading DXF")
    try:
        doc = ezdxf.readfile(str(path))
    except Exception as exc:  # ezdxf.DXFError and friends
        raise InvalidInputError(f"Unable to read DXF file '{path.name}': {exc}") from exc

    warnings: List[str] = []
    insunits = 0
    try:
        insunits = int(doc.header.get("$INSUNITS", 0) or 0)
    except Exception:
        insunits = 0
    if insunits in _INSUNITS:
        source_units, unit_scale = _INSUNITS[insunits]
    else:
        source_units, unit_scale = "unitless", 1.0
        warnings.append(
            f"DXF $INSUNITS is {insunits} (unitless/unknown); drawing units were assumed to be millimetres."
        )
    flatten_mm = max(0.05, min(50.0, float(deflection)))
    flatten_drawing = flatten_mm / unit_scale

    # ---- layer table ------------------------------------------------------------------
    layer_order: List[str] = []
    layer_info: Dict[str, Dict[str, Any]] = {}
    for layer in doc.layers:
        name = str(layer.dxf.name)
        if name in layer_info:
            continue
        layer_order.append(name)
        layer_info[name] = {
            "name": name,
            "color": _layer_hex(layer, ezcolors),
            "visible": _layer_visible(layer),
            "entityCount": 0,
            "triangleCount": 0,
        }

    def ensure_layer(name: str) -> Dict[str, Any]:
        if name not in layer_info:
            layer_order.append(name)
            layer_info[name] = {
                "name": name,
                "color": "#b4bcc8",
                "visible": True,
                "entityCount": 0,
                "triangleCount": 0,
            }
        return layer_info[name]

    # ---- first pass: flatten entities in drawing units --------------------------------
    curves: Dict[str, List[np.ndarray]] = {}
    fills: Dict[str, List[np.ndarray]] = {}
    inserts: Dict[str, List[Dict[str, Any]]] = {}
    annotations: Dict[str, List[Dict[str, Any]]] = {}
    skipped_by_type: Counter = Counter()
    entity_count = 0

    msp = doc.modelspace()
    entities = list(msp)
    total_entities = max(1, len(entities))
    report("parse", 0.20, f"Scanning {len(entities)} model-space entities")

    for index, entity in enumerate(entities):
        if index and index % 500 == 0:
            report("parse", 0.20 + 0.15 * (index / total_entities), f"Scanning entity {index}/{len(entities)}")
        entity_type = entity.dxftype()
        layer_name = str(entity.dxf.get("layer", "0") or "0")
        info = ensure_layer(layer_name)
        info["entityCount"] += 1
        entity_count += 1

        if entity_type in _CURVE_TYPES:
            try:
                p = ezpath.make_path(entity)
                pts = _path_points(p, ezpath, flatten_drawing)
            except Exception as exc:
                skipped_by_type[entity_type] += 1
                warnings.append(f"Skipped {entity_type} on layer '{layer_name}' (handle {entity.dxf.get('handle', '?')}): {exc}")
                continue
            if len(pts) >= 2:
                curves.setdefault(layer_name, []).append(pts)
            else:
                skipped_by_type[entity_type] += 1
        elif entity_type in _FILL_TYPES:
            try:
                pts = _fill_points(entity, entity_type)
            except Exception as exc:
                skipped_by_type[entity_type] += 1
                warnings.append(f"Skipped {entity_type} on layer '{layer_name}': {exc}")
                continue
            if len(pts) >= 3:
                fills.setdefault(layer_name, []).append(pts)
            else:
                skipped_by_type[entity_type] += 1
        elif entity_type == "HATCH":
            try:
                for boundary in ezpath.from_hatch(entity):
                    pts = _path_points(boundary, ezpath, flatten_drawing)
                    if len(pts) >= 2:
                        curves.setdefault(layer_name, []).append(pts)
            except Exception as exc:
                skipped_by_type[entity_type] += 1
                warnings.append(f"Skipped HATCH on layer '{layer_name}': {exc}")
        elif entity_type in _TEXT_TYPES:
            text_json = _text_annotation(entity, entity_type, unit_scale)
            if text_json is not None:
                annotations.setdefault(layer_name, []).append(text_json)
        elif entity_type == "INSERT":
            entry = _insert_record(entity, layer_name, unit_scale)
            inserts.setdefault(layer_name, []).append(entry)
        else:
            skipped_by_type[entity_type] += 1

    # Adaptive ribbon width: thin enough for large plans, visible on small ones.
    diag = 0.0
    for group in list(curves.values()) + list(fills.values()):
        for pts in group:
            scaled = pts * unit_scale
            bb = bbox_of_points(scaled)
            if bb is not None:
                diag = max(diag, float(np.linalg.norm(bb[1] - bb[0])))
    stroke_mm = max(_STROKE_MIN_MM, min(_STROKE_MAX_MM, diag * _STROKE_FRACTION))

    # ---- second pass: build per-layer geometry ----------------------------------------
    report("convert", 0.45, f"Building geometry (stroke width {stroke_mm:.2f} mm)")
    root = SceneNode(
        id="root",
        name=path.stem or "DXF",
        kind="root",
        source_id="dxf:modelspace",
        class_name="DXF",
    )
    block_placeholders: List[Dict[str, Any]] = []
    used_ids: set[str] = {root.id}
    total_layers = max(1, len(layer_order))

    for layer_index, layer_name in enumerate(layer_order):
        info = layer_info[layer_name]
        visible = bool(info["visible"])
        node_id = _unique_id(f"layer:{layer_name}", used_ids)
        layer_node = SceneNode(
            id=node_id,
            name=layer_name,
            kind="layer",
            source_id=f"layer:{layer_name}",
            class_name="Layer",
            layer=layer_name,
            visible=visible,
            material=MaterialHint(name=f"Layer {layer_name}", base_color=info["color"]),
        )
        if visible:
            parts: List[Tuple[np.ndarray, np.ndarray]] = []
            for pts in curves.get(layer_name, []):
                parts.append(_ribbon(pts * unit_scale, stroke_mm))
            for pts in fills.get(layer_name, []):
                parts.append(_fan_triangles(pts * unit_scale))
            geometry = _combine(parts)
            if geometry is not None:
                layer_node.geometry = geometry
                info["triangleCount"] = geometry.triangle_count
            layer_node.annotations = list(annotations.get(layer_name, []))

            for insert_index, record in enumerate(inserts.get(layer_name, [])):
                handle = record.get("handle") or f"{layer_name}:{insert_index}"
                placeholder_id = _unique_id(f"insert:{handle}", used_ids)
                insert_json = {k: v for k, v in record.items() if k != "handle"}
                insert_json["handle"] = record.get("handle")
                placeholder_node = SceneNode(
                    id=placeholder_id,
                    name=record["blockName"],
                    kind="placeholder",
                    source_id=f"insert:{handle}",
                    class_name="INSERT",
                    layer=layer_name,
                    insert=insert_json,
                )
                layer_node.children.append(placeholder_node)
                block_placeholders.append({"nodeId": placeholder_id, **insert_json})
        elif inserts.get(layer_name) or annotations.get(layer_name):
            warnings.append(f"Layer '{layer_name}' is off/frozen; its placeholders/annotations were skipped.")

        root.children.append(layer_node)
        report("convert", 0.45 + 0.35 * ((layer_index + 1) / total_layers), f"Layer '{layer_name}'")

    layers_json = [
        {
            "name": name,
            "color": layer_info[name]["color"],
            "visible": bool(layer_info[name]["visible"]),
            "entityCount": int(layer_info[name]["entityCount"]),
            "triangleCount": int(layer_info[name]["triangleCount"]),
        }
        for name in layer_order
    ]

    # Paper space layouts are not converted.
    paper_entity_count = 0
    paper_names: List[str] = []
    try:
        for layout in doc.layouts:
            if layout.is_modelspace:
                continue
            count = len(layout)
            if count:
                paper_entity_count += count
                paper_names.append(f"{layout.name} ({count})")
    except Exception:
        pass
    if paper_entity_count:
        warnings.append(
            f"Skipped {paper_entity_count} paper-space entity(ies) in layout(s): {', '.join(paper_names)}."
        )

    skipped_entities = int(sum(skipped_by_type.values()))
    if skipped_by_type:
        summary = ", ".join(f"{name} ({count})" for name, count in sorted(skipped_by_type.items()))
        warnings.append(f"Unsupported or unreadable entities were not converted: {summary}.")
    if entity_count == 0:
        warnings.append("The DXF model space contains no entities; the converted model is empty.")
    if inserts:
        insert_total = sum(len(v) for v in inserts.values())
        warnings.append(
            f"{insert_total} block INSERT(s) were captured as placeholders and not expanded into geometry."
        )

    report("convert", 0.80, "DXF conversion complete")
    return ConversionResult(
        source_format="dxf",
        source_units=source_units,
        source_unit_scale_to_mm=unit_scale,
        root=root,
        deflection=float(deflection),
        warnings=warnings,
        block_placeholders=block_placeholders,
        layers=layers_json,
        entities=entity_count,
        skipped_entities=skipped_entities,
    )


def _unique_id(base: str, used: set[str]) -> str:
    candidate = base
    suffix = 1
    while candidate in used:
        suffix += 1
        candidate = f"{base}#{suffix}"
    used.add(candidate)
    return candidate


def _fill_points(entity: Any, entity_type: str) -> np.ndarray:
    if entity_type == "3DFACE":
        raw = [entity.dxf.vtx0, entity.dxf.vtx1, entity.dxf.vtx2]
        if entity.dxf.hasattr("vtx3"):
            raw.append(entity.dxf.vtx3)
        pts = [(float(v.x), float(v.y), float(v.z)) for v in raw]
        if len(pts) == 4 and float(np.linalg.norm(np.subtract(pts[3], pts[2]))) < 1e-9:
            pts = pts[:3]
        return np.asarray(pts, dtype=np.float64)
    # SOLID / TRACE: vertices are in OCS; the DXF perimeter order of a quad is 0, 1, 3, 2.
    ocs = entity.ocs()
    raw = [entity.dxf.vtx0, entity.dxf.vtx1, entity.dxf.vtx2]
    if entity.dxf.hasattr("vtx3"):
        raw.append(entity.dxf.vtx3)
    wcs = [ocs.to_wcs(v) for v in raw]
    pts = [(float(v.x), float(v.y), float(v.z)) for v in wcs]
    if len(pts) == 4 and float(np.linalg.norm(np.subtract(pts[3], pts[2]))) >= 1e-9:
        pts = [pts[0], pts[1], pts[3], pts[2]]
    elif len(pts) == 4:
        pts = pts[:3]
    return np.asarray(pts, dtype=np.float64)


def _text_annotation(entity: Any, entity_type: str, unit_scale: float) -> Optional[Dict[str, Any]]:
    try:
        if entity_type == "MTEXT":
            text = entity.plain_text()
            insert = entity.dxf.insert
            height = float(entity.dxf.get("char_height", 0.0) or 0.0)
            point = (float(insert.x), float(insert.y), float(insert.z))
        else:
            text = str(entity.dxf.get("text", ""))
            height = float(entity.dxf.get("height", 0.0) or 0.0)
            wcs = entity.ocs().to_wcs(entity.dxf.insert)
            point = (float(wcs.x), float(wcs.y), float(wcs.z))
    except Exception:
        return None
    text = (text or "").strip()
    if not text:
        return None
    yup = zup_to_yup(np.asarray([point], dtype=np.float64) * unit_scale)[0]
    return {
        "type": entity_type,
        "text": text,
        "position": [clean_float(float(yup[0]), 4), clean_float(float(yup[1]), 4), clean_float(float(yup[2]), 4)],
        "heightMm": clean_float(height * unit_scale, 4),
    }


def _insert_record(entity: Any, layer_name: str, unit_scale: float) -> Dict[str, Any]:
    insert = entity.dxf.insert
    rotation = float(entity.dxf.get("rotation", 0.0) or 0.0)
    sx = float(entity.dxf.get("xscale", 1.0) or 1.0)
    sy = float(entity.dxf.get("yscale", 1.0) or 1.0)
    sz = float(entity.dxf.get("zscale", 1.0) or 1.0)
    attributes: Dict[str, str] = {}
    try:
        for attrib in entity.attribs:
            tag = str(attrib.dxf.get("tag", "") or "").strip()
            if not tag:
                continue
            value = attrib.dxf.get("text", "")
            if value is None and hasattr(attrib, "plain_text"):
                value = attrib.plain_text()
            attributes[tag] = str(value if value is not None else "")
    except Exception:
        pass
    yup = zup_to_yup(np.asarray([(float(insert.x), float(insert.y), float(insert.z))], dtype=np.float64) * unit_scale)[0]
    record: Dict[str, Any] = {
        "blockName": str(entity.dxf.get("name", "") or ""),
        "layer": layer_name,
        "handle": str(entity.dxf.get("handle", "") or "") or None,
        "position": [clean_float(float(yup[0]), 4), clean_float(float(yup[1]), 4), clean_float(float(yup[2]), 4)],
        "rotationDeg": clean_float(rotation, 4),
        # glTF-axis scale: X = DXF xscale, Y = DXF zscale (vertical), Z = DXF yscale.
        "scale": [clean_float(sx, 6), clean_float(sz, 6), clean_float(sy, 6)],
        "attributes": attributes,
    }
    return record
