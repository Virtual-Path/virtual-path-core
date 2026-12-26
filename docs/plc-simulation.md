# PLC Closed-Loop 3D Simulation

Milestone follow-up to M3 playback: **Tools → PLC Scenario Simulation** opens `PlcSimulationWindow`, which pulls a
closed-loop PLC scenario from `virtual-path-sim`, runs it, builds a parametric 3D cell from the scenario's `plant`
devices and animates it along the run trace. All parsing, timeline math, scene construction and playback state are
plain .NET services with no UI dependency and covered by xUnit tests; the Avalonia layer only hosts the OpenGL
renderer, binds controls and draws the HUD.

| Area | Code |
| --- | --- |
| Models | `VirtualPathCore/Models/Plc/PlcModels.cs` (`PlcScenarioDocument`, `PlcProgramDocument`, `PlcDeviceDocument`, `PlcEventDocument`, `PlcRunResult`, `PlcPlantStat`, `PlcKpis`, `PlcOutputStats`, `PlcTimerState`, `PlcCounterState`, `PlcTraceEvent`, `PlcExampleSummary`, `PlcExampleRun`) |
| JSON parsers | `Services/PlcScenarioJson.cs` (`ParseDocument`, `ParseExamples`, `ParseRunResult`) |
| SIM HTTP client | `Services/PlcScenarioClient.cs` (`IPlcScenarioClient`, `PlcScenarioClient`, `PlcScenarioClientException`) |
| Playback timeline | `Services/PlcPlaybackEngine.cs` (`PlcPlaybackEngine`, `PlcPlaybackFrame`, `PlcDeviceFrame`) |
| 3D scene presenter | `Services/PlcSimulationScene.cs` (`PlcSimulationScene`, `PlcCameraPose`) |
| Playback view model | `ViewModels/PlcSimulationViewModel.cs` (play / pause / speed / seek / step scan / restart, `IPlaybackClock`) |
| Window | `Views/PlcSimulationWindow.axaml(.cs)`; opened from **Tools → PLC Scenario Simulation** (`AppMenu`, `MainWindow.axaml.cs`) |
| Tests | `PlcScenarioJsonTests`, `PlcScenarioClientTests`, `PlcPlaybackEngineTests`, `PlcSimulationViewModelTests`, `PlcSimulationSceneTests`, `PlcSimulationWiringTests`, fixture `PlcTestData` |

## 1. Data flow

```
PlcSimulationWindow ──GET  /api/v1/plc/examples ─────────────▶ sim (example list)
                    ──GET  /api/v1/plc/examples/{id} ────────▶ scenario document (program + plant + events)
                    ──POST /api/v1/plc/scenarios/run ────────▶ run result (outputs, inputs, memoryBits,
                                                               plantStats, kpis, counters, trace)
```

- The server URL defaults to `http://localhost:8090` (editable in the window; `/api/v1` suffix is normalised away).
  Example names are listed from the server; `closed-loop-cylinder-sort` is preselected and run automatically when the
  window opens.
- `400 INVALID_PLC_SCENARIO` responses surface the server `message` plus the `details[]` list in the status line.
  Transport failures show a "cannot reach the PLC simulation server" message with the base URL.
- A newer **Refresh** / **Run** request supersedes an in-flight one (load version counter); results arriving after the
  window closes or after a newer request are dropped. All async UI work runs through `SafeUiAction` (no `async void`).

## 2. 3D scene (`PlcSimulationScene`)

The window owns its own `SceneService` + `SimpleDrawingService` + `opengl:Renderer` (same rendering stack as the main
viewport: MSAA 4×, PBR + shadows + bloom, camera orbit / pan / zoom via left-drag, right-drag, wheel). Geometry is
built with `MeshBuilder` — chamfered beveled boxes, lathe-turned cylinders, tori and tube paths for hoses / cables —
and merged per material into a handful of draw calls per device; materials use procedural surface detail
(`BrushedMetal`, `PaintedMetal`, `Rubber`, `Cardboard`, `EpoxyFloor`). The cell sits on a framed workbench on an epoxy
factory floor with a studio light rig (warm shadow-casting key + cool / warm fills). Moving parts carry the
`DynamicTransform` custom property so the renderer never bakes them into static batches; device objects are tagged
with `PlcRole` and `PlcDeviceId` custom properties for tests and lookup.

| Device kind | Objects | Animation source |
| --- | --- | --- |
| `CYLINDER` | painted mounting plate with corner bolts and saddles, rear clevis bracket + pin, brushed anodized barrel + chamfered end caps + cushioning rings, four tie rods with hex nuts, brass push-in fittings with two blue PU hoses, reed-switch sensor bodies + cables + bezel LEDs, sliding chrome rod (fixed length, rear end always inside the barrel) + amber ribbed pusher (`DynamicTransform`) | Rod + pusher travel exactly `CylinderTravel` from the interpolated cylinder position; sensor LEDs glow green from `retractedInput` / `extendedInput` bits |
| `VISION_STATION` | base + flange, brushed T-slot post and arm with clamp knob, camera housing with bezel plate and connector, lathe-turned lens barrel + glossy glass element, always-on LED ring light, light cone (hidden while idle), beacon dome on a pole, machined part (chamfered block + boss) on a fixture plate, routed camera cable | State from `PLANT` trace: `BUSY` = blue beacon + cyan cone + amber part; `PASS` = green beacon + green part; `NG` = red beacon + red part; `IDLE` = dim grey |
| `CONVEYOR` | aluminium extrusion side beams, cross members, rollers + shafts, guide rails, legs + foot flanges, painted end caps, gearbox + fluted motor, photo-eye and reflector posts, motor / sensor cables, rubber belt, two cardboard cartons with tape strips (`DynamicTransform`, hidden while stopped), running LED | `RUNNING` shows the running lamp and moves the two cartons along the belt (phases derived from `SpacingMs` and the running elapsed time); `STOPPED` hides them |
| — | light-grey PLC control cabinet with door, hinges, latch, ventilation louvres, feet, yellow warning label, chrome lamp bezels and up to 8 LED lamps (`Q…` sorted) | Lamp i mirrors the i-th output bit (green emissive when on, dark when off) |
| — | steel workbench top with lower shelf, brushed aluminium extrusion legs / braces, rubber levelling feet, epoxy factory floor | Static base under all devices; studio lighting rig and camera pose fitted to the total width |

Devices are laid out left-to-right in scenario order with a 0.35 m gap (cylinder slot 2.1 m, vision slot 1.15 m, conveyor
slot 3.25 m). Typical closed-loop cell (one cylinder + one vision station): camera target around the bench centre,
distance `≈ 6.5 m`, pitch `-20°`, yaw `-145°` (front-right three-quarter view).

## 3. Playback timeline (`PlcPlaybackEngine`)

`FrameAt(timeMs)` is a pure function of the scenario + run result:

- **Bits** — every `INPUT` / `MEMORY` / `OUTPUT` trace entry with a boolean value becomes a per-address change list;
  `frame.Bit(address)` is the last value at or before `t` (false before the first change). Addresses covered are the
  union of result `outputs` / `inputs` / `memoryBits`, all trace bit addresses and every device address.
- **Device state** — the last `PLANT` trace entry for the device at or before `t`; before the first entry the device
  uses its initial state (`RETRACTED` / `EXTENDED` for cylinders from `initialPosition`, `IDLE`, `STOPPED`). If a
  device has no trace entries at all it stays in its initial state.
- **Cylinder position** — 0 = retracted, 1 = extended. Linear interpolation between trace transitions:
  `EXTENDING → EXTENDED` ramps 0 → 1, `RETRACTING → RETRACTED` ramps 1 → 0. A `STALLED` transition estimates the
  held position from the previous motion using the document's nominal `strokeMs` / `retractMs` (the plant trace does
  not carry the jittered stroke duration) and holds it until motion resumes; resuming ramps linearly to the next end.
- **Conveyor run elapsed** — 0 while stopped; `t − start of the current RUNNING state` while running (resets on every
  `STOPPED` transition, matching the sim's phase reset).
- **Scan index** — `floor(t / scanCycleMs)` clamped to `0 .. scanCount − 1`.
- `t` is clamped to `[0, durationMs]`.

## 4. Window controls & HUD

- **Source card**: server URL, example combo, **Refresh**, **Run & Replay**, status line (loading / loaded summary /
  error).
- **Live state**: per-device rows (`id  STATE  pos % | run ms | state ms`) and PLC output bits (`Q0.0 ON/OFF …`).
- **Scenario & KPI**: scan count × scan cycle, duration, rung / event count, per-device final stats (`extendCount`,
  `retractCount`, `movingMs`, `stalledMs`; `inspections`, `passCount`, `ngCount`, `yieldRate`, `busyMs`;
  `partsDetected`, `runningMs`), aggregate `kpis`, and counter states.
- **Viewport overlay**: current time and scan (`t = 510 ms · scan 52/101`), empty-state hint before the first run.
- **Playback bar**: Restart, Play / Pause (icon swaps between `IconPlay` / `IconPause`), timeline slider (scrub
  pauses nothing — dragging seeks while keeping play state), time read-out, **Step scan** (pauses, jumps one scan
  cycle), speed combo `0.25× / 0.5× / 1× / 2× / 4×`. Playback auto-pauses at the end; pressing Play again restarts
  from 0.
- All labels are localized in English and Simplified Chinese (`Plc*` keys, 31 keys in both dictionaries, parity
  checked by `UiWiringTests` and `PlcSimulationWiringTests`).

## 5. Limitations

- Requires `virtual-path-sim` with the PLC scenario endpoints (`/api/v1/plc/*`); there is no offline fallback yet.
- Device geometry is a parametric illustration rather than the equipment library meshes; only the three plant kinds
  (`CYLINDER`, `VISION_STATION`, `CONVEYOR`) and PLC output bits are drawn. Timed stimulus events, rungs and DB
  blocks are visible only through their effects on bits / device states in the trace.
- At most 8 output lamps are drawn (the side panel lists all outputs).
- The window cannot be exercised by headless unit tests beyond the plain services (`PlcPlaybackEngine`,
  `PlcSimulationScene`, `PlcSimulationViewModel`, `PlcScenarioClient`, JSON parsers and wiring checks); the OpenGL
  viewport itself is verified only by the shared renderer tests and manual use.
