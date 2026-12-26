# Plant Hierarchy, Equipment Library & Scenario v1 Interop

Milestone **M1a** foundation and **M8** geometry/alignment slice: whole-plant hierarchy, equipment model library,
read/write interop with the `virtual-path-sim` **Scenario v1** contract, the editor panels that make the plant
hierarchy and equipment library usable in the app (plant explorer, library browser, station inspector, Scenario
import/export and a 3D equipment-mesh visualisation), the **CAD import wizard + placeholder alignment** UI (M1b / M8)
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
| 3D visualisation (equipment meshes) | `VirtualPathCore/Services/PlantSceneBuilder.cs` |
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
    "source": "builtin:equip/cnc-vmc850",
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
| `description` | Optional notes (describe the procedural model or legacy placeholder mapping) |

### Sources and starter manifest mapping

`builtin:` references must exist in `BuiltinEquipmentSources.All`, which is derived from real code so a
manifest cannot point at an invented id:

- `builtin:part/<id>` — an entry of `PartsLibrary.All` (`roller`, `carton`, `pallet`, `bolt`, `flange`, `bracket`, `sensor-post`, `gear`).
- `builtin:scene/<kebab-scene-id>` — an `IndustrialSceneType` of `IndustrialSceneGenerator` (`inspection-line`, `bin-picking`, `palletizing`, `assembly`, `measurement`, `surface-defect`).
- `builtin:equip/<kind>` — a dedicated single-equipment procedural mesh built by `EquipmentMeshFactory` from `MeshBuilder` primitives: `sorter-delta`, `packer-carton`, `wrapper-stretch`, `cnc-lathe`, `cnc-vmc850`, `washer-ultrasonic`, `marker-laser` (`BuiltinEquipmentSources.EquipPrefix`; resolved like the other real builtins, `IsPlaceholder` is false).
- `builtin:placeholder/<name>` — the **explicit legacy fallback** kept for older manifests and custom placeholder sources (`BuiltinEquipmentSources.IsPlaceholder(source)` is true); the viewport draws an improved placeholder shell around the envelope (see below).

Starter entries for every model id used by the Scenario v1 examples (all 11 resolve to real geometry; none uses a placeholder source):

| Model id | Source | Kind |
| --- | --- | --- |
| `eq.conveyor.belt@1.0.0` | `builtin:scene/inspection-line` | real procedural stand-in (belt conveyor parts) |
| `eq.conveyor.roller@1.0.0` | `builtin:part/roller` | real parts-library model |
| `eq.vision.station@1.0.0` | `builtin:scene/inspection-line` | real procedural stand-in (gantry + inspection camera) |
| `eq.robot.palletizer@1.2.0` | `builtin:scene/palletizing` | real procedural stand-in (robot + pallet + infeed conveyor) |
| `eq.sorter.delta@1.0.0` | `builtin:equip/sorter-delta` | dedicated procedural mesh (base, cabinet, chutes, bins, indicator post) |
| `eq.packer.carton@1.0.0` | `builtin:equip/packer-carton` | dedicated procedural mesh (conveyor bed, gantry + sealing head, carton magazine, control box) |
| `eq.wrapper.stretch@1.0.0` | `builtin:equip/wrapper-stretch` | dedicated procedural mesh (turntable + base, film mast/carriage/roll, wrapped load, safety ring/posts) |
| `eq.cnc.lathe@2.1.0` | `builtin:equip/cnc-lathe` | dedicated procedural mesh (enclosure + sliding-door window, spindle/chuck, control panel on arm, chip tray) |
| `eq.cnc.vmc850@1.2.0` | `builtin:equip/cnc-vmc850` | dedicated procedural mesh (enclosure + door/window, spindle head column, worktable, control panel + screen, coolant tank) |
| `eq.washer.ultrasonic@1.0.0` | `builtin:equip/washer-ultrasonic` | dedicated procedural mesh (tank + liquid, hinged lid, control box, basket handle) |
| `eq.marker.laser@1.0.0` | `builtin:equip/marker-laser` | dedicated procedural mesh (cabinet base, column, laser head + lens/beam, work table, safety window, control panel) |

### Equipment mesh resolution (`builtin:` sources)

`PlantModelMeshResolver` / `EquipmentMeshFactory` (`Services/PlantModelMeshResolver.cs`, `Services/EquipmentMeshFactory.cs`)
turn a model definition into an immutable, cached `EquipmentMeshDescriptor` (cache key = model id + version + source +
category + detail level; repeated lookups return the same instance and never rebuild):

| Source | Resolved geometry (`EquipmentDetailLevel.Detailed`) |
| --- | --- |
| `builtin:scene/inspection-line` + `conveyor` | `Conveyor_Frame`, `Conveyor_Skirt`, `Conveyor_Belt`, `Conveyor_Rollers`, `Conveyor_Drive`, `Conveyor_Guides` extracted from the generated scene |
| `builtin:scene/inspection-line` + `inspection` | `Gantry_Frame`, `Inspection_Camera`, `Inspection_RingLight`, `Inspection_RingLight_LED`, `Inspection_LensGlass` |
| `builtin:scene/palletizing` (`conveyor` → infeed conveyor; otherwise robotics) | `Robot_Base`, `Robot_Arm`, `Robot_Joints`, `Robot_Tool`, `Robot_Cable`, `Pallet_Base` |
| other `builtin:scene/<scene-id>` | up to 8 generated equipment parts (floor / walls / workpieces excluded), deterministic order |
| `builtin:part/roller` + `conveyor` | multi-roller conveyor bed: real `PartsLibrary` roller sleeves + shafts repeated along the width plus frame rails, legs and feet (merged into 2 parts: `Rollers`, `RollerShafts`) |
| other `builtin:part/<id>` | the `PartsLibrary` assembly fitted to the envelope, merged per material |
| `builtin:equip/<kind>` | dedicated single-equipment mesh built from `MeshBuilder` primitives (boxes, bars, cylinders/tubes, torus arc), grouped into material parts with `PlantMachine*` materials (category-coloured body, steel, chrome, glass, emissive screen/signal, rubber, cardboard, film, liquid, safety): `sorter-delta` (7 parts: `Base`, `Cabinet`, `Chutes`, `Bins`, `BinLiners`, `IndicatorPost`, `IndicatorLight`), `packer-carton` (9 parts: `Frame`, `Belt`, `Cartons`, `Feet`, `Gantry`, `SealingHead`, `ControlBox`, `Screen`, `Beacon`), `wrapper-stretch` (9 parts: `Base`, `Turntable`, `Pallet`, `Load`, `FilmWrap`, `Mast`, `FilmArm`, `FilmRoll`, `SafetyRing`), `cnc-lathe` (11 parts: `Base`, `Enclosure`, `DoorFrame`, `Window`, `Spindle`, `ChuckJaws`, `ChipTray`, `ControlArm`, `ControlPanel`, `Screen`, `PanelButtons`), `cnc-vmc850` (13 parts: `Base`, `Enclosure`, `DoorFrame`, `Window`, `Worktable`, `ToolHolder`, `SpindleNose`, `Hardware`, `ControlScreen`, `PanelButtons`, `EStop`, `Beacon`, `CoolantTank`), `washer-ultrasonic` (9 parts: `Base`, `Cabinet`, `TankRim`, `Liquid`, `Lid`, `Basket`, `ControlBox`, `Screen`, `Buttons`), `marker-laser` (15 parts: `Base`, `Cabinet`, `Table`, `Workpiece`, `Column`, `Frame`, `Window`, `LaserHead`, `Lens`, `LensGlass`, `LaserBeam`, `ControlPanel`, `Screen`, `Buttons`, `StatusLight`) |
| `builtin:placeholder/<name>` | legacy fallback for old manifests: placeholder shell with bevelled amber cabinet + dark plinth / cap + category-coloured band (`SurfaceDetail.PaintedMetal`) |
| unknown builtin id (incl. unknown `builtin:equip/<kind>`) / external `.glb` path | falls back to the placeholder shell |
| unknown model id (not in the library) | plain envelope box in the unknown colour (no nested parts) |

- **Shared geometry**: descriptors are built once (scenes generated headlessly with `IndustrialSceneGenerator`, parts
  from `PartsLibrary`), fitted into the model envelope (`width × height × depth`, bottom at `Y = 0`, X/Z centred),
  merged per material and cached. Every station references the same `MeshData` instances — no per-station vertex
  duplication; only `SceneObject` nodes, transforms and `Material` copies are per station.
- **Materials**: resolved meshes keep the generator palette (brushed aluminium, painted machine blue, rubber belt,
  emissive lamps, …); dedicated `builtin:equip/<kind>` meshes use `PlantMachineBody` in
  `EquipmentPalette.CategoryColor(category)` (conveyor steel blue, inspection teal, robotics warm brown-orange, machining
  slate, packaging kraft, sorting violet-slate, cleaning cyan-slate, marking warm grey) plus shared `PlantMachineSteel` /
  `Base` / `Chrome` / `Rubber` / `Glass` / `Screen` / `Signal` / `Cardboard` / `Wood` / `Film` / `Safety` / `Liquid` /
  `Coolant` / `Laser` / `Stop` materials. Simplified silhouettes use the same category colours; legacy placeholder
  accents blend the category colour with the amber placeholder tone.
- **Simplified LOD** (`EquipmentDetailLevel.Simplified`) returns one category-coloured silhouette part per model.
- **Robustness**: unknown ids, unknown builtin targets, external paths and generators that throw never crash scene
  generation — the resolver catches build failures and falls back to the placeholder shell (or the unknown box).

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
  the list; the clear button resets all filters. Each row shows the model name, a **Placeholder** badge only for legacy
  `builtin:placeholder/...` sources (none of the 11 starter models), the category and the footprint / clearance in millimetres; the tooltip shows
  the model id and description.
- **Add as station** appends the selected model to the selected line: `ModelId` is the library id, footprint
  `width` / `depth` and `clearance` are copied from the model (1 m × 1 m / 0 mm fallback when the model is unknown),
  the name is the model name made unique within the line, and the station is placed directly beside the previous
  station along +X (`prevX + prevExtentX / 2 + prevClearance + clearance + width / 2`, same Z, `Y = 0`; the previous
  extent accounts for its `rotY`). An empty line starts at the origin. The selected model can also be added as child
  equipment with **+ Equipment**.

### Station inspector

Fields commit on Enter or focus loss; each field is validated, merged into one undo step (per station and field)
and mirrored in the plant tree. Process / buffer fields share the same error card: invalid input reverts to the stored
value. Optional process / buffer values are text fields — leave them empty to omit the value from JSON.

| Field | Property | Rules |
| --- | --- | --- |
| Name | `PlantStation.Name` | trimmed, not empty; tree row name updates immediately |
| Equipment model | `PlantStation.ModelId` | combo of library ids plus the current id when it is unknown; must match `eq.<name>[@<version>]` |
| Position X / Y / Z | `Transform.Pos` (mm) | finite numbers |
| Rotation Y | `Transform.RotY` (deg) | finite number |
| Footprint width / depth | `Footprint.Size` (mm) | finite and `> 0` |
| Clearance | `Footprint.Clearance` (mm) | finite and `>= 0` |
| Cycle time distribution + parameters | `Process.CycleTime` | type selector `constant`, `uniform`, `triangular`, `normal`, `lognormal`, `exponential`, `empirical`; only the parameters of the active type are shown and stored: `constant` → value; `uniform` → min, max (`min <= max`); `triangular` → min, mode, max (`min <= mode <= max`); `normal` → mean, stdDev (`stdDev > 0`, existing optional `min`/`max` clamp bounds are kept); `lognormal` → mu (any finite), sigma (`sigma > 0`); `exponential` → mean (`mean > 0`); `empirical` → comma/semicolon/whitespace separated samples (`>= 0`, at least one; optional `[...]` brackets are stripped). All parameters are finite and `>= 0` except mu. Switching the type carries overlapping values over and drops the rest (defaults: constant `0`; uniform `[0, 1]` / `[0, value]`; triangular `0 / 1 / 2`; normal `0 / 1`; lognormal `0 / 1`; exponential `1`; empirical one sample). |
| Setup | `Process.Setup` (s) | optional; empty clears (`null`, omitted from JSON); finite `>= 0` |
| MTBF | `Process.Mtbf` (s) | optional; empty clears; finite `> 0` |
| MTTR | `Process.Mttr` (s) | optional; empty clears; finite `>= 0` |
| Scrap rate | `Process.ScrapRate` | finite in `[0, 1]` |
| Buffer in / out capacity | `Buffer.In.Capacity` / `Buffer.Out.Capacity` | optional whole slot counts `>= 0`; empty clears that side (and `Buffer` itself when both sides are empty) |

`PlantStation.Process` and `PlantStation.Buffer` stay `null` until the first edit of a related field (committing the
untouched `0` scrap-rate default on a station without a process is a no-op). Editing setup / MTBF / MTTR / scrap on a
station without a process creates one with `cycleTime = constant(0)` so the process block is valid for Scenario export.
Each field has its own merge key (`station:<id>:process.cycle.<field>`, `process.setup|mtbf|mttr|scraprate`,
`buffer.in|out`), so repeated edits of one field merge into one undo entry while different fields stay separate steps;
the whole station is refreshed from the live model after every commit or validation failure, and edits from a stale
inspector after the selection changed are ignored.

### Scenario v1 import / export

- **File → Import Scenario JSON...** loads a Scenario v1 JSON (`ScenarioV1Json.Load`), maps it with
  `ScenarioV1Mapper.ToPlantLayout(scenario, Library)` and replaces the current plant as one undoable step; the
  imported document is kept as the export template. Semantic issues (`unknown_model`, `route_unknown_station`, ...)
  are listed in a warning dialog while the plant is still built; parse errors are shown as an error dialog and
  leave the current plant untouched.
- **File → Export → Export Scenario JSON...** builds `ScenarioV1Mapper.ToScenario(plant, template)` and writes it with
  `ScenarioV1Json.Save` (file picker, `*.json`). Zones / lines / stations always come from the current plant;
  products, orders, shifts, aisles, connections, simulation and metadata are preserved from the imported template.
  Each station's `transform`, `footprint` and `process` / `buffer` blocks are exported from the live plant:
  `Process.CycleTime` (active distribution only — unused fields stay `null` and are omitted), optional `setup` /
  `mtbf` / `mttr` / `scrapRate` when set, and `buffer.in` / `buffer.out` capacities when set; a station without a
  process exports `cycleTime = constant(0)`. Importing the exported JSON back restores the same process / buffer
  values (verified by `StationInspectorProcessBufferTests`).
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

### 3D visualisation: equipment meshes, instancing, LOD, spatial index & CAD reference

- `PlantSceneBuilder` still converts every station into pure specs (`PlantSceneObjectSpec`, millimetres → scene
  metres): a **station body** sized from footprint (`width × depth`) and model height (fallback 1800 mm) at the
  station position, plus a **clearance pad** (20 mm thick, footprint + `2 × clearance`) when clearance `> 0`.
  Semantic colours are unchanged (amber = placeholder model, steel blue = resolved builtin, red = unknown model,
  dark teal = clearance pad) and `Transform.Scale` scales sizes and clearance. The same specs feed `PlaybackLayout`,
  the spatial index and the scene builders.
- `PlantSceneBuilder.BuildSceneObject` wraps the specs in the `<plant> · Layout` root tagged `PlantVisual`;
  `ScenarioSceneGenerator.Sync` / `SyncFromPlant` create / update one generated root per station (exactly one
  clearance-pad child and one station-body child per root, ids / markers / in-place update semantics unchanged).
- **Nested equipment models** (`PlantEquipmentVisuals`): every station-body child gets an `EquipmentModel` container
  (`PlantEquipmentModel` marker, local origin at the footprint base centre, scale = station size ÷ model envelope,
  model / cache-key / detail properties) with one child per descriptor part (`PlantEquipmentPart`, shared
  `MeshBlueprint`, cloned `Material`). When parts replace the envelope box (resolved models and placeholder shells)
  the legacy parametric box is deactivated (`Active = false`) but stays as the logical station node with its
  `Parametric` property, spec name and legacy material values — so `FindStationBody`, `GetStationId`, the inspector
  and playback snapshots keep working. Nested parts / containers are tagged generated with the station id (no
  `SpecKind` marker) in per-station scenes, so saves filter them and picking resolves them to the station:
  `ScenarioSceneGenerator.FindStationBodyFor`, `PlantEquipmentVisuals.FindOwningBody` and
  `MainViewModel.MapHitToSelectionTarget` (used by viewport hover / click) return the station body. Unknown models
  keep the plain red box without a container.
- **Instancing / static batching**: identical `ModelId`s share one descriptor and every station references the same
  `MeshData` objects (asserted by reference equality in `PlantScenePerformanceTests`). Hidden legacy boxes are
  skipped by `MeshBatcher`; active parts are merged into one world-space batch per material across stations
  (verified with 10 identical conveyors → 7 batches of 10 objects each, and 300 simplified stations → 5 batches).
  Playback recolouring still works on nested parts: `PlaybackScenePresenter` binds the body and every descendant
  material, sets Albedo / Emissive / Metallic / Roughness / Name (`Playback_<State>`) plus in-batch-friendly flat
  material values, invalidates the batch cache when a state changes and restores every original on exit.
- **LOD** (`PlantLodPolicy`, pure and deterministic):
  - *station count*: `DecideDetailLevel(stationCount)` selects simplified silhouettes above
    `PlantLodSettings.DetailedStationLimit` (default 80) for the whole generated plant;
    `PlantVisualOptions.DetailOverride` forces either level;
  - *camera distance*: `Decide` / `DecideAll` classify a station as `Detailed` (within `NearDistance` = 18 m),
    `Simplified` (within `FarDistance` = 45 m) or `Culled` (beyond) using the distance to its bounding sphere; the
    selected / focused station always stays detailed; labels (`ShowLabel`) are only shown for detailed stations
    within `LabelDistance` (30 m);
  - `MainViewModel` uses the station-count rule through both builders and `FitPlant`; the camera-distance policy is
    ready for renderer integration and covered by tests, but the renderer does not swap LOD per frame yet.
- **Spatial index** (`PlantSpatialIndex`): uniform grid over station footprints on the X/Z plane (default 4 m cells,
  clearance-expanded footprint bounds). Queries: `QueryRadius` (distance to the oriented footprint; sorted by
  distance then id), `QueryBox` (exact 2D SAT against oriented footprints), `PointInStation` (footprint hit, nearest
  centre wins, ties by id), `RaycastNearest` / `TryRaycastNearest` (grid traversal + exact oriented-footprint slab
  test, optional clearance pads) and `Bounds` (footprint + clearance + height). `FromPlant(plant, library)` /
  `FromSpecs(specs)` reuse the scene specs. `MainViewModel.GetPlantSpatialIndex()` caches an index per plant
  revision; **View → Fit Plant in View** (`FitPlantCommand`, `CameraPoseRequested`) frames the layout from `Bounds`.
  The viewport still picks triangles and maps hits to the station body; the index provides the fast station lookup
  (`PointInStation` / `QueryRadius` / `RaycastNearest`) for hover / picking callers and is tested against a
  brute-force reference for radius, box and ray queries.
- **CAD reference model** (`CadGlbSceneLoader`, `MainViewModel.RefreshCadReference`): after a CAD import — and when
  a project with a persisted `PlantLayout.CadSource` is loaded — the converted `model.glb` is imported through
  `ModelImporterService` and added as a scene root `CAD Reference · <file>` tagged `CadReference` with a wrapper
  scale of 0.001 (sidecar millimetres → scene metres). It is excluded from `.vpproj` saves
  (`SceneRootsForSave` / `IsGeneratedSceneRoot`), replaced on the next import, never touched by playback station
  recolouring, and can be shown / hidden with **File → Show / Hide CAD Reference Model**
  (`ToggleCadReferenceCommand` — flips `Active` across the subtree; the loaded geometry is kept for instant
  toggling). Missing or malformed GLBs never throw: `HasCadReference` stays false and `CadReferenceStatus` reports
  the reason.
- **Verification**: `EquipmentMeshResolverTests` (every `builtin:` prefix, the seven dedicated `builtin:equip/<kind>`
  meshes vs. the legacy placeholder shell, legacy placeholders, unknown ids / kinds, cache keys, bounds inside envelopes,
  category materials), `PlantLodPolicyTests`, `PlantSpatialIndexTests` (300 stations, brute-force equivalence, latency),
  `PlantScenePerformanceTests` (300-station generation time, geometry sharing, batching, spatial sweep),
  `PlantEquipmentVisualTests` (nested visuals, shared geometry, playback recolouring, view-model wiring, localization
  keys), `StationInspectorProcessBufferTests` (all seven cycle-time distributions, process / buffer validation, undo
  merging, Scenario v1 round-trip, localized keys) and `CadGlbSceneLoaderTests` (tiny GLB, missing / malformed files,
  import / reload / replace / toggle, save filtering, real sidecar integration).

## Limitations and next steps

- **Equipment visuals / LOD limits**: all 11 starter models resolve to procedural geometry (4 scene / parts-library
  stand-ins + 7 dedicated `builtin:equip/<kind>` meshes); `builtin:placeholder/...` remains an explicit fallback for
  older manifests and unknown builtin sources, and renders the improved placeholder shell (bevelled cabinet, plinth,
  cap, category band) instead of a dedicated machine mesh; external `.glb` / `.gltf` equipment sources referenced by a
  manifest still fall back to the placeholder shell in the viewport (only the CAD reference pipeline loads GLB today).
  Dedicated meshes are built from boxes / bars / cylinders / tubes / torus arcs and grouped by material (7–15 parts per
  model, ~950–2 500 triangles); they are recognisable silhouettes, not CAD-accurate replicas (no interior mechanism, no
  moving parts, opaque windows). Parts share CPU geometry and are statically batched per material, but the renderer
  still creates a per-object GPU `Mesh` on upload (shared GPU buffers / hardware instancing are not implemented) and the
  inactive legacy body box stays in the scene graph as a tiny CPU mesh per station. Camera-distance LOD
  (`PlantLodPolicy.Decide*`) is pure and tested but not applied per frame; once a plant exceeds 80 stations generation
  switches to simplified silhouettes, so individual stations are not promoted back to full detail there.
- **CAD import / alignment limits**: the converted GLB is rendered as a static reference model (indexed primitives,
  node translation / rotation / scale, PBR factors and texture paths as supported by `ModelImporterService`; node
  `matrix` rotation / scale, skins, morph targets and animations are ignored; no layer tree / per-layer visibility,
  no drawing-to-plant alignment offset beyond the shared origin, and the reference is rebuilt from the cache path —
  a missing GLB only disables the reference). DWG must be exported as DXF first; alignment lists only DXF block
  INSERTs and IFC / STEP leaf components (not assemblies or spatial containers), positions / rotations are read-only
  in the dialog, DXF insert scale is ignored, and the matcher is token + alias based (no fuzzy edit distance, so a
  bare `CNC` stays ambiguous). See `docs/cad-import.md`.
- **Geometry checks**: pairwise footprint overlap / clearance and aisle width only (Scenario v1 aisles carry width /
  minWidth, no geometry); no height / vertical clearance or reach checks, and the geometry JSON is an editor-side
  report, not a Scenario v1 document. The authoritative validation remains `virtual-path-sim`'s `ScenarioValidator`
  on the exported Scenario JSON.
- **Editing scope**: the desktop UI covers add / rename / delete / select, the station fields above (transform,
  footprint / clearance, process cycle time / setup / MTBF / MTTR / scrap rate and buffer capacities), library
  search / placement, CAD import + alignment and Scenario v1 import / export. Not yet exposed: drag-and-drop reorder
  or reparent between lines / zones (`MoveStation` / `MoveLine` / `MoveZone` / `MoveEquipment` exist in the model),
  2D footprint / clearance overlays, placement snapping, editing `normal` clamp bounds (`min` / `max` are preserved
  on normal edits but only editable in JSON), library add / remove / version rollback and custom manifest loading.
- **Scenario template stays verbatim**: after an import, adding / deleting / reordering stations does not rewrite
  the template's `products[].route` or `connections[]`, so they can reference station ids that no longer exist
  (`virtual-path-sim` reports `route_unknown_station` / `connection_unknown_station` on validation). Without a
  template, export synthesises a minimal scenario routing one product through all current stations.
- **Undo history**: plant edits share the single `UndoRedoManager` stack with scene edits; generating an industrial
  scene or loading a project clears that stack (existing behaviour), which also clears plant undo history.
- **No embedded JSON-Schema validator**: validation is hand-written to the Scenario v1 rules used by the
  plant/equipment layer; contract tests in `virtual-path-sim` remain the source of truth for the schema.
