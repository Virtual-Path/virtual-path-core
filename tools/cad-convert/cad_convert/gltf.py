"""Minimal glTF 2.0 binary (.glb) writer built on numpy + the standard library.

Only what the CAD converters need: one buffer, triangle primitives with POSITION /
NORMAL / uint32 indices, PBR metallic-roughness materials (base colour, metallic,
roughness, double-sided) and a named node hierarchy with optional ``extras``.
"""

from __future__ import annotations

import json
import struct
from dataclasses import dataclass, field
from typing import Any, List, Optional, Sequence, Tuple

import numpy as np

GLB_MAGIC = 0x46546C67  # "glTF"
GLB_VERSION = 2
CHUNK_JSON = 0x4E4F534A  # "JSON"
CHUNK_BIN = 0x004E4942  # "BIN\0"

COMPONENT_FLOAT = 5126
COMPONENT_UNSIGNED_INT = 5125
TARGET_ARRAY_BUFFER = 34962
TARGET_ELEMENT_ARRAY_BUFFER = 34963


@dataclass
class GltfMaterial:
    name: str
    #: Linear RGBA in 0..1 (glTF ``baseColorFactor``).
    base_color: Tuple[float, float, float, float] = (0.45, 0.49, 0.54, 1.0)
    metallic: float = 0.0
    roughness: float = 0.85
    double_sided: bool = True


@dataclass
class GltfPrimitive:
    positions: np.ndarray  # (N, 3) float32
    normals: np.ndarray  # (N, 3) float32
    indices: np.ndarray  # (M,) uint32, M % 3 == 0
    material: int = 0


@dataclass
class GltfMesh:
    name: str
    primitives: List[GltfPrimitive] = field(default_factory=list)


@dataclass
class GltfNode:
    name: str
    mesh: Optional[int] = None
    children: List[int] = field(default_factory=list)
    extras: Optional[dict] = None
    translation: Optional[Tuple[float, float, float]] = None
    rotation: Optional[Tuple[float, float, float, float]] = None
    scale: Optional[Tuple[float, float, float]] = None


@dataclass
class GltfDocument:
    materials: List[GltfMaterial] = field(default_factory=list)
    meshes: List[GltfMesh] = field(default_factory=list)
    nodes: List[GltfNode] = field(default_factory=list)
    roots: List[int] = field(default_factory=list)
    scene_name: str = "Scene"
    generator: str = "Virtual Path Core cad-convert"


def _pad4(data: bytes, fill: bytes = b"\x00") -> bytes:
    remainder = len(data) % 4
    if remainder == 0:
        return data
    return data + fill * (4 - remainder)


def _is_identity(values: Sequence[float], identity: Sequence[float]) -> bool:
    return all(abs(float(a) - float(b)) < 1e-9 for a, b in zip(values, identity))


def build_glb(doc: GltfDocument) -> bytes:
    """Serialize a :class:`GltfDocument` to GLB bytes."""
    bin_parts: List[bytes] = []
    buffer_views: List[dict] = []
    accessors: List[dict] = []
    byte_cursor = 0

    def add_view(raw: bytes, target: Optional[int]) -> int:
        nonlocal byte_cursor
        padded = _pad4(raw)
        view: dict[str, Any] = {"buffer": 0, "byteOffset": byte_cursor, "byteLength": len(raw)}
        if target is not None:
            view["target"] = target
        buffer_views.append(view)
        bin_parts.append(padded)
        byte_cursor += len(padded)
        return len(buffer_views) - 1

    json_meshes: List[dict] = []
    for mesh in doc.meshes:
        json_primitives: List[dict] = []
        for prim in mesh.primitives:
            positions = np.ascontiguousarray(prim.positions, dtype="<f4").reshape(-1, 3)
            normals = np.ascontiguousarray(prim.normals, dtype="<f4").reshape(-1, 3)
            indices = np.ascontiguousarray(prim.indices, dtype="<u4").reshape(-1)
            if positions.size == 0 or indices.size < 3:
                continue
            if normals.shape != positions.shape:
                raise ValueError("normals must match positions shape")
            pos_view = add_view(positions.tobytes(), TARGET_ARRAY_BUFFER)
            pos_accessor = len(accessors)
            accessors.append(
                {
                    "bufferView": pos_view,
                    "componentType": COMPONENT_FLOAT,
                    "count": int(positions.shape[0]),
                    "type": "VEC3",
                    "min": [float(v) for v in positions.min(axis=0)],
                    "max": [float(v) for v in positions.max(axis=0)],
                }
            )
            nrm_view = add_view(normals.tobytes(), TARGET_ARRAY_BUFFER)
            nrm_accessor = len(accessors)
            accessors.append(
                {
                    "bufferView": nrm_view,
                    "componentType": COMPONENT_FLOAT,
                    "count": int(normals.shape[0]),
                    "type": "VEC3",
                }
            )
            idx_view = add_view(indices.tobytes(), TARGET_ELEMENT_ARRAY_BUFFER)
            idx_accessor = len(accessors)
            accessors.append(
                {
                    "bufferView": idx_view,
                    "componentType": COMPONENT_UNSIGNED_INT,
                    "count": int(indices.shape[0]),
                    "type": "SCALAR",
                }
            )
            json_primitives.append(
                {
                    "attributes": {"POSITION": pos_accessor, "NORMAL": nrm_accessor},
                    "indices": idx_accessor,
                    "material": int(prim.material),
                    "mode": 4,
                }
            )
        if json_primitives:
            json_meshes.append({"name": mesh.name, "primitives": json_primitives})

    # Drop meshes that turned out empty; glTF mesh indices must stay dense.
    used_mesh_map = {old: new for new, old in enumerate(i for i, m in enumerate(doc.meshes) if _mesh_is_emitted(m))}

    json_nodes: List[dict] = []
    for node in doc.nodes:
        entry: dict[str, Any] = {"name": node.name or f"node_{len(json_nodes)}"}
        if node.mesh is not None and node.mesh in used_mesh_map:
            entry["mesh"] = used_mesh_map[node.mesh]
        if node.children:
            entry["children"] = list(node.children)
        if node.translation is not None and not _is_identity(node.translation, (0.0, 0.0, 0.0)):
            entry["translation"] = [float(v) for v in node.translation]
        if node.rotation is not None and not _is_identity(node.rotation, (0.0, 0.0, 0.0, 1.0)):
            entry["rotation"] = [float(v) for v in node.rotation]
        if node.scale is not None and not _is_identity(node.scale, (1.0, 1.0, 1.0)):
            entry["scale"] = [float(v) for v in node.scale]
        if node.extras:
            entry["extras"] = node.extras
        json_nodes.append(entry)

    json_materials: List[dict] = []
    for material in doc.materials:
        json_materials.append(
            {
                "name": material.name,
                "doubleSided": bool(material.double_sided),
                "pbrMetallicRoughness": {
                    "baseColorFactor": [float(c) for c in material.base_color],
                    "metallicFactor": float(material.metallic),
                    "roughnessFactor": float(material.roughness),
                },
            }
        )

    gltf: dict[str, Any] = {
        "asset": {"version": "2.0", "generator": doc.generator},
        "scene": 0,
        "scenes": [{"name": doc.scene_name, "nodes": list(doc.roots)}],
        "nodes": json_nodes,
    }
    if json_meshes:
        gltf["meshes"] = json_meshes
    if json_materials:
        gltf["materials"] = json_materials
    if accessors:
        gltf["accessors"] = accessors
        gltf["bufferViews"] = buffer_views
        gltf["buffers"] = [{"byteLength": byte_cursor}]

    json_bytes = _pad4(
        json.dumps(gltf, separators=(",", ":"), ensure_ascii=False, allow_nan=False).encode("utf-8"),
        b" ",
    )
    bin_bytes = b"".join(bin_parts)

    chunks = struct.pack("<II", len(json_bytes), CHUNK_JSON) + json_bytes
    if bin_bytes:
        chunks += struct.pack("<II", len(bin_bytes), CHUNK_BIN) + bin_bytes
    total_length = 12 + len(chunks)
    header = struct.pack("<III", GLB_MAGIC, GLB_VERSION, total_length)
    return header + chunks


def _mesh_is_emitted(mesh: GltfMesh) -> bool:
    for prim in mesh.primitives:
        if prim.positions.size and prim.indices.size >= 3:
            return True
    return False


def read_glb_json(data: bytes) -> dict:
    """Parse the JSON chunk of a GLB (used by tests and diagnostics)."""
    if len(data) < 20:
        raise ValueError("GLB too short")
    magic, version, length = struct.unpack_from("<III", data, 0)
    if magic != GLB_MAGIC or version != GLB_VERSION:
        raise ValueError("Not a glTF 2.0 binary")
    if length != len(data):
        raise ValueError("GLB length mismatch")
    chunk_len, chunk_type = struct.unpack_from("<II", data, 12)
    if chunk_type != CHUNK_JSON:
        raise ValueError("First GLB chunk is not JSON")
    return json.loads(data[20 : 20 + chunk_len].decode("utf-8"))
