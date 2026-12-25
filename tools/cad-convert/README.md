# cad-convert — Virtual Path Core CAD sidecar

Standalone Python converter that turns **DXF**, **STEP** and **IFC** files into `model.glb`
(glTF 2.0 binary, **millimetres, Y-up, right-handed**) plus `metadata.json` (structure tree,
colours, bounding boxes, triangle counts, DXF block placeholders and warnings). The Core library
(`VirtualPathCore/Services/Cad/`) runs it as a child process; see [`docs/cad-import.md`](../../docs/cad-import.md)
for the full architecture and Core API.

## Install

From the repository root (Python 3.10+; 3.12 tested):

```powershell
# Windows
py -3 -m venv tools\cad-convert\.venv
tools\cad-convert\.venv\Scripts\python.exe -m pip install -r tools\cad-convert\requirements.txt        # DXF: ezdxf, numpy
tools\cad-convert\.venv\Scripts\python.exe -m pip install -r tools\cad-convert\requirements-step.txt   # STEP: cadquery-ocp (optional, large)
tools\cad-convert\.venv\Scripts\python.exe -m pip install -r tools\cad-convert\requirements-ifc.txt    # IFC: ifcopenshell (optional)
tools\cad-convert\.venv\Scripts\python.exe -m pip install -r tools\cad-convert\requirements-dev.txt    # pytest
```

```bash
# Linux / macOS
python3 -m venv tools/cad-convert/.venv
tools/cad-convert/.venv/bin/python -m pip install -r tools/cad-convert/requirements.txt
tools/cad-convert/.venv/bin/python -m pip install -r tools/cad-convert/requirements-step.txt
tools/cad-convert/.venv/bin/python -m pip install -r tools/cad-convert/requirements-ifc.txt
```

| File | Packages | Needed for |
| --- | --- | --- |
| `requirements.txt` | `ezdxf`, `numpy` | DXF (default path) |
| `requirements-step.txt` | `cadquery-ocp` (+ `requirements.txt`) | STEP |
| `requirements-ifc.txt` | `ifcopenshell` (+ `requirements.txt`) | IFC |
| `requirements-dev.txt` | `pytest` (+ `requirements.txt`) | tests |

Tested versions: `ezdxf 1.4.5`, `numpy 2.5.5`, `cadquery-ocp 8.0.1.1.0`, `ifcopenshell 0.9.0.post1`,
`pytest 9.2.0`. Missing optional dependencies produce a `dependency_missing` error naming the
requirements file to install.

## Usage

```bash
python -m cad_convert --input <path> --output <dir> [--format auto|dxf|step|ifc] [--deflection 1.0] [--json-progress]
```

Run from `tools/cad-convert` (or with that directory on `PYTHONPATH`). Example:

```powershell
cd tools\cad-convert
.venv\Scripts\python.exe -m cad_convert --input C:\cad\plant.dxf --output C:\temp\plant-out --json-progress
```

- Writes `<output>/model.glb` and `<output>/metadata.json`; stale copies of those two files are
  removed at the start of every run.
- **stdout** is NDJSON: `{"stage":"detect|parse|convert|tessellate|export|done|error","progress":0..1,"message":…,"elapsedMs":…}`.
  The final line is `done` (exit code `0`) or `error` with `error`, `code`, optional `hint`
  (exit code `1`, or `2` for invalid arguments). Tracebacks for unexpected failures go to stderr.
- `--format auto` detects by extension (`.dxf`, `.step`/`.stp`, `.ifc`), then by content sniffing.
  `.dwg` is rejected with `unsupported_format` and a hint to export DXF first.
- `--deflection` is the tessellation / curve flattening tolerance in millimetres (STEP/IFC
  meshing, DXF curve flattening).
- `--json-progress` is accepted for explicitness; progress is always NDJSON on stdout.

## Formats

| Format | Behaviour |
| --- | --- |
| DXF | 2D entities → flat geometry at Y = 0: LINE / LWPOLYLINE / POLYLINE (bulges) / CIRCLE / ARC / ELLIPSE / SPLINE / HATCH boundaries become thin ribbons (adaptive width 0.2 % of the drawing diagonal, 1–30 mm); SOLID / TRACE / 3DFACE become filled triangles; TEXT / MTEXT are recorded as annotations; block INSERTs become placeholders (never expanded) with position / rotation / scale / ATTRIB tags. Layers become nodes with ACI / true colour. Units from `$INSUNITS`; unitless drawings are assumed millimetres with a warning. Model space only. |
| STEP | XCAF reader: product names, surface colours, layers, nested assemblies with placements; `BRepMesh_IncrementalMesh` at `--deflection` mm; world coordinates → mm (OpenCASCADE converts file units) → Y-up. Source unit is detected from the STEP header text. One component node per leaf shape. |
| IFC | Spatial hierarchy Project → Site → Building → Storey → Space plus contained products (orphan products attached to the root). Products are tessellated in world coordinates, scaled by the project unit to mm and converted to Y-up. One material hint per product (dominant surface style colour + transparency). |

Coordinate mapping for all formats: `(x, y, z)` CAD Z-up → `(x, z, -y)` glTF Y-up (rotation, so
winding is preserved). DXF block placeholder `rotationDeg` is counter-clockwise about +Y as seen
from above (equal to the DXF rotation); `scale` is `[dxf xscale, dxf zscale, dxf yscale]`.

## Output

See [`docs/cad-import.md`](../../docs/cad-import.md#outputs) for the complete `metadata.json` field
table. Top-level keys: `schemaVersion`, `generator`, `source`, `sourceUnits`,
`sourceUnitScaleToMm`, `convertedUnits`, `upAxis`, `handedness`, `deflection`, `glb`, `statistics`,
`bbox`, `tree`, `blockPlaceholders`, `layers`, `warnings`.

## Layout

```text
cad_convert/
  __main__.py     python -m cad_convert entry point
  cli.py          argument parsing, format detection dispatch, NDJSON progress, error mapping
  formats.py      auto-detection by extension / content
  dxf_import.py   ezdxf importer (layers, ribbons, fills, placeholders, annotations)
  step_import.py  OpenCASCADE XCAF importer + tessellation
  ifc_import.py   IfcOpenShell spatial hierarchy + tessellation
  scene.py        intermediate scene tree, statistics, metadata document, file writing
  gltf.py         minimal GLB writer (numpy + struct + json)
  util.py         colour / vector / normal / bbox helpers
  errors.py       structured errors (code, hint, exit code)
tests/            pytest suite with programmatic DXF / STEP / IFC fixtures
```

## Tests

```powershell
# from the repository root
tools\cad-convert\.venv\Scripts\python.exe -m pytest tools\cad-convert\tests -q
```

STEP tests are skipped when `cadquery-ocp` is missing and IFC tests when `ifcopenshell` is
missing; DXF tests skip when `ezdxf` is missing. Fixtures are generated at test time (no binary
files are committed).

## Limitations

- DWG is not supported natively — convert to DXF first.
- DXF: model space only; text is metadata only (no glyph geometry); blocks are placeholders, not
  expanded; dimensions / leaders / points are skipped and counted; geometry is grouped per layer.
- STEP / IFC: one dominant material colour per product; STEP layer visibility is not evaluated;
  IFC tessellation is single-threaded.
- No streaming / incremental output: the GLB is assembled in memory before writing.
