# Plant Hierarchy, Equipment Library & Scenario v1 Interop

Milestone **M1a** foundation and **M8** geometry/alignment slice: whole-plant hierarchy, equipment model library,
read/write interop with the `virtual-path-sim` **Scenario v1** contract, the editor panels that make the plant
hierarchy and equipment library usable in the app (plant explorer, library browser, station inspector, Scenario
import/export and a placeholder 3D visualisation), the **CAD import wizard + placeholder alignment** UI (M1b / M8)
and the in-process **geometry service** (OBB overlap, clearance, aisle checks, bbox queries and JSON export) that
mirrors the simulator's layout rules. The data layer is plain .NET code in `VirtualPathCore` with no UI
dependencies; the editor logic lives in UI-free view models that are covered by unit tests.

| Area | Code |
| --- | --- |
| Plant hierarchy | `VirtualPathCore/Models/Plant/` (`PlantLayout`, `PlantZone`, `PlantLine`, `PlantStation`, `PlantEquipment`, `StationTransform`, `StationFootprint`, `StationProcess`, `ProcessTimeDistribution`, `StationBuffer`) |
| Plant validation / ids | `PlantLayoutValidator`, `PlantIdGenerator`, `PlantIds`, `PlantValidationException` |
| Plant JSON | `PlantLayoutJson` (standalone), `ProjectData.PlantLayout` + `ProjectService.LoadPlantLayout` (`.vpproj` section) |
| CAD provenance | `VirtualPathCore/Models/Plant/PlantCadSource.cs` (`PlantLayout.CadSource` → `cadSource` / `CadSource` in JSON) |
| Geometry service | `VirtualPathCore/Models/Plant/PlantGeometry.cs`, `VirtualPathCore/Services/PlantGeometryService.cs` |
| Equipment library | `VirtualPathCore/Models/Equipment/` + `EquipmentLibrary`, `BuiltinEquipmentSources` |
| Starter manifest | `VirtualPathCore/Resources/Equipment/equipment-library.json` |
| Scenario v1 | `VirtualPathCore/Models/Scenario/ScenarioV1.cs`, `ScenarioV1Json`, `ScenarioV1Mapper` |
| Plant editor workspace | `VirtualPathCore/ViewModels/PlantEditorViewModel.cs`, `PlantTreeNode`, `LibraryModelItem`, `StationInspectorViewModel`, `MainViewModel.Plant.cs`, `PlantStationPlacement`, `PlantChangeCommand` |
| CAD import wizard + alignment | `Models/Cad/CadImportModels.cs`, `Models/Cad/CadAlignment.cs`, `Services/Cad/CadImportPlanner.cs`, `Services/Cad/CadPlacementMatcher.cs`, `Services/Cad/CadPlacementAlignment.cs`, `ViewModels/CadImportViewModel.cs`, `ViewModels/CadAlignmentViewModel.cs`, `Views/CadImportWindow.axaml(.cs)`, `Views/CadAlignmentWindow.axaml(.cs)` |
| Placeholder 3D visualisation | `VirtualPathCore/Services/PlantSceneBuilder.cs` |
| Desktop UI | `VirtualPathCore/Views/MainWindow.axaml` (sidebar **Plant** tab, station inspector), `Views/Components/AppMenu.axaml`, `Resources/Localization/Strings.*.axaml` |

## Conventions

- Units are **millimetres**, angles **degrees**, time **seconds**; right-handed **Y-up** (the Scenario v1 / glTF convention).
- `pos = [x, y, z]`, `y` is the base elevation; `rotY` rotates around +Y (counter-clockwise seen from above); `scale` defaults to 1.
- `footprint.size = [width (X), depth (Z)]` before `rotY` is applied; `clearance` is the minimum free gap around the footprint.
- Node ids match `^[A-Za-z][A-Za-z0-9_.-]*$` (max 128 chars) and are unique across the whole plant.
- Equipment model ids match the Scenario v1 `modelId` pattern: `eq.<name>` or `eq.<name>@<major>.<minor>.<patch>`.

## 1. Plant hierarchy

`PlantLayout` is the root: **Plant → Zone → Line → Station → Equipment instances**.

```text
PlantLayout (Id, Name, Description, Zones)
└─ PlantZone (Id, Name, Lines)
   └─ PlantLine (Id, Name, Stations)
      └─ PlantStation (Id, Name, ModelId, Transform, Footprint, Process?, Buffer?, Tags, Equipment)
         └─ PlantEquipment (Id, Name, ModelId, Transform [station-relative], Tags)
```

### Ids and tree operations

`PlantLayout` keeps ids stable and unique by validating every id added through the tree API and
auto-generating missing ones:

| Node | Generated id | Notes |
| --- | --- | --- |
| Zone | `zone_1`, `zone_2`, … | `PlantIdGenerator.NextZoneId` |
| Line | `line_1`, `line_2`, … | `PlantIdGenerator.NextLineId` |
| Station | `st_10`, `st_20`, `st_30`, … | step 10, matching the Scenario v1 examples (`PlantIdGenerator.NextStationId`) |
| Equipment | `eqp_1`, `eqp_2`, … | `PlantIdGenerator.NextEquipmentId` |

The generator scans all existing ids (including the plant root id) for the prefix and takes the highest
numeric suffix + step. Duplicate or invalid ids throw `PlantValidationException` before the tree is modified.

```csharp
var plant = PlantLayout.Create("Machining cell", "plant_demo");
var zone  = plant.AddZone("Machining Hall");
var line  = plant.AddLine(zone.Id, "Line A");
var st    = plant.AddStation(line.Id, "eq.cnc.vmc850@1.2.0", "VMC 850 #1");
st.Transform = StationTransform.At(1200, 0, 4800, rotY: 90);
st.Footprint = StationFootprint.Create(width: 2400, depth: 2200, clearance: 1000);
st.Process   = new StationProcess { CycleTime = ProcessTimeDistribution.Triangular(55, 65, 80), Setup = 600 };
st.Buffer    = new StationBuffer { In = new BufferCapacity { Capacity = 6 } };
var scanner  = plant.AddEquipment(st.Id, "eq.sensor.post@1.0.0", "Safety Scanner");

plant.FindStation("st_10");                 // also FindZone / FindLine / FindEquipment
plant.LocateStation("st_10");               // zone + line + indices
plant.EnumerateStations();                  // ordered stations across every zone/line
plant.MoveStation(st.Id, anotherLine.Id, 0);
plant.MoveLine(line.Id, anotherZone.Id, 0);
plant.MoveZone(zone.Id, 1);
plant.MoveEquipment(scanner.Id, anotherStation.Id, 0);
plant.RemoveStation("st_10");               // cascade; RemoveZone / RemoveLine / RemoveEquipment too
```

`StationProcess` mirrors the Scenario v1 `process` block. `ProcessTimeDistribution` supports exactly the
schema variants — `constant` (`value`), `uniform` (`min`, `max`), `triangular` (`min`, `mode`, `max`),
`normal` (`mean`, `stdDev`, optional `min`/`max`), `lognormal` (`mu`, `sigma`), `exponential` (`mean`) and
`empirical` (`samples[]`) — with factory helpers (`ProcessTimeDistribution.Triangular(...)` etc.) and
`Validate()`. Unused fields stay `null` and are never serialized for the active distribution.

### Validation

`plant.Validate()` returns `IReadOnlyList<ValidationIssue>` (`Code`, `Path`, `Message`); `EnsureValid()`
throws `PlantValidationException`. Checks cover: schema version, root name, id syntax and global uniqueness,
station/equipment `modelId` presence and pattern, finite transform values and `scale > 0`, footprint
`width/depth > 0` and `clearance >= 0`, process ranges/distributions, buffer capacities `>= 0`, and tag
uniqueness/length.

### JSON

Standalone documents use camelCase (`PlantLayoutJson.Save` / `Load` / `Serialize` / `Deserialize`):

```json
{
  "schemaVersion": "1.0",
  "id": "plant_demo",
  "name": "Machining cell",
  "zones": [{
    "id": "zone_1", "name": "Machining Hall",
    "lines": [{
      "id": "line_1", "name": "Line A",
      "stations": [{
        "id": "st_10", "name": "VMC 850 #1", "modelId": "eq.cnc.vmc850@1.2.0",
        "transform": { "pos": [1200, 0, 4800], "rotY": 90, "scale": 1 },
        "footprint": { "size": [2400, 2200], "clearance": 1000 },
        "process": { "cycleTime": { "dist": "triangular", "min": 55, "mode": 65, "max": 80 }, "setup": 600 },
        "buffer": { "in": { "capacity": 6 } },
        "tags": [], "equipment": [{ "id": "eqp_1", "name": "Safety Scanner", "modelId": "eq.sensor.post@1.0.0", "transform": { "pos": [0, 0, 0], "rotY": 0, "scale": 1 }, "tags": [] }]
      }]
    }]
  }]
}
```

`.vpproj` files embed the same document as an optional `PlantLayout` section (PascalCase like the rest of the
project file, omitted when absent so existing projects are unchanged):

```csharp
ProjectService.Save(path, roots, animation, name, measurements, sceneGraph, logicGraph, lighting, plantLayout);
var layout = ProjectService.LoadPlantLayout(path); // null when the project has no plant section
```

## 2. Equipment library

The starter manifest ships as a resource copy of
[`VirtualPathCore/Resources/Equipment/equipment-library.json`](../VirtualPathCore/Resources/Equipment/equipment-library.json)
and is available at runtime via `EquipmentLibrary.LoadDefault()` / `EquipmentLibrary.DefaultManifestPath`
(`Resources/Equipment/equipment-library.json` next to the binaries). Custom libraries are plain JSON files
with the same shape.

```json
{
  "schemaVersion": "1.0",
  "name": "Virtual Path Core Starter Equipment Library",
  "description": "…",
  "models": [{
    "id": "eq.cnc.vmc850@1.2.0",
    "name": "CNC Vertical Machining Center VMC850",
    "category": "machining",
    "source": "builtin:placeholder/cnc-vmc850",
    "footprint": { "width": 2400, "depth": 2200, "height": 2400 },
    "clearance": 1000,
    "tags": ["cnc", "milling", "machining"],
    "version": "1.2.0",
    "contentHash": "<64-char lowercase SHA-256 hex>",
    "description": "…"
  }]
}
```

| Field | Meaning |
| --- | --- |
| `id` | Full versioned identifier `eq.<name>@<major>.<minor>.<patch>`; must agree with `version` |
| `name`, `category`, `tags` | Display name, category slug, searchable tags |
| `source` | `builtin:<registry id>` or a path relative to the manifest directory pointing at a `.glb` / `.gltf` file |
| `footprint` | `width` (X), `depth` (Z), `height` (Y) in millimetres, each `>= 0` |
| `clearance` | Minimum free gap in millimetres (`>= 0`) |
| `thumbnailPath` | Optional preview image path relative to the manifest directory |
| `version` | `major.minor.patch` (numeric only) |
| `contentHash` | See below |
| `description` | Optional notes (used to document placeholder mappings) |

### Sources and starter manifest mapping

`builtin:` references must exist in `BuiltinEquipmentSources.All`, which is derived from real code so a
manifest cannot point at an invented id:

- `builtin:part/<id>` — an entry of `PartsLibrary.All` (`roller`, `carton`, `pallet`, `bolt`, `flange`, `bracket`, `sensor-post`, `gear`).
- `builtin:scene/<kebab-scene-id>` — an `IndustrialSceneType` of `IndustrialSceneGenerator` (`inspection-line`, `bin-picking`, `palletizing`, `assembly`, `measurement`, `surface-defect`).
- `builtin:placeholder/<name>` — a documented placeholder for equipment that has no dedicated procedural generator yet (`BuiltinEquipmentSources.IsPlaceholder(source)` is true; no mesh is generated yet).

Starter entries for every model id used by the Scenario v1 examples:

| Model id | Source | Kind |
| --- | --- | --- |
| `eq.conveyor.belt@1.0.0` | `builtin:scene/inspection-line` | real procedural stand-in (belt conveyor parts) |
| `eq.conveyor.roller@1.0.0` | `builtin:part/roller` | real parts-library model |
| `eq.vision.station@1.0.0` | `builtin:scene/inspection-line` | real procedural stand-in (gantry + inspection camera) |
| `eq.robot.palletizer@1.2.0` | `builtin:scene/palletizing` | real procedural stand-in (robot + pallet + infeed conveyor) |
| `eq.sorter.delta@1.0.0` | `builtin:placeholder/sorter-delta` | documented placeholder |
| `eq.packer.carton@1.0.0` | `builtin:placeholder/packer-carton` | documented placeholder |
| `eq.wrapper.stretch@1.0.0` | `builtin:placeholder/wrapper-stretch` | documented placeholder |
| `eq.cnc.lathe@2.1.0` | `builtin:placeholder/cnc-lathe` | documented placeholder |
| `eq.cnc.vmc850@1.2.0` | `builtin:placeholder/cnc-vmc850` | documented placeholder |
| `eq.washer.ultrasonic@1.0.0` | `builtin:placeholder/washer-ultrasonic` | documented placeholder |
| `eq.marker.laser@1.0.0` | `builtin:placeholder/marker-laser` | documented placeholder |

### Content hash

`ComputeContentHash(model)` (and `RefreshContentHash` / `RefreshContentHashes`) returns lowercase SHA-256 hex:

- **Path-based source** whose file exists relative to the manifest directory → SHA-256 of the file bytes.
- **`builtin:` source** (or a missing file) → deterministic SHA-256 of the canonical metadata string
  (`id, name, category, source, footprint width/depth/height, clearance, sorted tags, version, description`).
  Changing any of these fields (or a version bump) changes the hash.

`AddOrUpdate` always recomputes the hash before validating and registering the definition, so call
`RefreshContentHashes()` after a referenced file changes on disk.

### Library API

```csharp
var library = EquipmentLibrary.LoadDefault();          // or Load(path) / FromJson(json)
library.Validate();                                    // IReadOnlyList<ValidationIssue>; EnsureValid() throws
library.Find("eq.cnc.vmc850@1.2.0");                   // exact version
library.Find("eq.cnc.vmc850");                         // latest by semantic version
library.FindAll("eq.cnc.vmc850");                      // all versions, ascending
library.Search(category: "machining");
library.Search(tags: new[] { "cnc", "milling" });      // all tags by default; matchAllTags:false = any
library.Search(text: "VMC850", latestOnly: true);
library.AddOrUpdate(definition, baseDirectory: dir);   // add new or replace same id; recomputes hash
library.Remove("eq.cnc.vmc850@1.2.0");                 // one version; unversioned id removes every version
var next = library.BumpVersion(definition, EquipmentVersionBump.Minor);     // pure copy, not registered
var published = library.PublishNewVersion("eq.cnc.vmc850", EquipmentVersionBump.Patch); // registers new version
library.Save(path);                                    // sets BaseDirectory for relative sources
```

Validation (`Validate(baseDirectory?)`) checks: schema version, id syntax + `@version` suffix + agreement with
`version`, duplicate full ids, required name/category/source, known `builtin:` ids or existing relative
`.glb`/`.gltf` files (no absolute paths, drive letters, URIs or `..`), optional thumbnail path safety/existence,
non-negative finite footprint sizes, clearance `>= 0`, tag rules, SHA-256 format and staleness.

## 3. Scenario v1 interop

`ScenarioV1` (`VirtualPathCore/Models/Scenario/ScenarioV1.cs`) is a DTO for
`virtual-path-sim/contracts/schemas/scenario.v1.schema.json`:

- zones → lines → stations (`id`, `name`, `modelId`, `transform`, `footprint`, `process`, `buffer`, `tags`),
  products (`route`, `bom`), orders, shifts/breaks, aisles, connections, simulation and metadata;
- strings keep the exact schema values (`"mm"`, `"s"`, `"Y"`, `"constant"`, `"triangular"`, `"conveyor"`, …);
- optional fields that are absent in the source stay `null` and are omitted on write, so a parse → serialize
  round-trip reproduces the original property sets (no invented defaults);
- `ScenarioV1Json` uses camelCase, rejects unknown properties (`UnmappedMemberHandling.Disallow`) and does not
  validate every JSON-Schema constraint (semantic checks are reported by the mapper).

```csharp
var scenario = ScenarioV1Json.Load(path);                          // or Parse(json) / Serialize(scenario) / Save(...)
var library  = EquipmentLibrary.LoadDefault();
var result   = ScenarioV1Mapper.ToPlantLayout(scenario, library);  // ScenarioImportResult { Plant, Issues, IsValid }
var plant    = result.Plant;                                       // PlantLayout with the same ids / transforms / footprints
var back     = ScenarioV1Mapper.ToScenario(plant, scenario);       // rebuild zones from plant, keep products/orders/… from template
var minimal  = ScenarioV1Mapper.ToScenario(plant);                 // no template: p_1 route + 8 h shift + default simulation
```

`ToPlantLayout` resolves every station `modelId` against the supplied library (issue `unknown_model` when
missing; a warning-free import of all three contract examples is asserted in tests) and reports semantic
issues (`duplicate_id`, `id_invalid`, `process_invalid`, `footprint_invalid`, `route_unknown_station`,
`connection_unknown_station`, `order_unknown_product`, `unsupported_units`, …) while still building the plant.
Duplicate/invalid ids are replaced by generated ids so the resulting layout stays structurally valid.

The three reference fixtures are copied from `virtual-path-sim/contracts/examples/` into
`VirtualPathCore.Tests/contracts/` (the sim repository stays the single source of truth) and written to the
`contracts/` folder of the test output; see `VirtualPathCore.Tests/contracts/README.md`.
`ScenarioV1InteropTests` parse them, assert key fields, verify exact semantic round-trips, map to the plant
hierarchy with the starter library, and rebuild the scenario from the plant.

## 4. Desktop editor UI

The M1a UI slice exposes the plant hierarchy and equipment library in the main window. Every editing action goes
through `PlantEditorViewModel` (UI-free, covered by view-model tests) and records a snapshot-based undo step on the
shared `UndoRedoManager` (Ctrl+Z / Ctrl+Y, toolbar and Edit menu).

### Entry points

| Entry point | Where |
| --- | --- |
| Plant explorer + equipment library | Left sidebar tab **Plant**, next to **Scene** at the top of the sidebar |
| Open the Plant tab from the menu | **Window → Plant Layout & Equipment** |
| Import Scenario v1 | **File → Import Scenario JSON...** |
| Export Scenario v1 | **File → Export → Export Scenario JSON...** |
| Import CAD file (wizard) | **File → Import CAD File...** (`CadImportWindow`) |
| Align CAD placeholders | **File → Align CAD Placeholders...**, or the **Align CAD placeholders...** button above the plant tree in the **Plant** tab (`AlignCadPlaceholdersCommand`, enabled after a CAD import) |
| Export plant geometry JSON | **File → Export → Export Geometry JSON...** |
| Station inspector | Right inspector panel, shown automatically while a station is selected in the plant tree |

No new single-key shortcuts are introduced; the existing **Ctrl+Z / Ctrl+Y** undo/redo, **Esc** (clears the station
selection when the inspector shows a station), **Enter / focus loss** (inline rename in the tree, commits the
station name field) and **Delete** (deletes the selected plant node while focus is inside the plant tree, otherwise
the selected scene object as before) apply.

### Plant explorer

- The tree shows **Plant → Zone → Line → Station → Equipment**. Each row shows the node name (editable inline) and
  its stable id on the right; the tooltip of a station / equipment row shows its id and equipment model id.
- Toolbar buttons (also in the tree's right-click menu): **+ Zone**, **+ Line**, **+ Station**, **+ Equipment**,
  **Rename**, **Delete**. Add actions use the selection as context: a line is added to the selected zone (or the zone
  around the current selection), a station to the selected line, and equipment to the selected station. Buttons stay
  disabled when the context is missing and the status line under the toolbar explains what to select.
- Selecting a station sets the shared `MainViewModel.SelectedStation` and opens the station inspector. Selecting a
  scene object in the 3D scene tree (or viewport) clears the station selection; while a station is selected the
  object inspector yields to the station inspector. `Esc` clears the selection.
- Add / rename / delete update the dirty flag (`IsModified`, `*` in the title) and can be undone / redone. Creating
  a plant is part of the first zone's undo step, so undoing the first zone returns to "no plant".

### Equipment library browser

- Located at the bottom of the **Plant** tab; loads `EquipmentLibrary.LoadDefault()`.
- The search box (id / name / category / description / tags) and the **category** and **tag** combo boxes filter
  the list; the clear button resets all filters. Each row shows the model name, a **Placeholder** badge for
  `builtin:placeholder/...` sources, the category and the footprint / clearance in millimetres; the tooltip shows
  the model id and description.
- **Add as station** appends the selected model to the selected line: `ModelId` is the library id, footprint
  `width` / `depth` and `clearance` are copied from the model (1 m × 1 m / 0 mm fallback when the model is unknown),
  the name is the model name made unique within the line, and the station is placed directly beside the previous
  station along +X (`prevX + prevExtentX / 2 + prevClearance + clearance + width / 2`, same Z, `Y = 0`; the previous
  extent accounts for its `rotY`). An empty line starts at the origin. The selected model can also be added as child
  equipment with **+ Equipment**.

### Station inspector

Fields commit on Enter or focus loss; each field is validated, merged into one undo step (per station and field)
and mirrored in the plant tree.

| Field | Property | Rules |
| --- | --- | --- |
| Name | `PlantStation.Name` | trimmed, not empty; tree row name updates immediately |
| Equipment model | `PlantStation.ModelId` | combo of library ids plus the current id when it is unknown; must match `eq.<name>[@<version>]` |
| Position X / Y / Z | `Transform.Pos` (mm) | finite numbers |
| Rotation Y | `Transform.RotY` (deg) | finite number |
| Footprint width / depth | `Footprint.Size` (mm) | finite and `> 0` |
| Clearance | `Footprint.Clearance` (mm) | finite and `>= 0` |

Invalid input is not applied: the field reverts to the stored value and a localized error is shown in the card.

### Scenario v1 import / export

- **File → Import Scenario JSON...** loads a Scenario v1 JSON (`ScenarioV1Json.Load`), maps it with
  `ScenarioV1Mapper.ToPlantLayout(scenario, Library)` and replaces the current plant as one undoable step; the
  imported document is kept as the export template. Semantic issues (`unknown_model`, `route_unknown_station`, ...)
  are listed in a warning dialog while the plant is still built; parse errors are shown as an error dialog and
  leave the current plant untouched.
- **File → Export → Export Scenario JSON...** builds `ScenarioV1Mapper.ToScenario(plant, template)` and writes it with
  `ScenarioV1Json.Save` (file picker, `*.json`). Zones / lines / stations always come from the current plant;
  products, orders, shifts, aisles, connections, simulation and metadata are preserved from the imported template.
  After a new project, a project load, or when no scenario was imported, the template is empty and a minimal
  scenario is synthesised (one product routing through every station, one 8 h shift, default simulation).

### CAD import wizard and placeholder alignment (M1b / M8)

- **File → Import CAD File...** opens the wizard (`CadImportWindow` bound to `CadImportViewModel`): file picker
  (`.dxf / .dwg / .step / .stp / .ifc`) → options (format, deflection, target **New zone** or an existing zone,
  name) → conversion with progress and Cancel → summary or structured error card. The full flow, error codes and
  matcher rules are documented in `docs/cad-import.md`. All wizard logic lives in `CadImportViewModel` (UI-free,
  converter injected) and `CadImportPlanner` (format detection, validation, target options, summaries, error mapping).
- Applying the import (`PlantEditorViewModel.ApplyCadImport`) is one undoable step: creates the plant when missing,
  creates a new zone or appends a new line to the chosen zone (default target: the selected line's / zone's zone,
  otherwise **New zone**), records `PlantLayout.CadSource` and selects the new line. No station is created yet.
- **Open placeholder alignment...** after success, or **Align CAD Placeholders...** later (re-runs on
  `PlantEditorViewModel.LastCadImport` / `LastCadImportLineId`), opens `CadAlignmentWindow` bound to
  `CadAlignmentViewModel`: one row per DXF block INSERT or IFC / STEP component with its auto-match, confidence,
  CAD position / rotation (read-only) and a combo box (`Unmatched` + every library model). Counts and auto-match
  rate update live when a row is overridden.
- **Apply to Plant** (`PlantEditorViewModel.ApplyCadAlignment` + `CadAlignmentApplier.BuildStations`) appends a
  `PlantStation` per matched row to the target line as one undoable step: `ModelId` from the library,
  `Transform.Pos` = CAD position in mm, `RotY` = CAD `rotationDeg`, footprint / clearance from
  `PlantStationPlacement.DefaultFootprint(model)`, names made unique within the line. Unmatched, unknown-model and
  non-finite rows are skipped and reported (`unmatched`, `unknown_model`, `invalid_position`); at least one matched
  row is required. The first added station is selected.
- Matching (`CadPlacementMatcher`) is deterministic: tokenize the name (plus class name and type-like attributes),
  expand bilingual aliases (`加工中心`, `CONVEYOR`/`BELT`, `ROLLER`, …), then score weighted coverage of id tokens
  (1.0), tags (0.9), name (0.8) and category (0.5). Accept the top candidate when its score is ≥ 0.5 and it leads
  the runner-up by ≥ 0.15; otherwise return unmatched with reason `ambiguous`, `below_threshold`, `no_tokens` or
  `empty_library`. The 10-name acceptance sample (`CNC_VMC850`, `VMC-850`, `加工中心`, `CONVEYOR`, `BELT`,
  `PALLETIZER`, `WRAPPER`, `LATHE`, `WASHER`, `MARKER`) matches 10 / 10 (≥ 80 % target).
- `PlantCadSource` stores the input path, file name, format, deflection, SHA-256, GLB / metadata cache paths,
  triangle / vertex / node / layer / placeholder / warning counts and import timestamp. It is optional (omitted from
  JSON when absent), cloned with the plant and carried through undo / redo snapshots.

### Geometry service and export (M8)

`PlantGeometryService` (`Services/PlantGeometryService.cs`, pure static) mirrors the `virtual-path-sim`
`ScenarioValidator` layout rules in-process, so the editor and the simulator agree on every result:

| API | Result |
| --- | --- |
| `FootprintOf(station)` → `OrientedFootprint` | rotated rectangle in X/Z from `footprint.size`, `transform.pos` X/Z and `rotY` (same axes as the sim: `axisX = (cos, sin)`, `axisZ = (-sin, cos)`); `Corners()` returns the 4 corners, `Aabb()` the axis-aligned bounds |
| `Overlaps(a, b)` | SAT overlap with tolerance `1e-9`; rectangles that only touch are **not** overlapping |
| `Distance(a, b)` / `EdgeGap(a, b)` | exact minimum point-to-segment distance between the edges in mm; 0 when the rectangles overlap or touch |
| `EvaluatePair(a, b)` / `EvaluatePairs(plant)` | `Overlaps`, `EdgeGapMm`, `RequiredClearanceMm = max(clearanceA, clearanceB)`, `ClearanceSatisfied` |
| `CheckLayout(plant, aisles)` / `QueryOverlaps(plant, aisles)` | sim-compatible violations: `LAYOUT_FOOTPRINT_OVERLAP` first, then `LAYOUT_CLEARANCE_VIOLATION` when `gap + 1e-9 < max(clearanceA, clearanceB)`, then `AISLE_WIDTH_BELOW_MIN` when `width + 1e-9 < minWidth`; entity ids are sorted ordinally; `Message`, `FixHint`, `GapMm`, `RequiredMm` are filled |
| `QueryBbox(plant, stationId, library?)` | 3D AABB (`Min`, `Max`, `Size`, mm) of one station: rotated footprint AABB in X/Z plus `[pos.Y, pos.Y + height]` (model height, or 1800 mm fallback); `null` when the station is unknown |
| `BuildStations(plant, library?)` / `ExportGeometry(plant, library?, aisles?)` | per-station OBB corners, footprint AABB, 3D AABB, height and clearance; every station pair; aisle checks; all violations |
| `ExportGeometryJson(...)` / `ParseGeometryJson(json)` | indented camelCase JSON (`schemaVersion`, `units`, `upAxis`, `stations[]` with `corners`, `footprintAabb`, `aabbMin`, `aabbMax`, `pairs[]`, `aisles[]`, `violations[]`) |

- **File → Export → Export Geometry JSON...** (`MainViewModel.ExportGeometryCommand`; headless equivalent
  `MainViewModel.ExportGeometryToPath(path)`) writes `PlantGeometryService.ExportGeometryJson(plant, library,
  ScenarioTemplate?.Aisles)` to a chosen `*.json` file and reports the file name in `CameraInfo`. Without a plant a
  warning is shown and nothing is written.
- `ScenarioV1Mapper.ToScenario` exports each station's `transform.pos`, `rotY`, `scale` (omitted at 1),
  `footprint.size` and `clearance` (omitted at 0); tests assert the exported values and that mapping a Scenario v1
  document back to a plant produces the identical geometry export (positions, corners, clearance).
- Clearance semantics: `gap >= max(clearanceA, clearanceB)` — the larger of the two required clearances, not the
  sum (the automatic "add as station" placement spaces stations more generously, which always satisfies the rule).
- Footprint geometry ignores `transform.scale` (sim parity); `scale` only contributes to the placeholder 3D
  visualisation (`PlantSceneBuilder`).

### Document wiring (`.vpproj`)

- `MainViewModel.Plant` holds the `PlantEditorViewModel`. `LoadProjectAsync` reads the optional plant section with
  `ProjectService.LoadPlantLayout(path)` and calls `Plant.LoadPlant(...)` (no undo entry, root selected, scenario
  template cleared). Projects without a `PlantLayout` section load with **no plant** and otherwise behave exactly
  as before.
- `SaveProjectToAsync` and auto-save pass `Plant.Plant` to `ProjectService.Save(..., plantLayout: ...)`; **New
  Project** clears the plant. Any plant change sets `IsModified` unless it happens while a project is loading.
- Undo / redo of plant edits shares the existing **Edit → Undo / Redo** commands (Ctrl+Z / Ctrl+Y) and toolbar
  buttons. Scene undo snapshots that contain a cloned plant placeholder root still resolve to a single fresh
  visualisation after undo/redo.

### Placeholder 3D visualisation

- `PlantSceneBuilder` converts every station into pure specs (millimetres → scene metres): a **station body** box
  sized from the station footprint (`width × depth`) and the equipment model's height (fallback 1800 mm) at the
  station position, plus a **clearance pad** (20 mm thick, footprint + `2 × clearance`) when clearance `> 0`.
  Colours: amber = placeholder model (`builtin:placeholder/...`), steel blue = resolved builtin part / scene
  stand-in, red = model id not present in the library; clearance pads are dark teal. `Transform.Scale` scales sizes
  and clearance.
- `PlantSceneBuilder.BuildSceneObject` wraps the specs in an assembly root named `<plant> · Layout` (parametric
  boxes, so dimensions stay editable and inspectable in the object inspector) tagged with the `PlantVisual` custom
  property. The object inspector shows these boxes like any other scene object; plant edits rebuild the root.
- `MainViewModel.RefreshPlantVisualization` runs after every plant change, project load, scenario import and scene
  replacement: it removes every tagged root (including clones restored by scene undo) and rebuilds the placeholder
  assembly, so the layout is never duplicated. Tagged roots are filtered out of `.vpproj` saves and auto-save
  (`SceneRootsForSave`), so reopening a project rebuilds them from the saved `PlantLayout`.

## Limitations and next steps

- **Placeholder rendering only**: station bodies are generic boxes sized from footprint / height (with clearance
  pads). The converted CAD `model.glb` is not loaded into the viewport, real procedural / glTF equipment meshes,
  child equipment boxes, instancing, LOD and the spatial index are still open; `builtin:` sources resolve to registry
  metadata and colours only. Single-equipment procedural models (CNC machines, delta sorter, stretch wrapper, washer,
  laser marker, case packer) remain documented placeholders until dedicated generators or glTF assets land.
- **CAD import / alignment limits**: the wizard records the conversion (zone, line, `CadSource`) and alignment adds
  stations, but the GLB mesh and CAD layers are not shown in 3D; DWG must be exported as DXF first; alignment lists
  only DXF block INSERTs and IFC / STEP leaf components (not assemblies or spatial containers), positions / rotations
  are read-only in the dialog, DXF insert scale is ignored, and the matcher is token + alias based (no fuzzy edit
  distance, so a bare `CNC` stays ambiguous). See `docs/cad-import.md`.
- **Geometry checks**: pairwise footprint overlap / clearance and aisle width only (Scenario v1 aisles carry width /
  minWidth, no geometry); no height / vertical clearance or reach checks, and the geometry JSON is an editor-side
  report, not a Scenario v1 document. The authoritative validation remains `virtual-path-sim`'s `ScenarioValidator`
  on the exported Scenario JSON.
- **Editing scope**: the desktop UI covers add / rename / delete / select, the station fields above, library
  search / placement, CAD import + alignment and Scenario v1 import / export. Not yet exposed: drag-and-drop reorder
  or reparent between lines / zones (`MoveStation` / `MoveLine` / `MoveZone` / `MoveEquipment` exist in the model),
  2D footprint / clearance overlays, placement snapping, process / buffer editing, library add / remove / version
  rollback and custom manifest loading.
- **Scenario template stays verbatim**: after an import, adding / deleting / reordering stations does not rewrite
  the template's `products[].route` or `connections[]`, so they can reference station ids that no longer exist
  (`virtual-path-sim` reports `route_unknown_station` / `connection_unknown_station` on validation). Without a
  template, export synthesises a minimal scenario routing one product through all current stations.
- **Undo history**: plant edits share the single `UndoRedoManager` stack with scene edits; generating an industrial
  scene or loading a project clears that stack (existing behaviour), which also clears plant undo history.
- **No embedded JSON-Schema validator**: validation is hand-written to the Scenario v1 rules used by the
  plant/equipment layer; contract tests in `virtual-path-sim` remain the source of truth for the schema.
