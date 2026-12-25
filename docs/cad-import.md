# CAD Import Pipeline (DXF / STEP / IFC → glTF + metadata)

First slice of milestone **M1b** (non-UI): a standalone Python sidecar converts CAD files into
`model.glb` (Y-up, millimetres, right-handed) plus `metadata.json`, and `VirtualPathCore` wraps it
with a cache, progress reporting, timeout/cancellation and actionable errors. No UI is included;
later editor panels and M8 placeholder alignment consume `CadImportResult`.

| Area | Code |
| --- | --- |
| Core models | `VirtualPathCore/Models/Cad/` (`CadMetadata`, `CadNode`, `CadVec3`, `CadBlockPlaceholder`, `CadImportResult`, `CadConversionProgress`) |
| Sidecar runner | `VirtualPathCore/Services/Cad/CadSidecarRunner.cs`, `CadSidecarLocator.cs`, `CadSidecarProcess.cs`, `CadSidecarOptions.cs` |
| Import service + cache | `VirtualPathCore/Services/Cad/CadConversionService.cs` |
| Metadata reader / validator | `VirtualPathCore/Services/Cad/CadMetadataJson.cs` |
| Exceptions | `VirtualPathCore/Services/Cad/CadExceptions.cs` |
| Python sidecar | `tools/cad-convert/` (`cad_convert/`, `tests/`, requirements files, README) |
| Tests | `VirtualPathCore.Tests/CadSidecarTests.cs`, `CadConversionServiceTests.cs`, `tools/cad-convert/tests/` |

## Architecture

```text
Core (C#)                                         Sidecar (Python child process)
─────────                                         ─────────────────────────────
CadConversionService.ConvertAsync(input, format, deflection, progress, ct)
  ├─ SHA-256(input) → cache key
  ├─ cache hit?  ── yes ──► CadImportResult { FromCache = true }
  └─ miss
       └─ CadSidecarRunner.RunAsync
            ├─ resolve command (VP_CAD_CONVERT / VP_CAD_SIDECAR_DIR / VP_CAD_PYTHON / auto-discovery)
            ├─ spawn: python -m cad_convert --input … --output <staging> --format … --deflection … --json-progress
            │     ├─ stdout NDJSON ──► IProgress<CadConversionProgress>
            │     ├─ stderr captured; timeout / cancellation kills the process tree
            │     └─ exit code ≠ 0 or {"stage":"error"} ──► CadSidecarFailedException
            ├─ validate metadata.json (schema 1.x, mm, Y-up, unique ids, safe glb.path)
            ├─ rename <staging> → <cache>/<sha256>/<format>-d<deflection>/
            └─ CadImportResult { GlbPath, MetadataPath, Metadata, FromCache = false }
```

The sidecar is optional: if it is missing, importing CAD files throws
`CadSidecarNotFoundException` with installation instructions and the rest of the editor is
unaffected. The Core side has no NuGet dependency on any CAD library.

## CLI contract (`tools/cad-convert`)

```text
python -m cad_convert --input <path> --output <dir>
                      [--format auto|dxf|step|ifc] [--deflection 1.0] [--json-progress]
```

| Flag | Meaning |
| --- | --- |
| `--input <path>` | Source `.dxf`, `.step` / `.stp`, `.ifc` (`.dwg` is rejected with a conversion hint) |
| `--output <dir>` | Directory for `model.glb` and `metadata.json` (created if missing; stale outputs are removed first) |
| `--format` | `auto` (default) detects by extension, then by content sniffing; or force `dxf` / `step` / `ifc` |
| `--deflection <mm>` | Tessellation / curve-flattening tolerance in millimetres, `0 < d ≤ 1000` (default `1.0`) |
| `--json-progress` | Accepted for explicitness; stdout is always NDJSON |

**stdout** carries one JSON object per line. Non-JSON lines (for example native library chatter)
are ignored by the Core runner.

```json
{"stage":"detect","progress":0.05,"message":"Format: dxf","elapsedMs":0}
{"stage":"parse","progress":0.2,"message":"Scanning 12 model-space entities","elapsedMs":12}
{"stage":"convert","progress":0.45,"message":"Building geometry (stroke width 24.00 mm)","elapsedMs":40}
{"stage":"export","progress":0.85,"message":"Writing model.glb","elapsedMs":95}
{"stage":"done","progress":1.0,"message":"Conversion complete","glb":"model.glb","metadata":"metadata.json","format":"dxf","triangles":512,"nodes":6,"inserts":2,"warnings":2,"elapsedMs":102}
```

On failure the last stdout line is an error event and the exit code is non-zero
(`1` conversion failure, `2` invalid arguments):

```json
{"stage":"error","progress":0.02,"error":"DWG files are not supported by cad-convert yet.","code":"unsupported_format","hint":"Convert the DWG to DXF first …","elapsedMs":1}
```

Error codes: `invalid_input`, `unsupported_format`, `dependency_missing`, `invalid_arguments`,
`conversion_failed`, `internal_error`. A traceback for unexpected errors goes to stderr.

## Outputs

- **`model.glb`** — glTF 2.0 binary: triangles (POSITION / NORMAL / uint32 indices), one mesh per
  geometry-bearing node, PBR metallic-roughness materials with linear `baseColorFactor`
  (`metallicFactor 0`, `roughnessFactor 0.85`, `doubleSided true`), glTF node names mirroring the
  metadata tree and `extras: { id, kind, sourceId }`. All transforms are baked into vertices:
  **millimetres, Y-up, right-handed** (CAD Z-up `(x, y, z)` → glTF `(x, z, -y)`).
- **`metadata.json`** — camelCase document (schema `1.0`):

| Field | Content |
| --- | --- |
| `schemaVersion`, `generator` | `"1.0"`, `cad-convert <version>` |
| `source` | `path`, `fileName`, `format` (`dxf` / `step` / `ifc`), `sizeBytes`, `sha256` |
| `sourceUnits`, `sourceUnitScaleToMm` | detected source unit (`mm`, `cm`, `m`, `in`, `ft`, `unitless`, …) and millimetres per source unit |
| `convertedUnits`, `upAxis`, `handedness` | always `mm`, `Y`, `right` |
| `deflection` | effective tolerance in mm |
| `glb` | `path` (`model.glb`), `sizeBytes`, `triangleCount`, `vertexCount`, `nodeCount`, `materialCount` |
| `statistics` | `nodes`, `meshes`, `triangles`, `vertices`, `layers`, `inserts`, `entities`, `skippedEntities` |
| `bbox` | `{ min: [x,y,z], max: [x,y,z] }` in mm (Y-up), or `null` when empty |
| `tree` | nodes: `id`, `name`, `kind`, `sourceId`, `className`, `layer`, `visible`, `triangleCount`, `vertexCount`, `bbox`, `material { name, baseColor, opacity }`, `children`, optional `insert` (placeholders) and `annotations` (DXF text) |
| `blockPlaceholders` | flat DXF INSERT list: `nodeId`, `blockName`, `layer`, `handle`, `position`, `rotationDeg`, `scale`, `attributes` |
| `layers` | layer summary: `name`, `color`, `visible`, `entityCount`, `triangleCount` |
| `warnings` | non-fatal conversion notes (assumed units, skipped entities, unexpanded blocks, tessellation failures) |

`triangleCount`, `vertexCount` and `bbox` on a node **aggregate the node and all its descendants**.
`kind` is one of `root`, `layer`, `placeholder` (DXF); `assembly`, `component` (STEP, IFC);
`project`, `site`, `building`, `storey`, `space`, `region` (IFC spatial containers).

## Supported formats and dependency status

Tested in this repository with Python 3.12, Windows x64:

| Format | Dependency | Status | Source units | Notes |
| --- | --- | --- | --- | --- |
| **DXF** (2D floor plans) | `ezdxf` 1.4.5 + `numpy` 2.5.5 (`requirements.txt`) | Fully working (default path) | `$INSUNITS` → mm; unitless assumed mm + warning | LINE, LWPOLYLINE/POLYLINE (with bulges), CIRCLE, ARC, ELLIPSE, SPLINE, HATCH boundaries → flat ribbons; SOLID/TRACE/3DFACE → filled triangles; TEXT/MTEXT → annotations; INSERT → placeholders (not expanded); model space only |
| **STEP** | `cadquery-ocp` 8.0.1.1.0 (`requirements-step.txt`) | Fully working | Detected from the STEP header text; OpenCASCADE converts geometry to mm | XCAF reader: product names, surface colours, layers, nested assemblies with placements; `BRepMesh_IncrementalMesh` tessellation at `--deflection` mm |
| **IFC** | `ifcopenshell` 0.9.0.post1 (`requirements-ifc.txt`) | Fully working | `ifcopenshell.util.unit.calculate_unit_scale` → mm | Project/Site/Building/Storey/Space hierarchy, contained products, world-coordinate tessellation, dominant surface-style colour + transparency per product |
| **DWG** | — | Not supported in this slice | — | Clear `unsupported_format` error with a hint to export DXF (AutoCAD Save As, ODA File Converter, LibreDWG `dwg2dxf`) |

DXF details and limits: ribbon width adapts to the drawing diagonal (`0.2 %`, clamped to
1–30 mm) so lines stay visible at plant scale; `--deflection` is the curve-flattening distance in
mm. Layers that are off or frozen keep their node with `visible: false` and no geometry. Block
definitions are never expanded — `INSERT`s are captured as placeholders for M8 equipment alignment:
`position` (mm, Y-up), `rotationDeg` around +Y (counter-clockwise from above, equal to the DXF
rotation) and `scale` along glTF X/Y/Z (`[dxf xscale, dxf zscale, dxf yscale]`), plus ATTRIB
`tag → value` in `attributes`. Paper-space layouts, dimensions, leaders and other unsupported
entities are skipped and summarised in `warnings` / `statistics.skippedEntities`.

STEP / IFC limits: only one colour hint per product (dominant material); STEP layer visibility is
not evaluated; IFC products are tessellated sequentially in one thread; no clipping/sectioning.

## Installation

The sidecar lives in `tools/cad-convert` and is discovered automatically by walking up from the
Core application directory to `tools/cad-convert/cad_convert/__main__.py`. Create its virtual
environment once (Python 3.10+; 3.12 tested):

```powershell
# Windows (PowerShell), from the repository root
py -3 -m venv tools\cad-convert\.venv
tools\cad-convert\.venv\Scripts\python.exe -m pip install -r tools\cad-convert\requirements.txt              # DXF (required)
tools\cad-convert\.venv\Scripts\python.exe -m pip install -r tools\cad-convert\requirements-step.txt         # STEP (optional)
tools\cad-convert\.venv\Scripts\python.exe -m pip install -r tools\cad-convert\requirements-ifc.txt          # IFC (optional)
tools\cad-convert\.venv\Scripts\python.exe -m pip install -r tools\cad-convert\requirements-dev.txt          # pytest (tests)
```

```bash
# Linux / macOS
python3 -m venv tools/cad-convert/.venv
tools/cad-convert/.venv/bin/python -m pip install -r tools/cad-convert/requirements.txt
tools/cad-convert/.venv/bin/python -m pip install -r tools/cad-convert/requirements-step.txt
tools/cad-convert/.venv/bin/python -m pip install -r tools/cad-convert/requirements-ifc.txt
```

`requirements-step.txt` / `requirements-ifc.txt` already include `requirements.txt`. The `.venv`
is git-ignored. If a format's dependency is missing the sidecar answers with a
`dependency_missing` error naming the exact `pip install -r requirements-*.txt` command.

Environment variables (options on `CadSidecarOptions` take precedence):

| Variable | Purpose |
| --- | --- |
| `VP_CAD_CONVERT` | Full sidecar command prefix, e.g. `C:\py\python.exe -m cad_convert` or a wrapper script; replaces Python discovery |
| `VP_CAD_SIDECAR_DIR` | Directory containing `cad_convert/` (instead of the upward search) |
| `VP_CAD_PYTHON` | Python interpreter used for `-m cad_convert`, may include arguments (`py -3`) when no command override is set |
| `VP_CAD_CACHE_DIR` | Conversion cache root (default `%LOCALAPPDATA%\VirtualPathCore\cad-cache`) |

Resolution order: `SidecarCommand` / `VP_CAD_CONVERT` → executable + args; otherwise the sidecar
directory (option → env → upward search), then the interpreter (option → `VP_CAD_PYTHON` →
`<sidecar>/.venv` → `py -3` / `python3` / `python` on PATH), then `-m cad_convert`. The sidecar is
launched with `PYTHONPATH` prefixed by the sidecar directory, `PYTHONIOENCODING=utf-8`,
`PYTHONUNBUFFERED=1`, `PYTHONDONTWRITEBYTECODE=1`, stdin closed and no console window.

## Core API

```csharp
var service = new CadConversionService(new CadSidecarOptions
{
    CacheDirectory = @"D:\cache\cad",   // null → VP_CAD_CACHE_DIR → %LOCALAPPDATA%\VirtualPathCore\cad-cache
    Timeout = TimeSpan.FromMinutes(5),  // default; kills the sidecar process tree on expiry
    Deflection = 1.0,                   // optional default for all calls
    EnableCache = true                  // false → always convert into a fresh temp directory
});

CadSidecarAvailability availability = service.CheckSidecar(); // never throws; Problem + Hint when unavailable
CadImportResult? cached = await service.TryGetCachedAsync("plan.dxf"); // never runs the sidecar

var progress = new Progress<CadConversionProgress>(p => Console.WriteLine(p)); // or any IProgress<T>
CadImportResult result = await service.ConvertAsync("plant.ifc", format: "auto", deflection: 1.0,
                                                    progress: progress, cancellationToken: ct);

string glb = result.GlbPath;                 // absolute, e.g. <cache>/<sha256>/auto-d1/model.glb
CadNode root = result.Tree[0];               // structure tree, mm / Y-up
CadBlockPlaceholder p = result.BlockPlaceholders[0]; // DXF block INSERTs for M8
foreach (CadNode node in result.EnumerateNodes()) { /* ... */ }
```

- **Progress**: the service reports `start` (0.0), then forwards the sidecar's `detect`, `parse`,
  `convert`/`tessellate`, `export`, `done` events, or a single `cache` event (1.0) on a cache hit.
- **Errors** (all derive from `CadConversionException` with a stable `Code`):
  `CadSidecarNotFoundException` (`sidecar_not_found`, message includes an install hint),
  `CadSidecarFailedException` (`sidecar_failed`, carries `ExitCode`, `ErrorLine`, `ErrorCode`,
  `Hint`, full `Stderr`), `CadSidecarTimeoutException` (`sidecar_timeout`),
  `CadOutputInvalidException` (`invalid_output`). Missing input → `FileNotFoundException`; bad
  format/deflection → `ArgumentException` / `ArgumentOutOfRangeException`; caller cancellation →
  `OperationCanceledException` (process tree killed, staging removed).
- **Timeouts**: `CadSidecarOptions.Timeout` (default 5 minutes); zero/negative disables it.
- **Metadata validation**: schema `1.x`, `convertedUnits == "mm"`, `upAxis == "Y"`, source format
  in `dxf|step|ifc`, `glb.path` relative and inside the output directory, unique non-empty node ids,
  placeholder nodes carry an insert payload, bounding boxes finite with `min ≤ max`.

## Caching

- Key: **input SHA-256** + requested format (`auto` / `dxf` / `step` / `ifc`) + deflection, layout
  `<cache>/<sha256>/<format>-d<deflection>/metadata.json` + `model.glb`.
- The sidecar writes into `<cache>/<sha256>/<format>-d<deflection>.tmp-<guid>/`; the directory is
  renamed into place only after outputs exist and metadata validates, so a cache entry is always
  complete. Failed or cancelled runs delete their staging directory and are never cached.
- A cache hit is accepted only when `metadata.json` parses, validates, matches the input SHA-256 and
  the GLB file exists. Incomplete or damaged entries are re-converted and replaced.
- Use `CadConversionService.ComputeFileSha256` / `TryGetCachedAsync` / `GetCacheEntryDirectory`
  to inspect or pre-warm the cache. Clearing the cache is a plain directory delete.

## Tests

```powershell
# C# (no Python required: fake process factory + scripted fake Python script; real sidecar test
# returns early when the venv or ezdxf is unavailable)
dotnet test VirtualPathCore.sln

# Python sidecar (skips STEP/IFC tests cleanly when cadquery-ocp / ifcopenshell are not installed)
tools\cad-convert\.venv\Scripts\python.exe -m pytest tools\cad-convert\tests -q
```

## Limits and next steps (M8)

- **Native DWG** is not implemented (DXF only); a future slice can add ODA/LibreDWG or a native
  reader behind the same CLI contract.
- **Full M1b UI** (format picker, import dialog, layer tree, mapping hints) is not part of this slice.
- **M8 placeholder alignment**: `blockPlaceholders` (and placeholder nodes with `insert`) provide
  block name, glTF-frame position/rotation/scale and ATTRIB tags to match DXF blocks / IFC
  elements to equipment library models and replace the placeholder with the real equipment model.
- **Large IFC** (>100 MB) currently tessellates sequentially in Python; parallel iteration or a
  geometry pre-filter is the main optimisation if conversion approaches the 3-minute budget.
- **Multiple materials per product** are collapsed to the dominant one; per-face material groups
  would need multi-primitive meshes in the GLB writer.
- **DXF** imports model space only, text as metadata, blocks as placeholders; dimensions/leaders
  are skipped with warnings. Entities are grouped per layer (not per entity).
