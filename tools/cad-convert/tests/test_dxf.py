"""DXF importer tests (skipped cleanly when ezdxf is not installed)."""

from __future__ import annotations

import json

import numpy as np
import pytest

from samples import dxf_available, make_floor_plan_dxf, make_simple_line_dxf

pytestmark = pytest.mark.skipif(not dxf_available(), reason="ezdxf is not installed")


def test_floor_plan_produces_layers_geometry_placeholders_and_annotations(tmp_path):
    from cad_convert.dxf_import import convert_dxf

    source = make_floor_plan_dxf(tmp_path / "plan.dxf")
    result = convert_dxf(source, deflection=1.0)

    assert result.source_format == "dxf"
    assert result.source_units == "mm"
    assert result.source_unit_scale_to_mm == 1.0
    assert result.root.kind == "root"
    assert result.root.name == "plan"
    assert result.entities == 12
    assert result.skipped_entities == 1  # POINT
    assert any("POINT" in w for w in result.warnings)

    layers = {layer["name"]: layer for layer in result.layers}
    assert set(layers) >= {"0", "WALLS", "EQUIPMENT", "NOTES", "HIDDEN"}
    assert layers["WALLS"]["entityCount"] == 7
    assert layers["WALLS"]["triangleCount"] > 0
    assert layers["WALLS"]["color"].startswith("#") and len(layers["WALLS"]["color"]) == 7
    assert layers["WALLS"]["visible"] is True
    assert layers["HIDDEN"]["visible"] is False
    assert layers["HIDDEN"]["triangleCount"] == 0

    nodes = {node.name: node for node in result.root.children}
    walls = nodes["WALLS"]
    assert walls.kind == "layer"
    assert walls.id == "layer:WALLS"
    assert walls.geometry is not None
    assert walls.geometry.triangle_count > 100
    # Flat at Y = 0 in the Y-up frame.
    assert np.allclose(walls.geometry.positions[:, 1], 0.0, atol=1e-6)
    # Line (0, 0) -> (10000, 0) maps to X in [0, 10000] (+ ribbon half width) and Z = 0.
    xs = walls.geometry.positions[:, 0]
    assert xs.min() <= 0.01 and xs.max() >= 9999.0
    assert walls.material is not None and walls.material.name == "Layer WALLS"

    hidden = nodes["HIDDEN"]
    assert hidden.visible is False
    assert hidden.geometry is None
    assert len(result.block_placeholders) == 2

    inserts = nodes["EQUIPMENT"].children
    assert [n.kind for n in inserts] == ["placeholder", "placeholder"]
    first, second = inserts
    assert first.insert is not None
    assert first.insert["blockName"] == "CNC_850"
    assert first.insert["rotationDeg"] == pytest.approx(90.0)
    # DXF (2500, 3000) -> glTF (2500, 0, -3000), Y-up millimetres.
    assert first.insert["position"] == pytest.approx([2500.0, 0.0, -3000.0])
    assert first.insert["attributes"] == {"EQ_TAG": "CNC-01"}
    # Scale is mapped to glTF axes: [xscale, zscale, yscale].
    assert second.insert["scale"] == pytest.approx([2.0, 1.0, 1.5])
    assert second.insert["attributes"] == {"EQ_TAG": "CNC-02"}
    assert first.insert["handle"]

    flat = {p["nodeId"]: p for p in result.block_placeholders}
    assert flat[first.id]["blockName"] == "CNC_850"
    assert flat[first.id]["layer"] == "EQUIPMENT"
    assert flat[second.id]["attributes"] == {"EQ_TAG": "CNC-02"}

    notes = nodes["NOTES"]
    texts = [a["text"] for a in notes.annotations]
    assert "CNC CELL" in texts and "LINE A" in texts
    assert notes.geometry is None

    # No warning about unsupported INSERT expansion should mention an error; placeholders are recorded.
    assert any("INSERT" in w for w in result.warnings)


def test_metre_drawing_is_scaled_to_millimetres(tmp_path):
    from cad_convert.dxf_import import convert_dxf

    source = make_simple_line_dxf(tmp_path / "metres.dxf", insunits=6, start=(0, 0), end=(5, 0))
    result = convert_dxf(source)
    assert result.source_units == "m"
    assert result.source_unit_scale_to_mm == pytest.approx(1000.0)
    geometry = result.root.children[0].geometry
    assert geometry is not None
    xs = geometry.positions[:, 0]
    assert xs.min() <= 0.01
    assert 4999.0 <= xs.max() <= 5002.0  # 5 m + up to half the adaptive ribbon width (<= 30 mm)
    assert result.layers[0]["name"] == "0"


def test_unitless_drawing_warns_and_assumes_millimetres(tmp_path):
    from cad_convert.dxf_import import convert_dxf

    source = make_simple_line_dxf(tmp_path / "unitless.dxf", insunits=0, start=(0, 0), end=(100, 0))
    result = convert_dxf(source)
    assert result.source_units == "unitless"
    assert result.source_unit_scale_to_mm == 1.0
    assert any("INSUNITS" in w for w in result.warnings)
    xs = result.root.children[0].geometry.positions[:, 0]
    assert 99.0 <= xs.max() <= 102.0


def test_cli_writes_glb_and_metadata_for_dxf(tmp_path, run_cli):
    from cad_convert.gltf import read_glb_json

    source = make_floor_plan_dxf(tmp_path / "plan.dxf")
    out = tmp_path / "out"
    proc, events = run_cli("--input", source, "--output", out, "--json-progress")
    assert proc.returncode == 0, proc.stderr
    assert proc.stdout.strip().splitlines(), "expected NDJSON progress on stdout"
    assert events, proc.stdout
    for event in events:
        assert "stage" in event and "progress" in event
    stages = [e["stage"] for e in events]
    assert stages[0] == "detect"
    assert "parse" in stages and "export" in stages
    assert stages[-1] == "done"
    assert events[-1]["progress"] == 1.0
    assert events[-1]["format"] == "dxf"
    assert events[-1]["triangles"] > 0
    assert events[-1]["inserts"] == 2
    progress_values = [e["progress"] for e in events]
    assert progress_values == sorted(progress_values)

    glb = (out / "model.glb").read_bytes()
    assert glb[:4] == b"glTF"
    gltf = read_glb_json(glb)
    node_names = {n["name"] for n in gltf["nodes"]}
    assert {"plan", "WALLS", "EQUIPMENT", "CNC_850"}.issubset(node_names)
    assert gltf["materials"], "expected layer materials"

    metadata = json.loads((out / "metadata.json").read_text(encoding="utf-8"))
    assert metadata["schemaVersion"] == "1.0"
    assert metadata["convertedUnits"] == "mm"
    assert metadata["upAxis"] == "Y"
    assert metadata["handedness"] == "right"
    assert metadata["source"]["format"] == "dxf"
    assert metadata["source"]["fileName"] == "plan.dxf"
    assert len(metadata["source"]["sha256"]) == 64
    assert metadata["glb"]["path"] == "model.glb"
    assert metadata["glb"]["sizeBytes"] == len(glb)
    assert metadata["glb"]["triangleCount"] == metadata["statistics"]["triangles"] > 0
    assert metadata["statistics"]["layers"] >= 5
    assert metadata["statistics"]["inserts"] == 2
    assert metadata["statistics"]["skippedEntities"] == 1
    assert metadata["bbox"]["min"][1] == pytest.approx(0.0)
    assert metadata["bbox"]["max"][0] > 9000.0
    assert len(metadata["blockPlaceholders"]) == 2
    assert metadata["blockPlaceholders"][0]["blockName"] == "CNC_850"

    root = metadata["tree"][0]
    assert root["id"] == "root" and root["kind"] == "root"
    wall_layer = next(n for n in root["children"] if n["name"] == "WALLS")
    assert wall_layer["kind"] == "layer"
    assert wall_layer["triangleCount"] > 0
    assert wall_layer["bbox"]["min"][1] == pytest.approx(0.0)
    assert wall_layer["material"]["baseColor"].startswith("#")
    equipment = next(n for n in root["children"] if n["name"] == "EQUIPMENT")
    placeholder = equipment["children"][0]
    assert placeholder["kind"] == "placeholder"
    assert placeholder["insert"]["blockName"] == "CNC_850"
    assert placeholder["insert"]["attributes"]["EQ_TAG"] == "CNC-01"


def test_cli_detects_dxf_content_without_extension(tmp_path, run_cli):
    source = make_simple_line_dxf(tmp_path / "drawing.dxf")
    disguised = tmp_path / "drawing.dat"
    source.rename(disguised)
    out = tmp_path / "out"
    proc, events = run_cli("--input", disguised, "--output", out)
    assert proc.returncode == 0, proc.stderr
    metadata = json.loads((out / "metadata.json").read_text(encoding="utf-8"))
    assert metadata["source"]["format"] == "dxf"
    assert (out / "model.glb").read_bytes()[:4] == b"glTF"
    assert events[-1]["stage"] == "done"


def test_cli_explicit_format_override(tmp_path, run_cli):
    source = make_simple_line_dxf(tmp_path / "drawing.bin")
    out = tmp_path / "out"
    proc, events = run_cli("--input", source, "--output", out, "--format", "dxf")
    assert proc.returncode == 0, proc.stderr
    assert events[-1]["format"] == "dxf"
    assert (out / "metadata.json").exists()


def test_missing_input_reports_json_error_and_nonzero_exit(tmp_path, run_cli):
    out = tmp_path / "out"
    proc, events = run_cli("--input", tmp_path / "nope.dxf", "--output", out)
    assert proc.returncode == 1
    assert events and events[-1]["stage"] == "error"
    assert events[-1]["code"] == "invalid_input"
    assert "not found" in events[-1]["error"].lower()
    assert not (out / "model.glb").exists()


def test_dwg_reports_actionable_unsupported_error(tmp_path, run_cli):
    dwg = tmp_path / "legacy.dwg"
    dwg.write_bytes(b"AC1027" + b"\x00" * 64)
    out = tmp_path / "out"
    proc, events = run_cli("--input", dwg, "--output", out)
    assert proc.returncode == 1
    assert events[-1]["stage"] == "error"
    assert events[-1]["code"] == "unsupported_format"
    assert "DXF" in events[-1]["hint"]


def test_unknown_content_reports_unsupported_format(tmp_path, run_cli):
    junk = tmp_path / "mystery.dat"
    junk.write_text("hello world, not a CAD file", encoding="utf-8")
    proc, events = run_cli("--input", junk, "--output", tmp_path / "out")
    assert proc.returncode == 1
    assert events[-1]["stage"] == "error"
    assert events[-1]["code"] == "unsupported_format"


def test_invalid_arguments_report_json_error(tmp_path, run_cli):
    source = make_simple_line_dxf(tmp_path / "drawing.dxf")
    proc, events = run_cli("--input", source, "--output", tmp_path / "out", "--format", "iges")
    assert proc.returncode == 2
    assert events and events[-1]["stage"] == "error"
    assert events[-1]["code"] == "invalid_arguments"


def test_invalid_dxf_content_reports_error(tmp_path, run_cli):
    broken = tmp_path / "broken.dxf"
    broken.write_text("0\nSECTION\n2\nENTITIES\n0\nLINE\n8\n0\n", encoding="utf-8")
    proc, events = run_cli("--input", broken, "--output", tmp_path / "out")
    assert proc.returncode == 1
    assert events[-1]["stage"] == "error"
    assert events[-1]["code"] == "invalid_input"
