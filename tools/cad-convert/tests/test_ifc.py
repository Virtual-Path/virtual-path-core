"""IFC importer tests (skipped cleanly when ifcopenshell is not installed)."""

from __future__ import annotations

import json

import numpy as np
import pytest

from cad_convert.errors import DependencyMissingError
from samples import ifc_available, make_small_ifc

pytestmark = pytest.mark.skipif(not ifc_available(), reason="ifcopenshell is not installed")


def _find_child(node, name):
    return next(c for c in node.children if c.name == name)


def test_small_ifc_builds_spatial_tree_and_tessellates_products(tmp_path):
    from cad_convert.ifc_import import convert_ifc

    source = make_small_ifc(tmp_path / "plant.ifc")
    result = convert_ifc(source, deflection=1.0)

    assert result.source_format == "ifc"
    assert result.source_units == "mm"
    assert result.source_unit_scale_to_mm == pytest.approx(1.0)
    assert result.entities == 3
    assert result.skipped_entities == 1  # Ghost has no representation

    root = result.root
    assert root.kind == "root" and root.name == "plant"
    project = root.children[0]
    assert project.kind == "project" and project.name == "Demo Plant"
    assert project.class_name == "IfcProject"
    site = project.children[0]
    building = site.children[0]
    storey = building.children[0]
    assert [site.kind, building.kind, storey.kind] == ["site", "building", "storey"]
    assert [site.name, building.name, storey.name] == ["Demo Site", "Hall A", "Storey 1"]
    assert {c.name for c in storey.children} == {"Wall 1", "Column 1", "Ghost"}
    assert all(c.kind == "component" for c in storey.children)

    wall = _find_child(storey, "Wall 1")
    column = _find_child(storey, "Column 1")
    ghost = _find_child(storey, "Ghost")
    assert wall.class_name == "IfcWall" and wall.source_id.startswith("IfcWall#")
    assert wall.geometry is not None and wall.geometry.triangle_count > 0
    assert column.geometry is not None and column.geometry.triangle_count > 0
    assert ghost.geometry is None

    # World coordinates scaled from file units (mm) to mm, rotated Z-up -> Y-up.
    positions = wall.geometry.positions
    assert np.allclose(positions[:, 1].min(), 0.0, atol=1e-3)
    assert np.allclose(positions[:, 1].max(), 2400.0, atol=1e-3)  # height -> Y
    assert np.allclose(positions[:, 0].max() - positions[:, 0].min(), 1000.0, atol=1e-3)
    assert np.allclose(positions[:, 2].max() - positions[:, 2].min(), 200.0, atol=1e-3)

    assert wall.material is not None
    assert wall.material.base_color == "#cc1a1a"
    assert column.material is not None
    assert column.material.base_color == "#1a33cc"
    assert wall.material.opacity == pytest.approx(1.0)

    # Node ids are unique.
    ids = []

    def walk(node):
        ids.append(node.id)
        for child in node.children:
            walk(child)

    walk(root)
    assert len(ids) == len(set(ids))
    assert all(i.startswith("ifc:") or i == "root" for i in ids)


def test_ifc_unit_scale_converts_feet_to_millimetres(tmp_path):
    from cad_convert.ifc_import import convert_ifc

    # 10 ft wall length, 24 ft height, 2 ft thickness (the sample dims are given in cm * 100).
    source = make_small_ifc(tmp_path / "imperial.ifc", length_unit="FEET", is_metric=False, scale=0.01)
    result = convert_ifc(source)
    assert result.source_units == "ft"
    assert result.source_unit_scale_to_mm == pytest.approx(304.8)  # millimetres per source unit
    storey = result.root.children[0].children[0].children[0].children[0]
    wall = _find_child(storey, "Wall 1")
    positions = wall.geometry.positions
    assert positions[:, 0].max() - positions[:, 0].min() == pytest.approx(3048.0, abs=1.0)
    assert positions[:, 1].max() == pytest.approx(7315.2, abs=1.0)


def test_ifc_cli_writes_glb_and_spatial_metadata(tmp_path, run_cli):
    from cad_convert.gltf import read_glb_json

    source = make_small_ifc(tmp_path / "plant.ifc")
    out = tmp_path / "out"
    proc, events = run_cli("--input", source, "--output", out, "--json-progress")
    assert proc.returncode == 0, proc.stderr
    assert events[-1]["stage"] == "done"
    assert events[-1]["format"] == "ifc"
    assert events[-1]["triangles"] > 0
    assert events[-1]["inserts"] == 0
    progress_values = [e["progress"] for e in events]
    assert progress_values == sorted(progress_values)

    glb = (out / "model.glb").read_bytes()
    assert glb[:4] == b"glTF"
    gltf = read_glb_json(glb)
    names = {n["name"] for n in gltf["nodes"]}
    assert {"Demo Plant", "Demo Site", "Hall A", "Storey 1", "Wall 1", "Column 1", "Ghost"}.issubset(names)
    assert len(gltf["materials"]) == 2

    metadata = json.loads((out / "metadata.json").read_text(encoding="utf-8"))
    assert metadata["source"]["format"] == "ifc"
    assert metadata["convertedUnits"] == "mm"
    assert metadata["upAxis"] == "Y"
    assert metadata["glb"]["path"] == "model.glb"
    assert metadata["glb"]["triangleCount"] == metadata["statistics"]["triangles"] > 0
    assert metadata["statistics"]["entities"] == 3
    assert metadata["statistics"]["skippedEntities"] == 1
    assert metadata["statistics"]["meshes"] == 2
    assert metadata["bbox"]["max"][1] == pytest.approx(2400.0, abs=1.0)
    assert metadata["blockPlaceholders"] == []
    root = metadata["tree"][0]
    project = root["children"][0]
    assert project["kind"] == "project"
    assert project["triangleCount"] == metadata["statistics"]["triangles"]
    storey = project["children"][0]["children"][0]["children"][0]
    assert storey["kind"] == "storey"
    wall = next(c for c in storey["children"] if c["name"] == "Wall 1")
    assert wall["kind"] == "component"
    assert wall["className"] == "IfcWall"
    assert wall["material"]["baseColor"] == "#cc1a1a"
    assert wall["bbox"]["max"][1] == pytest.approx(2400.0, abs=1e-3)


def test_ifc_missing_dependency_raises_actionable_error(monkeypatch):
    from cad_convert.ifc_import import convert_ifc

    monkeypatch.setitem(__import__("sys").modules, "ifcopenshell", None)
    with pytest.raises(DependencyMissingError) as excinfo:
        convert_ifc("whatever.ifc")
    assert "requirements-ifc.txt" in str(excinfo.value)
    assert excinfo.value.code == "dependency_missing"
