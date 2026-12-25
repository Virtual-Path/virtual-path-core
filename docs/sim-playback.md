# Scenario Scene Generation & Simulation Playback

Milestone **M3**: turn a `virtual-path-sim` Scenario v1 document into generated per-station 3D scene objects and
replay a simulation run's NDJSON event log in the editor — machine states on the station boxes, job markers moving
between stations, buffer / completed counters, bottleneck highlight and a per-station KPI panel. The heavy logic
(event parsing, indexing, playback, scene sync, HTTP access, playback view model) is plain .NET with no UI
dependency and covered by xUnit tests; the Avalonia layer only binds and draws.

| Area | Code |
| --- | --- |
| Playback models | `VirtualPathCore/Models/Playback/SimEvent.cs` (`SimEvent`, `SimEventData`, `PlaybackMachineState`, `SimEventTypes`), `Models/Playback/SimRunRecord.cs` (`SimRunRecord`, `SimKpi`, `StationKpi`, `KpiAggregate`, `StationAggregate`, `BottleneckRank`, `EventLogRef`) |
| Event log reader | `VirtualPathCore/Services/PlaybackEventLog.cs` (`SimEventReader`, `PlaybackEventLog`, `SimEventFormatException`) |
| Run record JSON | `VirtualPathCore/Services/SimRunRecordJson.cs` |
| Sim HTTP client | `VirtualPathCore/Services/SimRunClient.cs` (`ISimRunClient`, `SimRunClient`, `SimRunClientException`) |
| Playback engine | `VirtualPathCore/Services/PlaybackEngine.cs` (`PlaybackEngine`, `PlaybackFrame`, `PlaybackLayout`, `PlaybackStation`, `StationPlaybackStatus`, `ActiveJobFrame`, `PlaybackTime`) |
| Scene presenter | `VirtualPathCore/Services/PlaybackScenePresenter.cs` (state colours, bottleneck glow, pooled job markers) |
| Scenario → scene | `VirtualPathCore/Services/ScenarioSceneGenerator.cs` (`ScenarioSceneGenerator`, `ScenarioSceneSyncResult`) |
| Playback view model | `VirtualPathCore/ViewModels/PlaybackViewModel.cs` (+ `IPlaybackClock` / `AvaloniaPlaybackClock` in `Services/PlaybackClock.cs`) |
| Editor wiring | `VirtualPathCore/ViewModels/MainViewModel.Playback.cs`, `MainViewModel.Plant.cs`, `MainViewModel.cs`, `Views/MainWindow.axaml(.cs)`, `Views/Components/MainView.axaml.cs`, `Views/Components/AppMenu.axaml` |
| Tests | `VirtualPathCore.Tests/PlaybackEventLogTests.cs`, `SimRunRecordJsonTests.cs`, `PlaybackEngineTests.cs`, `ScenarioSceneGeneratorTests.cs`, `PlaybackScenePresenterTests.cs`, `PlaybackViewModelTests.cs`, `SimRunClientTests.cs`, `MainViewModelPlaybackTests.cs`; fixtures `contracts/sim-events.ndjson`, `contracts/sim-run-machining.json` |

## 1. Scenario → scene generation / sync

`ScenarioSceneGenerator.Sync(scene, scenario, library)` maps the Scenario v1 document with
`ScenarioV1Mapper.ToPlantLayout(scenario, library)` and syncs generated scene objects with the resulting
`PlantLayout`. `SyncFromPlant(scene, plant, library)` does the same for an existing plant (pass `null` to remove
every generated object).

- **Objects**: one generated assembly root per station, tagged with the custom properties `ScenarioGenerated`
  (all generated objects), `ScenarioStationId` (station id, inherited by children) and `ScenarioSpecKind`
  (`StationBody` / `ClearancePad`). Each root's children are the same specs `PlantSceneBuilder.BuildSpecs` produces:
  a parametric station box sized from the station footprint × equipment-model height (fallback 1800 mm) and an
  optional 20 mm clearance pad. Positions are converted from plant millimetres to scene metres exactly like
  `PlantSceneBuilder` (body lifted by half its height, pad by half its thickness), rotation is `rotY` about +Y.
  Colours and material names mirror the placeholder convention: amber `PlantPlaceholder` (placeholder model),
  steel blue `PlantEquipment` (resolved builtin stand-in), red (unknown model id), dark teal clearance pad.
  The station body child also hosts a nested `EquipmentModel` container (`PlantEquipmentModel` / `PlantEquipmentPart`
  markers, resolved by `PlantModelMeshResolver`) whose parts share geometry across stations and replace the legacy
  box (which stays as an inactive logical node); nested objects are tagged generated with the station id but carry
  no `ScenarioSpecKind`, so the root still has exactly one pad child and one body child. Plants above 80 stations
  are generated with single-part simplified silhouettes — see `docs/plant-and-equipment.md`.
- **Sync semantics**: idempotent. Existing station roots are matched by `ScenarioStationId` and updated **in
  place** (root name, child boxes, parametric size, transform, material, markers) — object identities are kept.
  New stations are added, stations missing from the new plant lose their generated roots (counted in `Removed`),
  and user-created scene objects are never touched. `ScenarioSceneSyncResult` reports `StationIds`, `Added`,
  `Updated`, `Unchanged`, `Removed`, the mapped `Plant` and the scenario `Import` issues.
- **Plant explorer sync**: `MainViewModel.GenerateScenarioScene(scenario)` (entry: **File → Generate Scene from
  Scenario JSON...**, or programmatically) generates / syncs the objects and logs the mapped plant into the plant
  workspace through `PlantEditorViewModel.ImportScenario` (one undo step, keeps the scenario as export template).
- **No duplicate visuals**: while generated station roots exist, `MainViewModel.RefreshPlantVisualization` keeps
  them in sync with plant-explorer edits instead of adding the single `PlantVisual` placeholder root. Entering
  playback mode converts an existing `PlantVisual` root into per-station generated objects once.
- **Save filter**: generated roots (scenario stations and playback job markers) are excluded from `.vpproj` saves
  and auto-save (`MainViewModel.SceneRootsForSave`), just like `PlantVisual` roots; the plant layout itself is
  saved in the `PlantLayout` section and rebuilt on load.

## 2. Event log model and parser

`SimEvent` mirrors `sim-event.v1.schema.json`: `T` (`t`), `Type`, `EntityId`, `EntityType`, optional `State`,
`OrderId`, `ProductId`, `StationId` and `Data` (`SimEventData` with typed `JobId`, `Occupancy`, `Capacity`, `Unit`,
`Visit`, `Scrapped`, `CycleTime`, `Produced`, `Scrap`, `DueAt`, `OnTime`, `Reason`, `State` plus stringified
`Extra` entries for unknown `data` keys).

`PlaybackEventLog.Load(Stream | TextReader)` / `LoadText(string)` / `LoadAsync(Stream, horizon?, progress?, ct)`
stream one line at a time (memory lean; repeated low-cardinality strings are interned by `SimEventReader`).

- Blank lines are ignored; unknown top-level fields and unknown `data` keys are tolerated.
- Structurally invalid lines (bad JSON, non-object, missing / wrong-typed / empty `t`, `type`, `entityId`,
  `entityType`, negative or non-finite `t`) throw `SimEventFormatException` with the 1-based physical line number.
- **Ordering policy**: SimEvent v1 requires non-decreasing `t`. Out-of-order logs are tolerated: the events are
  stably sorted by `t` (equal timestamps keep file order) and `OutOfOrderCount` / `WasSorted` report it. Events
  with equal `t` always apply in file order (the last `machine.state` at a timestamp wins; buffer push/pop at the
  same timestamp accumulate).
- `Duration` is the larger of the last event timestamp and the optional explicit `horizon` (for a run record, the
  first per-seed KPI `horizonSec`; for events-only logs the last event timestamp).

## 3. Run record

`SimRunRecordJson.Parse / Load / Serialize / Save` reads the JSON written by `virtual-path-sim` (`run.json`,
`GET /api/v1/sim-runs/{runId}`) with the Java record field names: `runId`, `scenarioId`, `status`, `createdAt`,
`detail`, `seeds`, `kpis` (per-seed `SimKpi` with `horizonSec`, `warmupSec`, `throughputUnits`, lead times,
`onTimeRate`, `ordersCompleted`, `scrapUnits`, utilization, `stations` with all `StationKpi` fields,
`bottlenecks`, `warnings`, `eventCount`), `aggregate` (`KpiAggregate` arithmetic means with `StationAggregate`
rows) and `eventLogRefs` (`seed`, `events`, `file`, `href`). camelCase, case-insensitive, unknown properties are
ignored, comments and trailing commas are allowed.

`SimRunRecord.GetBottlenecks(seed)` returns the per-seed ranking (`BottleneckRank` list) when present, otherwise
derives the same ranking from the aggregate stations (utilization descending, station id ascending — the sim
kernel's criterion). The playback bottleneck highlight uses rank 1 of that list.

## 4. Playback engine

`new PlaybackEngine(PlaybackEventLog log, PlaybackLayout layout)` indexes the log once:

- per-station machine-state timelines (`machine.state` events; default `idle`),
- per-buffer occupancy timelines (`buffer.push` / `buffer.pop`; uses `data.occupancy` when present, otherwise a
  ±1 running count; station resolved from `stationId` or the `entityId` prefix; suffix `.in` / `.out` → input /
  output buffer, anything else → "other"),
- job timelines (`job.arrive`, `job.start`, `job.finish`; a missing `stationId` is inferred from the product route
  and `data.visit` / the running visit count),
- completion times (unscrapped terminal finish at the last route station, or any unscrapped terminal finish when
  no route is known; logs without job events fall back to cumulative `order.done` `data.produced`),
- `order.done` timestamps (completed orders),
- a centered interval tree over job active intervals `[first event, terminal finish)` for O(log n + k) stabbing.

`PlaybackLayout` supplies station anchors (top-centre of each station body, computed by
`PlaybackLayout.FromPlant` through `PlantSceneBuilder.BuildSpecs`; `FromScenario` adds Scenario v1 product routes)
and stations discovered only in events are appended without a position (state and buffers still reported, job
markers at such stations are skipped).

**Frame evaluation** (`Seek(time)` is O(log n + active jobs), updates `CurrentFrame` in place):

- station state = last `machine.state` with `t ≤ time`; order / product carried from that event;
- buffer in/out/other counts = occupancy of the last buffer event with `t ≤ time`, summed per station;
- active jobs = jobs with `start ≤ time < end` in first-appearance order. A job sits at the station of its latest
  `job.arrive` (queued) or `job.start` (processing). Between `job.finish` at station A and the next `job.start`
  at station B the position is linearly interpolated between the station anchors by time (`progress = (t − tFinish)
  / (tStart − tFinish)`). Without finish events the marker snaps to the latest arrive / start station;
- completed units / orders as above (`t ≤ time` inclusive).

**Transport**: `Play()`, `Pause()`, `TogglePlayPause()`, `Reset()`, `Seek(time)` (clamped to `[0, Duration]`),
`Step(deltaSeconds, speed?)` — advances only while playing by `deltaSeconds × speed`, speed clamped to 1–60×
(`Speed` property, default 1), clamps at `Duration`, pauses and raises `PlaybackEnded`. `Play()` at the end
restarts from 0. `FrameChanged` is raised after every evaluation that moved the playhead.

## 5. HTTP data source

`SimRunClient` (`ISimRunClient`) calls the `virtual-path-sim` `/api/v1` API with an injectable `HttpClient`:

| Method | Endpoint |
| --- | --- |
| `GetRunAsync(baseUrl, runId)` | `GET {base}/api/v1/sim-runs/{runId}` |
| `GetEventsAsync(baseUrl, runId, seed, horizon, progress)` | `GET {base}/api/v1/sim-runs/{runId}/events?seed=N` (`seed` omitted when null; stream-parsed with progress every 5000 events) |
| `GetScenarioAsync(baseUrl, scenarioId)` | `GET {base}/api/v1/scenarios/{scenarioId}` |

`baseUrl` may be the service root (`http://localhost:8090`) or already end in `/api/v1`
(`SimRunClient.BuildEndpoint` normalises it). Non-success statuses are mapped to `SimRunClientException` with the
HTTP status, the sim `error` code and `message` when the body is an `ApiError`; transport errors, timeouts and
invalid payloads are wrapped the same way.

## 6. Desktop UI — Simulation Playback mode

| Entry point | Where |
| --- | --- |
| **Playback** toggle | Toolbar (next to Timeline) — toggles playback mode and opens the bottom dock |
| Dock tabs | Bottom dock header: **Keyframe Timeline** / **Simulation Playback**; **Window → Simulation Playback** also toggles it |
| Generate scene from Scenario | **File → Generate Scene from Scenario JSON...** |
| Sync stations from plant | **Sync stations** button in the playback data-source card |

While playback mode is active the keyframe timeline is hidden, keyframe animation is paused, the edit toolbar
groups, sidebar content, inspector and menus for adding / deleting / duplicating are disabled, and the viewport
does not start gizmo drags or measurements. `MainViewModel.IsPlaybackMode`, `IsEditingEnabled`,
`IsEditingPaused` and `IsKeyframeDockMode` expose the state. Exiting playback mode restores editing and the
original station colours, and removes the job markers (the generated station objects stay in the scene and remain
excluded from saves).

**Data source card** (left):
- Server URL (default `http://localhost:8090`), Run id, optional Seed (empty = first seed of the run) and
  **Load run** → fetches the run record, then the event log for the chosen seed with the KPI horizon as playback
  duration. Status text shows progress (`Loading run record...`, `Loading events... N events`, `Loaded N events · …`);
  errors are shown in red below the controls.
- Local files: **Run record JSON** (`run.json`, optional) + **Events NDJSON** (required) with **Browse** buttons and
  **Load files**. With only the events file the log plays events-only (no KPI panel, no bottleneck highlight).
- **Sync stations** creates / updates the generated station objects from the current plant layout.

**Transport row** (middle): **Play / Pause** (Space), speed selector `1× 2× 5× 10× 30× 60×`, timeline scrubber
slider (0 … duration; dragging seeks), time label `mm:ss / mm:ss`, **Highlight bottleneck** checkbox, live counters
(completed units, completed orders, active jobs) and the run summary (`runId · scenarioId · seeds · throughput ·
average utilization`). Below it the state legend and a short usage hint.

**Legend / station colours** (also used by the 3D viewport):

| State | Token | Albedo (`PlaybackScenePresenter`) |
| --- | --- | --- |
| Idle | `idle` | `#8A8F99` `IdleColor` |
| Setup | `setup` | `#E6C229` `SetupColor` |
| Processing | `processing` | `#2ECC70` `ProcessingColor` |
| Blocked | `blocked` | `#F28C29` `BlockedColor` |
| Starved | `starved` | `#3B82F5` `StarvedColor` |
| Down | `down` | `#E6474D` `DownColor` |

State-coloured bodies also emit a faint glow of the same colour (`EmissiveIntensity = 0.12`). With **Highlight
bottleneck** on, the rank-1 bottleneck station gets the golden emissive glow (`BottleneckEmissive` at intensity
1.6). Job markers are small emissive spheres (pooled, at most 60 drawn; more active jobs are not shown) moving
between station anchors along the interpolated job position; they are hidden from the scene tree and rendered
unbatched via the `DynamicTransform` marker.

**Selected-station KPI panel** (right): click a generated station (body / clearance pad) or a job marker in the
viewport during playback — or select a station in the plant explorer — to show its aggregate KPIs: utilization,
OEE, blocked %, starved %, completed units and the **Bottleneck #1** badge. Clicking empty space or another
non-station object (Esc) clears the selection. Events-only loads show the panel with “no KPI data”.

**Keyboard during playback**: `Space` play/pause, `Esc` clear station selection, `F` frame selected, `W/A/S/D/Q/E`,
`+`/`-` camera keys, `Ctrl+S` save. Editing shortcuts (Delete, 1/2/3, X, M, Ctrl+Z/Y) are ignored.

## 7. Tests

- `PlaybackEventLogTests` — contract example `sim-events.ndjson`, 12 000-line synthetic log with unknown fields and
  blank lines, out-of-order stable sorting, malformed lines (line numbers), async progress.
- `SimRunRecordJsonTests` — realistic `run.json` fixture matching the Java records, bottleneck ranking fallback,
  unknown-field tolerance, round-trip, invalid input.
- `PlaybackEngineTests` — state lookup before / between / after events, clamping, play / step / speed / end-of-timeline,
  linear job interpolation, snap fallback, terminal-finish / scrap / route rules, inferred stations from routes,
  buffer occupancy, completed order / unit fallbacks, empty log, 500-job interval-tree stabbing.
- `ScenarioSceneGeneratorTests` — all three contract examples, mm → m positions, rotation, colours, idempotent
  in-place updates, station removal / addition, unknown models, markers and clone survival, `.vpproj` save filtering,
  plant-explorer sync.
- `PlaybackScenePresenterTests` — state colours, bottleneck glow, restoration, marker pool cap 60 and reuse, click helpers.
- `PlaybackViewModelTests` — load from fake server / local files / events-only, validation and error states, play /
  pause / tick / speed / seek with a manual clock, KPI panel formatting, bottleneck toggle, reset, layout refresh.
- `SimRunClientTests` — URL normalisation, run / events / scenario requests with a stub `HttpMessageHandler`, error
  mapping, invalid payloads.
- `MainViewModelPlaybackTests` — end-to-end wiring of playback mode (conversion, recolouring, markers, paused editing,
  restore, undo), scenario generation and EN / zh-CN dictionary parity for all playback keys.

## 8. Limitations and next steps

- **Station visuals follow the plant visualisation**: resolved equipment meshes / placeholder shells / simplified
  silhouettes from `PlantModelMeshResolver` (the legacy body box stays as an inactive logical node); plants above
  80 stations use single-part silhouettes, camera-distance LOD is advisory, and job markers are still pooled spheres.
  Editing a generated station object directly in the viewport is overwritten by the next plant sync.
- **Job motion is simplified**: linear interpolation between station anchors during the finish → next start gap;
  jobs waiting in an input / output buffer are drawn as moving markers, not placed at a buffer slot. At most 60 job
  markers are rendered.
- **One seed at a time**: the event log of a single seed is played. The KPI panel shows the run's aggregate means
  (per-seed values when no aggregate exists); the bottleneck highlight uses the loaded / first seed's ranking when
  present, otherwise the aggregate ranking, and highlights rank 1 only.
- **Only `/scenarios/{id}`, `/sim-runs/{id}` and `/sim-runs/{id}/events`** are used; creating runs
  (`POST /sim-runs`), comparison and snapshots are not wired into the UI yet.
- **Playback state is not persisted** in `.vpproj` (no run / event data is stored in the project); generated
  station objects and playback markers are filtered from saves and rebuilt from the plant layout.
- **Not visually inspected**: the playback dock XAML compiles and its view-model logic is unit tested, but the UI
  was not exercised in a running desktop window in this change; verify spacing/contrast in both themes when
  reviewing.
