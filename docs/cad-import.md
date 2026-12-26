# CAD Import Pipeline (DXF / STEP / IFC → glTF + metadata)

Milestone **M1b**: a standalone Python sidecar converts CAD files into `model.glb` (Y-up, millimetres,
right-handed) plus `metadata.json`; `VirtualPathCore` wraps it with a cache, progress reporting,
timeout/cancellation and actionable errors; and the desktop editor adds the **CAD import wizard** and
the **M8 placeholder ↔ equipment alignment** dialog on top of the same `CadImportResult`. The converted
GLB mesh itself is not rendered in the viewport yet (see [Limits and next steps](#limits-and-next-steps)).

| Area | Code |
| --- | --- |
| Core models | `VirtualPathCore/Models/Cad/` (`CadMetadata`, `CadNode`, `CadVec3`, `CadBlockPlaceholder`, `CadImportResult`, `CadConversionProgress`, `CadImportModels`, `CadAlignment`) |
| Sidecar runner | `VirtualPathCore/Services/Cad/CadSidecarRunner.cs`, `CadSidecarLocator.cs`, `CadSidecarProcess.cs`, `CadSidecarOptions.cs` |
| Import service + cache | `VirtualPathCore/Services/Cad/CadConversionService.cs` |
| Metadata reader / validator | `VirtualPathCore/Services/Cad/CadMetadataJson.cs` |
| Exceptions | `VirtualPathCore/Services/Cad/CadExceptions.cs` |
| Import planner (UI-free) | `VirtualPathCore/Services/Cad/CadImportPlanner.cs` |
| Placeholder matcher + alignment applier (UI-free) | `VirtualPathCore/Services/Cad/CadPlacementMatcher.cs`, `CadPlacementAlignment.cs` |
| Wizard / alignment view models | `VirtualPathCore/ViewModels/CadImportViewModel.cs`, `CadAlignmentViewModel.cs` |
| Dialogs | `VirtualPathCore/Views/CadImportWindow.axaml(.cs)`, `CadAlignmentWindow.axaml(.cs)`; menu entries in `Views/Components/AppMenu.axaml`, re-run button in `Views/MainWindow.axaml` |
| Python sidecar | `tools/cad-convert/` (`cad_convert/`, `tests/`, requirements files, README) |
| Tests | `VirtualPathCore.Tests/CadSidecarTests.cs`, `CadConversionServiceTests.cs`, `CadImportWizardTests.cs`, `CadPlacementMatcherTests.cs`, `CadPlacementIntegrationTests.cs`, `tools/cad-convert/tests/` |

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

## GLB reference rendering in the editor

After a conversion is applied to the plant (wizard step 5, or loading a project whose `PlantLayout.CadSource`
exists), `MainViewModel.RefreshCadReference` (`ViewModels/MainViewModel.Plant.cs`) loads the cached `model.glb`
into the 3D scene through `CadGlbSceneLoader` (`Services/CadGlbSceneLoader.cs`):

- **Import**: `CadGlbSceneLoader.Load(CadImportResult)` / `Load(PlantCadSource)` resolves the GLB path (absolute,
  relative to the output / metadata directory, or relative to an optional project base directory) and calls the
  existing `ModelImporterService.ImportModel(path, sceneService)` (indexed primitives, POSITION / NORMAL /
  TEXCOORD_0, node TRS, PBR factors, base-colour / normal textures). Imported roots are wrapped in a
  `CAD Reference · <file>` scene root tagged with the `CadReference` custom property (`CadReferenceSource` holds the
  absolute GLB path, imported mesh objects carry `CadReferenceRole = geometry`). The wrapper is scaled by `0.001`
  because the sidecar writes millimetres / Y-up / right-handed, matching the plant layout (mm → scene metres).
- **Scene behaviour**: the reference root is a normal scene root, filtered out of `.vpproj` saves and auto-save
  exactly like plant visuals and generated stations (`MainViewModel.SceneRootsForSave`, `IsGeneratedSceneRoot`). A
  new CAD import replaces the previous reference root (no stacking); playback keeps recolouring station objects
  independently and never touches the reference materials. On project open the reference is restored from the
  persisted `PlantLayout.CadSource` (`GlbPath`), so no re-conversion is needed.
- **Visibility toggle**: **File → Show / Hide CAD Reference Model** (`ToggleCadReferenceCommand`, localized keys
  `MenuToggleCadReference`, `VmCadReferenceShown` / `VmCadReferenceHidden`) flips `Active` across the reference
  subtree (`CadGlbSceneLoader.SetSubtreeActive`) while keeping the geometry loaded, so toggling is instant.
- **Failure handling**: a missing / unreadable / malformed GLB or one without mesh geometry never throws;
  `HasCadReference` stays false, `CadReferenceStatus` records the reason (`VmCadReferenceMissing`), and the rest of
  the editor keeps working. Missing files are retried on the next plant change or toggle.
- **Limits**: imports what the glTF importer supports — indexed primitives and node TRS (node `matrix` rotation /
  scale is ignored, translation is read), PBR factors and external / embedded base-colour and normal textures; skins,
  morph targets and animations are not applied; CAD layers render with the GLB materials only (no layer tree or
  per-layer visibility) and the reference sits at the drawing origin with no extra drawing-to-plant offset.

## Desktop UI: CAD import wizard (M1b)

| Entry point | Where |
| --- | --- |
| Import CAD File... | **File → Import CAD File...** (also `MainViewModel.ImportCadCommand`, `ShowCadImportAsync(path)`) |
| Align CAD Placeholders... | **File → Align CAD Placeholders...** and the **Plant** sidebar tab button above the plant tree |
| Export Geometry JSON... | **File → Export → Export Geometry JSON...** (see `docs/plant-and-equipment.md`) |

The logic is UI-free: `CadImportViewModel` (`ViewModels/CadImportViewModel.cs`) is a small state machine
(`Idle → Converting → Success | Error | Cancelled`) that takes an injected converter delegate (the
production default calls `CadConversionService.ConvertAsync`); `CadImportWindow` only binds to it.

1. **Pick a file**: the picker filters `*.dxf;*.dwg;*.step;*.stp;*.ifc`. The wizard shows the path, the
   detected format badge (`DXF`, `STEP`, `IFC`, or `DWG (not supported — export as DXF first)`) and
   pre-fills the import name from the file stem.
2. **Options**: requested format (`auto` / `dxf` / `step` / `ifc`), deflection in millimetres (default
   `1.0`, valid `0 < d ≤ 1000`), target (**New zone** or an existing zone — the selected line's zone is
   preselected when a line / station / zone is selected in the plant tree) and an optional name.
   **New zone** creates the zone named after the import name plus a line `CAD Import`; an existing zone
   receives a new line named after the import name. If no plant exists yet, the plant is created too.
3. **Convert**: `CadImportViewModel.StartCommand` validates the request via
   `CadImportPlanner.TryBuildPlan`, then runs the converter with a progress sink (`CadProgressRelay`
   stays on the UI thread when a `SynchronizationContext` exists). The dialog shows a progress bar, the
   percentage, localized stage text (`Detect`, `Parse`, `Convert`, `Export`, `Done`, `Cache`) and the
   sidecar message. **Cancel conversion** cancels the token; the service kills the process tree and
   removes staging output, the wizard enters `Cancelled` and nothing is imported.
4. **Error card**: failures are mapped by `CadImportPlanner.DescribeError` to a stable code, localized
   title, technical message and a remediation hint:
   - `sidecar_not_found` → install `tools/cad-convert` + `.venv` or set `VP_CAD_CONVERT` / `VP_CAD_SIDECAR_DIR` (`docs/cad-import.md`);
   - `unsupported_format` (DWG or anything else the sidecar rejects) → export as DXF (AutoCAD Save As, ODA File Converter, LibreDWG `dwg2dxf`);
   - `dependency_missing` → install `requirements-step.txt` / `requirements-ifc.txt` in the sidecar venv;
   - `sidecar_timeout` → converter was killed and partial output discarded; simplify the drawing or raise `CadSidecarOptions.Timeout`;
   - `invalid_output` → missing / invalid `model.glb` or `metadata.json`;
   - `input_missing`, `invalid_arguments`, `io_error`, `conversion_failed`.
   DWG files and invalid deflection values are rejected before the sidecar starts (validation card).
5. **Success summary**: format, deflection, node / layer / triangle / vertex counts, placeholder count,
   bounding-box size, output file name (and `(from cache)`), warning count and the warning lines. The
   conversion is already applied to the plant as **one undoable step**: the zone / line is created,
   `PlantLayout.CadSource` (`Models/Plant/PlantCadSource.cs`) records the input path, file name, format,
   deflection, SHA-256, GLB / metadata cache paths, counts and timestamp, and the new line is selected.
   The dialog then offers **Open placeholder alignment...** (continues with §M8 below) or **Finish**.
   After finishing, **Align CAD Placeholders...** re-opens the alignment step for the last import.

## M8: placeholder ↔ equipment alignment

`CadPlacementCandidates.FromImportResult` extracts the placeholders to align:

- **DXF**: every `blockPlaceholders` entry (block name, layer, handle, insertion position in mm Y-up,
  `rotationDeg`, scale, ATTRIB dictionary); when the flat list is absent, placeholder nodes with an
  `insert` payload are used.
- **IFC / STEP**: every `component` node with a finite bounding box (name, class name, position = centre
  of the bbox in X/Z at the bbox base Y, rotation 0).

### Matcher (`CadPlacementMatcher`, pure, deterministic)

- **Tokenization**: lowercase, split on non-alphanumeric separators and on ASCII letter / digit / CJK
  boundaries (`CNC_VMC850` → `cnc`, `vmc`, `850`; `VMC-850` → `vmc`, `850`; `加工中心` stays one token).
- **Bilingual alias expansion**: common plant terms expand into concept tokens, e.g.
  `加工中心` → machining / center / cnc / vmc, `CONVEYOR` → belt conveyor (unless a `ROLLER` / `滚筒`
  token is present), `输送带` → conveyor + belt, `滚筒线` → conveyor + roller, `激光打标` → marker + laser, …
  (full table in `CadPlacementMatcher.Aliases`).
- **Query tokens**: block / component name tokens (weight 1.0), plus class name and attributes whose key
  contains `type`, `model`, `class`, `category`, `kind`, `equip` (weight 0.5). Tag-like attributes
  (`EQ_TAG`, `HANDLE_REF`, …) are ignored. Generic words (`eq`, `equipment`, `block`, `insert`, `ifc`,
  `component`, …) and single letters are stop words.
- **Model profile**: query token weight in a model is the best match across id tokens (1.0), tags (0.9),
  display name (0.8) and category (0.5). `score = Σ(queryWeight × modelWeight) / Σ(queryWeight)` in
  `[0, 1]`; alias-expanded tokens carry 0.85 × the seed token weight.
- **Decision**: matched when the top score is `≥ 0.5` and leads the runner-up by `≥ 0.15`; ties are
  broken by library order for reporting. Otherwise the result is unmatched with `reason` =
  `ambiguous` (close top two, e.g. bare `CNC`), `below_threshold`, `no_tokens` or `empty_library`.
  Threshold and margin are parameters of `CadPlacementMatcher.Match`.

Sample set (10 typical names, asserted in `CadPlacementMatcherTests`): `CNC_VMC850`, `VMC-850`,
`加工中心` → `eq.cnc.vmc850@1.2.0`; `CONVEYOR`, `BELT` → `eq.conveyor.belt@1.0.0`; `PALLETIZER` →
`eq.robot.palletizer@1.2.0`; `WRAPPER` → `eq.wrapper.stretch@1.0.0`; `LATHE` → `eq.cnc.lathe@2.1.0`;
`WASHER` → `eq.washer.ultrasonic@1.0.0`; `MARKER` → `eq.marker.laser@1.0.0` → **10 / 10 (100 %)**,
above the ≥ 80 % acceptance target. `LASER`, `SORTER`, `PACKER`, `VISION`, `ROBOT_PALLETIZER`,
`STRETCH_WRAPPER`, `ROLLER_CONVEYOR`, `CNC_LATHE` and attribute hints are covered as well.

### Alignment dialog

`CadAlignmentViewModel` lists one row per placeholder: source name, kind badge (DXF block / IFC
component / STEP component), layer / class / up to two attributes, position (`X … · Y … · Z … mm`),
rotation, auto-match status (`Auto-matched`, `Manual`, `Unmatched (<reason>)`), confidence percentage
and an editable model combo box (`Unmatched` + every library model). Counts (`N placeholder(s) · matched ·
unmatched`, `Auto-match: x of y (z%)`) update live.

**Apply to Plant** creates a `PlantStation` for every matched row inside the line created by the wizard
(or the current selection's line when no import line exists): `ModelId` is the library id, the transform
takes the CAD position (mm) and `rotY` from `rotationDeg`, footprint / clearance come from the equipment
model definition (`PlantStationPlacement.DefaultFootprint`), and names are made unique within the line.
Unmatched / unknown-model / non-finite rows are skipped and reported (`CadAlignmentApplyResult.Skipped`
with `unmatched`, `unknown_model`, `invalid_position`); the first added station is selected. Applying is
a single undoable step; the import itself is another. Aligned stations are therefore validated by the
same OBB / clearance rules as the simulator (`docs/plant-and-equipment.md`, `PlantGeometryService`).

Limits of the alignment slice: positions and rotations are shown read-only in the dialog (CAD transform is
used verbatim; edit them afterwards in the station inspector), scale from the DXF insert is ignored, and
IFC spatial containers / STEP assemblies are not listed — only leaf `component` nodes.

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
# C# (no Python required: fake process factory + scripted fake Python script; wizard / matcher / geometry /
# GLB reference loader tests are UI-free; real-sidecar + DXF→alignment / DXF→GLB→scene integration tests return
# early when the venv or ezdxf is unavailable)
dotnet test VirtualPathCore.sln          # 658 tests currently

# Python sidecar (skips STEP/IFC tests cleanly when cadquery-ocp / ifcopenshell are not installed)
tools\cad-convert\.venv\Scripts\python.exe -m pytest tools\cad-convert\tests -q   # 24 passed
```

New Core test files: `CadImportWizardTests.cs` (planner, request validation, error mapping, wizard state
machine: idle → converting → success / error / cancel, plant apply + undo / redo), `CadPlacementMatcherTests.cs`
(matcher sample set, aliases, ambiguity, attributes, candidates, alignment view model, apply / override /
undo, `CadSource` round-trip), `PlantGeometryServiceTests.cs` (OBB / SAT / clearance / aisles / export),
`CadPlacementIntegrationTests.cs` (tiny DXF with block INSERTs generated with `ezdxf` → real sidecar →
wizard → matcher → stations) and `CadGlbSceneLoaderTests.cs` (tiny in-memory GLB → hierarchy / materials /
mm → m wrapper, missing / malformed files, path resolution, main-editor load / replace / toggle / save filtering
and a real-sidecar GLB integration test).

## Limits and next steps

- **GLB reference rendering limits**: the converted `model.glb` is rendered as a static reference model (see
  "GLB reference rendering in the editor" above); node `matrix` rotation / scale, skins, morph targets, animations,
  a CAD layer tree / per-layer visibility, and an extra drawing-to-plant alignment offset are not implemented, and
  the reference is a visual aid only (it does not feed picking, geometry checks or alignment). Missing GLBs only
  disable the reference.
- **Native DWG** is not implemented (DXF only); the wizard rejects `.dwg` up front with an export-as-DXF
  hint (AutoCAD Save As, ODA File Converter, LibreDWG `dwg2dxf`). A future slice can add ODA / LibreDWG or
  a native reader behind the same CLI contract.
- **Alignment is suggestions + manual combo boxes**: matching is token based with a bilingual alias table
  (no fuzzy edit distance); `CNC` alone is reported ambiguous and unknown block names stay unmatched.
  There is no layer tree / mapping editor, no per-row position editing and no automatic re-alignment when
  the library changes. Scale from DXF inserts is not applied.
- **Large IFC** (>100 MB) currently tessellates sequentially in Python; parallel iteration or a
  geometry pre-filter is the main optimisation if conversion approaches the 3-minute budget.
- **Multiple materials per product** are collapsed to the dominant one; per-face material groups
  would need multi-primitive meshes in the GLB writer.
- **DXF** imports model space only, text as metadata, blocks as placeholders; dimensions/leaders
  are skipped with warnings. Entities are grouped per layer (not per entity).
