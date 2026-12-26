"""STEP importer tests (skipped cleanly when cadquery-ocp is not installed)."""

from __future__ import annotations

import json
import re

import numpy as np
import pytest

from cad_convert.errors import DependencyMissingError
from samples import make_step_box, ocp_available

pytestmark = pytest.mark.skipif(not ocp_available(), reason="cadquery-ocp (OCP) is not installed")


def test_step_box_is_converted_to_millimetres_y_up(tmp_path):
    from cad_convert.step_import import convert_step

    source = make_step_box(tmp_path / "box.step", size=(100.0, 50.0, 20.0))
    result = convert_step(source, deflection=0.5)

    assert result.source_format == "step"
    assert result.source_units == "mm"
    assert result.source_unit_scale_to_mm == 1.0
    assert result.root.kind == "root"
    assert result.root.name == "box"
    assert len(result.root.children) == 1
    component = result.root.children[0]
    assert component.kind == "component"
    assert component.name == "box"  # generic OCCT translator name replaced by the file stem
    assert component.geometry is not None
    assert component.geometry.triangle_count == 12
    assert component.material is not None and component.material.base_color.startswith("#")

    positions = component.geometry.positions
    # Box X=100, Y=50, Z=20 (Z-up) -> glTF X=100, Y=20, Z=50 (Y-up).
    size = positions.max(axis=0) - positions.min(axis=0)
    assert size == pytest.approx([100.0, 20.0, 50.0], abs=1e-3)
    assert np.isfinite(positions).all()
    # Normals are unit length.
    normals = component.geometry.normals
    lengths = np.linalg.norm(normals, axis=1)
    assert np.allclose(lengths, 1.0, atol=1e-4)


def test_step_metre_file_is_reported_and_scaled_to_millimetres(tmp_path):
    from cad_convert.step_import import convert_step

    source = make_step_box(tmp_path / "metres.step", size=(100.0, 50.0, 20.0))
    text = source.read_text(encoding="latin-1")
    assert "SI_UNIT(.MILLI.,.METRE.)" in text
    # Keep the numeric values but declare metres: OpenCASCADE must scale them to mm on read.
    metre_source = tmp_path / "metres_declared.step"
    metre_source.write_text(text.replace("SI_UNIT(.MILLI.,.METRE.)", "SI_UNIT($,.METRE.)"), encoding="latin-1")

    result = convert_step(metre_source, deflection=1.0)
    assert result.source_units == "m"
    assert result.source_unit_scale_to_mm == pytest.approx(1000.0)
    component = result.root.children[0]
    size = component.geometry.positions.max(axis=0) - component.geometry.positions.min(axis=0)
    assert size == pytest.approx([100000.0, 20000.0, 50000.0], rel=1e-5)


def test_step_cli_writes_glb_and_metadata(tmp_path, run_cli):
    from cad_convert.gltf import read_glb_json

    source = make_step_box(tmp_path / "part.step", size=(80.0, 30.0, 10.0))
    out = tmp_path / "out"
    proc, events = run_cli("--input", source, "--output", out, "--json-progress", "--deflection", "0.2")
    assert proc.returncode == 0, proc.stderr
    stages = [e["stage"] for e in events]
    assert stages[0] == "detect" and stages[-1] == "done"
    assert "parse" in stages and "tessellate" in stages and "export" in stages
    assert events[-1]["format"] == "step"
    assert events[-1]["triangles"] == 12
    progress_values = [e["progress"] for e in events]
    assert progress_values == sorted(progress_values)

    glb = (out / "model.glb").read_bytes()
    assert glb[:4] == b"glTF"
    gltf = read_glb_json(glb)
    assert any(n.get("mesh") == 0 for n in gltf["nodes"])
    assert gltf["materials"]

    metadata = json.loads((out / "metadata.json").read_text(encoding="utf-8"))
    assert metadata["source"]["format"] == "step"
    assert metadata["source"]["fileName"] == "part.step"
    assert metadata["convertedUnits"] == "mm"
    assert metadata["upAxis"] == "Y"
    assert metadata["deflection"] == pytest.approx(0.2)
    assert metadata["glb"]["path"] == "model.glb"
    assert metadata["glb"]["triangleCount"] == 12
    assert metadata["bbox"]["min"][1] == pytest.approx(0.0)
    assert metadata["bbox"]["max"] == pytest.approx([80.0, 10.0, 0.0], abs=1e-3)
    assert metadata["bbox"]["min"] == pytest.approx([0.0, 0.0, -30.0], abs=1e-3)
    root = metadata["tree"][0]
    assert root["kind"] == "root"
    part = root["children"][0]
    assert part["kind"] == "component"
    assert part["triangleCount"] == 12
    assert part["material"]["baseColor"].startswith("#")


def test_step_invalid_file_reports_json_error(tmp_path, run_cli):
    broken = tmp_path / "broken.step"
    broken.write_text("ISO-10303-21;\nHEADER;\nthis is not a valid step file\n", encoding="utf-8")
    proc, events = run_cli("--input", broken, "--output", tmp_path / "out")
    assert proc.returncode != 0
    assert events and events[-1]["stage"] == "error"
    assert events[-1]["code"] == "invalid_input"
    assert "STEP" in events[-1]["error"]


def test_step_missing_dependency_raises_actionable_error(monkeypatch):
    from cad_convert.step_import import convert_step

    monkeypatch.setitem(__import__("sys").modules, "OCP", None)
    monkeypatch.setitem(__import__("sys").modules, "OCP.BRep", None)
    with pytest.raises(DependencyMissingError) as excinfo:
        convert_step("whatever.step")
    assert "requirements-step.txt" in str(excinfo.value)
    assert excinfo.value.code == "dependency_missing"
