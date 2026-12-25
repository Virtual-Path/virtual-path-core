"""Tests for the dependency-light GLB writer and colour helpers."""

from __future__ import annotations

import struct

import numpy as np

from cad_convert.gltf import (
    GltfDocument,
    GltfMaterial,
    GltfMesh,
    GltfNode,
    GltfPrimitive,
    build_glb,
    read_glb_json,
)
from cad_convert.util import compute_vertex_normals, linear_rgba_from_hex, zup_to_yup


def _triangle_doc() -> GltfDocument:
    positions = np.array([[0, 0, 0], [100, 0, 0], [0, 0, -100]], dtype=np.float32)
    indices = np.array([0, 1, 2], dtype=np.uint32)
    normals = compute_vertex_normals(positions, indices)
    doc = GltfDocument()
    doc.materials.append(GltfMaterial(name="Red", base_color=(1.0, 0.0, 0.0, 1.0)))
    doc.meshes.append(
        GltfMesh(name="Tri", primitives=[GltfPrimitive(positions=positions, normals=normals, indices=indices, material=0)])
    )
    doc.nodes.append(GltfNode(name="tri", mesh=0, extras={"id": "n1", "kind": "component"}))
    doc.nodes.append(GltfNode(name="root", children=[0]))
    doc.roots = [1]
    return doc


def test_glb_starts_with_magic_header_and_has_valid_length():
    data = build_glb(_triangle_doc())
    assert data[:4] == b"glTF"
    magic, version, length = struct.unpack_from("<III", data, 0)
    assert magic == 0x46546C67
    assert version == 2
    assert length == len(data)
    assert len(data) % 4 == 0


def test_glb_json_structure_contains_mesh_material_and_node_hierarchy():
    data = build_glb(_triangle_doc())
    gltf = read_glb_json(data)
    assert gltf["asset"]["version"] == "2.0"
    assert gltf["scene"] == 0
    assert gltf["scenes"][0]["nodes"] == [1]
    assert gltf["nodes"][0]["name"] == "tri"
    assert gltf["nodes"][0]["mesh"] == 0
    assert gltf["nodes"][0]["extras"] == {"id": "n1", "kind": "component"}
    assert gltf["nodes"][1]["children"] == [0]
    material = gltf["materials"][0]
    assert material["name"] == "Red"
    assert material["doubleSided"] is True
    pbr = material["pbrMetallicRoughness"]
    assert pbr["baseColorFactor"] == [1.0, 0.0, 0.0, 1.0]
    assert pbr["metallicFactor"] == 0.0
    primitive = gltf["meshes"][0]["primitives"][0]
    assert set(primitive["attributes"]) == {"POSITION", "NORMAL"}
    pos_accessor = gltf["accessors"][primitive["attributes"]["POSITION"]]
    assert pos_accessor["count"] == 3
    assert pos_accessor["type"] == "VEC3"
    assert pos_accessor["componentType"] == 5126
    assert pos_accessor["min"] == [0.0, 0.0, -100.0]
    assert pos_accessor["max"] == [100.0, 0.0, 0.0]
    idx_accessor = gltf["accessors"][primitive["indices"]]
    assert idx_accessor["count"] == 3
    assert idx_accessor["componentType"] == 5125
    assert gltf["buffers"][0]["byteLength"] % 4 == 0


def test_glb_without_geometry_has_no_buffer_and_is_valid():
    doc = GltfDocument()
    doc.nodes.append(GltfNode(name="root"))
    doc.roots = [0]
    data = build_glb(doc)
    gltf = read_glb_json(data)
    assert gltf["nodes"][0]["name"] == "root"
    assert "meshes" not in gltf
    assert "buffers" not in gltf


def test_linear_colour_conversion_and_zup_mapping():
    assert linear_rgba_from_hex("#ffffff") == (1.0, 1.0, 1.0, 1.0)
    r, g, b, a = linear_rgba_from_hex("#808080", 0.5)
    assert abs(r - 0.2158605) < 1e-4 and abs(g - r) < 1e-9 and abs(b - r) < 1e-9 and a == 0.5
    pts = zup_to_yup(np.array([[1.0, 2.0, 3.0]]))
    assert pts.tolist() == [[1.0, 3.0, -2.0]]
