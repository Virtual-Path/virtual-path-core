"""Intermediate scene representation shared by the importers and the exporter.

Every importer produces a :class:`ConversionResult` tree whose geometry is already in
final coordinates (millimetres, Y-up, right-handed). :func:`finalize` turns it into
``model.glb`` bytes plus the ``metadata.json`` document.
"""

from __future__ import annotations

import json
import os
from dataclasses import dataclass, field
from pathlib import Path
from typing import Any, Dict, List, Optional, Tuple

import numpy as np

from . import SCHEMA_VERSION, __version__
from .gltf import GltfDocument, GltfMaterial, GltfMesh, GltfNode, GltfPrimitive, build_glb
from .util import (
    bbox_of_points,
    bbox_to_json,
    clean_float,
    compute_vertex_normals,
    linear_rgba_from_hex,
    normalize_hex,
    union_bbox,
)

DEFAULT_MATERIAL_NAME = "Default"
DEFAULT_MATERIAL_HEX = "#b4bcc8"
GLB_FILE_NAME = "model.glb"
METADATA_FILE_NAME = "metadata.json"


@dataclass
class MaterialHint:
    """Material summary kept in metadata (sRGB hex + opacity)."""

    name: str
    base_color: str = DEFAULT_MATERIAL_HEX
    opacity: float = 1.0

    def to_json(self) -> dict:
        return {
            "name": self.name,
            "baseColor": normalize_hex(self.base_color, DEFAULT_MATERIAL_HEX),
            "opacity": clean_float(self.opacity, 4),
        }


@dataclass
class Geometry:
    """Triangle geometry in final coordinates (Y-up, millimetres)."""

    positions: np.ndarray  # (N, 3) float32
    indices: np.ndarray  # (M, 3) uint32 (triangle list)
    normals: Optional[np.ndarray] = None

    def __post_init__(self) -> None:
        self.positions = np.ascontiguousarray(self.positions, dtype=np.float32).reshape(-1, 3)
        self.indices = np.ascontiguousarray(self.indices, dtype=np.uint32).reshape(-1, 3)
        if self.normals is not None:
            self.normals = np.ascontiguousarray(self.normals, dtype=np.float32).reshape(-1, 3)

    @property
    def triangle_count(self) -> int:
        return int(self.indices.shape[0])

    @property
    def vertex_count(self) -> int:
        return int(self.positions.shape[0])

    @property
    def is_empty(self) -> bool:
        return self.triangle_count == 0


@dataclass
class SceneNode:
    """One node of the CAD structure tree (mirrored 1:1 as a glTF node)."""

    id: str
    name: str
    kind: str
    source_id: Optional[str] = None
    class_name: Optional[str] = None
    layer: Optional[str] = None
    visible: bool = True
    material: Optional[MaterialHint] = None
    geometry: Optional[Geometry] = None
    insert: Optional[Dict[str, Any]] = None
    annotations: List[Dict[str, Any]] = field(default_factory=list)
    children: List["SceneNode"] = field(default_factory=list)

    def add(self, child: "SceneNode") -> "SceneNode":
        self.children.append(child)
        return child


@dataclass
class ConversionResult:
    source_format: str  # "dxf" | "step" | "ifc"
    source_units: str  # "mm" | "cm" | "m" | "inch" | "unitless" | ...
    source_unit_scale_to_mm: float
    root: SceneNode
    deflection: float = 1.0
    warnings: List[str] = field(default_factory=list)
    block_placeholders: List[Dict[str, Any]] = field(default_factory=list)
    layers: List[Dict[str, Any]] = field(default_factory=list)
    entities: int = 0
    skipped_entities: int = 0


class _MaterialTable:
    def __init__(self) -> None:
        self.materials: List[GltfMaterial] = []
        self._index: Dict[Tuple[str, float], int] = {}

    def get(self, hint: Optional[MaterialHint]) -> int:
        h = hint or MaterialHint(DEFAULT_MATERIAL_NAME, DEFAULT_MATERIAL_HEX, 1.0)
        color = normalize_hex(h.base_color, DEFAULT_MATERIAL_HEX)
        opacity = min(max(float(h.opacity), 0.0), 1.0)
        key = (color, round(opacity, 4))
        if key not in self._index:
            self._index[key] = len(self.materials)
            self.materials.append(
                GltfMaterial(
                    name=h.name or DEFAULT_MATERIAL_NAME,
                    base_color=linear_rgba_from_hex(color, opacity),
                )
            )
        return self._index[key]


@dataclass
class _Aggregate:
    triangles: int = 0
    vertices: int = 0
    bbox: Optional[Tuple[np.ndarray, np.ndarray]] = None

    def merge(self, other: "_Aggregate") -> None:
        self.triangles += other.triangles
        self.vertices += other.vertices
        self.bbox = union_bbox(self.bbox, other.bbox)


class _Finalizer:
    def __init__(self) -> None:
        self.materials = _MaterialTable()
        self.gltf = GltfDocument()
        self.node_count = 0

    def build(self, node: SceneNode) -> Tuple[int, dict, _Aggregate]:
        self.node_count += 1
        children_indices: List[int] = []
        child_meta: List[dict] = []
        aggregate = _Aggregate()

        for child in node.children:
            child_index, child_json, child_agg = self.build(child)
            children_indices.append(child_index)
            child_meta.append(child_json)
            aggregate.merge(child_agg)

        mesh_index: Optional[int] = None
        geo = node.geometry
        if geo is not None and not geo.is_empty and geo.vertex_count > 0:
            positions = np.ascontiguousarray(geo.positions, dtype=np.float32).reshape(-1, 3)
            indices = np.ascontiguousarray(geo.indices, dtype=np.uint32).reshape(-1)
            normals = geo.normals
            if normals is None or normals.shape != positions.shape:
                normals = compute_vertex_normals(positions, indices)
            material_index = self.materials.get(node.material)
            primitive = GltfPrimitive(
                positions=positions,
                normals=np.ascontiguousarray(normals, dtype=np.float32).reshape(-1, 3),
                indices=indices,
                material=material_index,
            )
            mesh_index = len(self.gltf.meshes)
            self.gltf.meshes.append(GltfMesh(name=node.name or node.id, primitives=[primitive]))
            aggregate.triangles += geo.triangle_count
            aggregate.vertices += geo.vertex_count
            aggregate.bbox = union_bbox(aggregate.bbox, bbox_of_points(positions))

        extras: Dict[str, Any] = {"id": node.id, "kind": node.kind}
        if node.source_id is not None:
            extras["sourceId"] = node.source_id
        gltf_node = GltfNode(
            name=node.name or node.id,
            mesh=mesh_index,
            children=children_indices,
            extras=extras,
        )
        gltf_index = len(self.gltf.nodes)
        self.gltf.nodes.append(gltf_node)

        meta: Dict[str, Any] = {
            "id": node.id,
            "name": node.name or node.id,
            "kind": node.kind,
            "sourceId": node.source_id,
            "className": node.class_name,
            "layer": node.layer,
            "visible": bool(node.visible),
            "triangleCount": aggregate.triangles,
            "vertexCount": aggregate.vertices,
            "bbox": bbox_to_json(aggregate.bbox),
            "material": node.material.to_json() if node.material is not None else None,
            "children": child_meta,
        }
        if node.insert is not None:
            meta["insert"] = node.insert
        if node.annotations:
            meta["annotations"] = list(node.annotations)
        return gltf_index, meta, aggregate


def finalize(
    result: ConversionResult,
    *,
    source_path: Path,
    sha256: str,
    size_bytes: int,
) -> Tuple[bytes, dict]:
    """Build the GLB bytes and the metadata document for a conversion result."""
    finalizer = _Finalizer()
    root_index, root_json, root_agg = finalizer.build(result.root)
    gltf = finalizer.gltf
    gltf.materials = finalizer.materials.materials
    gltf.roots = [root_index]
    gltf.scene_name = result.root.name or "CAD"
    gltf.generator = f"Virtual Path Core cad-convert {__version__}"
    glb_bytes = build_glb(gltf)

    source_path = Path(source_path)
    bbox_json = bbox_to_json(root_agg.bbox)
    metadata: Dict[str, Any] = {
        "schemaVersion": SCHEMA_VERSION,
        "generator": f"cad-convert {__version__}",
        "source": {
            "path": str(source_path.resolve()),
            "fileName": source_path.name,
            "format": result.source_format,
            "sizeBytes": int(size_bytes),
            "sha256": sha256.lower(),
        },
        "sourceUnits": result.source_units,
        "sourceUnitScaleToMm": clean_float(result.source_unit_scale_to_mm, 9),
        "convertedUnits": "mm",
        "upAxis": "Y",
        "handedness": "right",
        "deflection": clean_float(result.deflection, 6),
        "glb": {
            "path": GLB_FILE_NAME,
            "sizeBytes": len(glb_bytes),
            "triangleCount": root_agg.triangles,
            "vertexCount": root_agg.vertices,
            "nodeCount": len(gltf.nodes),
            "materialCount": len(gltf.materials),
        },
        "statistics": {
            "nodes": finalizer.node_count,
            "meshes": len(gltf.meshes),
            "triangles": root_agg.triangles,
            "vertices": root_agg.vertices,
            "layers": len(result.layers),
            "inserts": len(result.block_placeholders),
            "entities": int(result.entities),
            "skippedEntities": int(result.skipped_entities),
        },
        "bbox": bbox_json,
        "tree": [root_json],
        "blockPlaceholders": list(result.block_placeholders),
        "layers": list(result.layers),
        "warnings": list(result.warnings),
    }
    return glb_bytes, metadata


def write_outputs(output_dir: Path, glb_bytes: bytes, metadata: dict) -> Tuple[Path, Path]:
    """Write ``model.glb`` and ``metadata.json`` into ``output_dir``."""
    output_dir = Path(output_dir)
    output_dir.mkdir(parents=True, exist_ok=True)
    glb_path = output_dir / GLB_FILE_NAME
    metadata_path = output_dir / METADATA_FILE_NAME
    glb_path.write_bytes(glb_bytes)
    metadata_path.write_text(
        json.dumps(metadata, indent=2, ensure_ascii=False, allow_nan=False) + "\n",
        encoding="utf-8",
        newline="\n",
    )
    return glb_path, metadata_path
