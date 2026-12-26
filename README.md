<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/brand/logo-dark.png"/>
    <img src="docs/brand/logo.png" alt="Virtual Path Core" width="340"/>
  </picture>
</p>

<h1 align="center">Virtual Path Core</h1>

<p align="center">
  <b>A 3D industrial scene studio with a built-in virtual camera: generate detailed factory scenes, inspect and edit them in real time, and export depth, RGB, camera intrinsics and labelled vision datasets.</b>
</p>

<p align="center">
  <a href="https://github.com/Virtual-Path/virtual-path-core/releases/latest"><img src="https://img.shields.io/badge/Download-Windows_·_Linux_·_macOS-0A84FF?style=for-the-badge&logo=github&logoColor=white" alt="Download latest release for Windows, Linux and macOS"/></a>
  <a href="https://github.com/Virtual-Path/virtual-path-core/releases/latest"><img src="https://img.shields.io/badge/Release-v0.5.1-30D158?style=for-the-badge" alt="Latest release v0.5.1"/></a>
  <a href="README.zh-CN.md"><img src="https://img.shields.io/badge/语言-简体中文-5E5CE6?style=for-the-badge" alt="简体中文"/></a>
</p>

<p align="center">
  <a href="README.md"><b>English</b></a> · <a href="README.zh-CN.md">简体中文</a> ·
  <a href="#screenshots">Screenshots</a> ·
  <a href="#core-features">Features</a> ·
  <a href="#download">Download</a> ·
  <a href="#virtual-camera--camerabridge">Virtual Camera</a> ·
  <a href="#getting-started">Quick Start</a> ·
  <a href="#roadmap">Roadmap</a>
</p>

---

## Live Demo

<p align="center">
  <img src="docs/demo/demo.gif" alt="Virtual Path Core live demo: generate a procedural industrial scene, select an object with the transform gizmo and plane handles, toggle World/Local and Snap, then add keyframes on the per-property timeline" width="860"/>
</p>

<p align="center">
  <sub>Generate a procedural industrial scene → pick an object → plane handles, snapping and World/Local gizmo → keyframes on per-property timeline tracks</sub>
</p>

<p align="center">
  <img src="https://img.shields.io/badge/.NET-8.0-512BD4?style=for-the-badge&logo=dotnet&logoColor=white" alt=".NET 8"/>
  <img src="https://img.shields.io/badge/Avalonia-12.2-8B5CF6?style=for-the-badge&logo=avalonia&logoColor=white" alt="Avalonia 12.2"/>
  <img src="https://img.shields.io/badge/OpenGL_ES-3.00-5586A4?style=for-the-badge&logo=opengl&logoColor=white" alt="OpenGL ES 3.0"/>
  <img src="https://img.shields.io/badge/Platform-Windows_·_Linux_·_macOS-0A84FF?style=for-the-badge" alt="Cross-platform"/>
  <img src="https://img.shields.io/badge/License-MIT-green?style=for-the-badge" alt="MIT License"/>
</p>

---
## Overview

**Virtual Path Core** is a desktop 3D workbench for industrial machine-vision workflows. It combines a real-time PBR viewport, a procedural industrial scene generator and a built-in virtual camera — so a vision application can treat a 3D factory scene exactly like a physical camera: **MJPEG RGB stream + 16-bit depth map + camera intrinsics + labelled ground-truth dataset**.

The editor is designed with an Apple-inspired neutral graphite interface, supporting **Dark, Light and Follow System** appearance, **English (default) and 简体中文** runtime language switching, a vector icon set and app-drawn dialogs.

| 40 | 6 | 3 | 2 | 26k+ | 0.5.1 |
| --- | --- | --- | --- | --- | --- |
| scene objects in the Inspection Line | procedural industrial scene types | live camera outputs (RGB · depth · intrinsics) | interface languages (English · 简体中文) | triangles in the default industrial line (procedural meshes) | current release |

---

## Screenshots

**3D Editor — Dark · realistic PBR rendering of the Inspection Line with soft shadows, reflections, selection bounds and inspector**

[![Virtual Path Core editor — dark](docs/screenshots/editor-dark.jpg)](docs/screenshots/editor-dark.jpg)

**3D Editor — Light · the same scene in the light theme with selected conveyor frame, size read-out and inspector**

[![Virtual Path Core editor — light](docs/screenshots/editor-light.jpg)](docs/screenshots/editor-light.jpg)

**Settings · Appearance, Graphics & Performance presets, render scale, shadows, post-processing and workspace options**

[![Settings](docs/screenshots/settings.jpg)](docs/screenshots/settings.jpg)

| Industrial Scene Generator | Virtual Camera |
| :---: | :---: |
| [![Industrial Scene Generator](docs/screenshots/industrial-generator.jpg)](docs/screenshots/industrial-generator.jpg) | [![Virtual Camera](docs/screenshots/virtual-camera.jpg)](docs/screenshots/virtual-camera.jpg) |

**App-drawn modal sheet** — errors and unsaved-change confirmations match the editor theme

[![Unsaved changes dialog](docs/screenshots/dialog-unsaved.jpg)](docs/screenshots/dialog-unsaved.jpg)

---

## Core Features

| Area | Highlights |
| --- | --- |
| **PBR 3D Viewport** | **Realistic linear PBR pipeline** — Cook-Torrance GGX / Smith / Schlick shading, sRGB → linear lighting with **ACES filmic tone mapping**, **directional PCF shadow mapping** fitted to the scene bounds (512 / 1024 / 2048 px quality, 3×3 PCF, normal + slope bias), analytic factory environment (hemisphere diffuse + softbox / window reflections with roughness-aware Fresnel), **emissive materials**, **procedural world-space surface detail** (brushed metal, painted metal, concrete, cardboard, wood, rubber, screen scanlines, epoxy floor with mottling, scuffs and expansion joints, window glass) with normal perturbation, and desktop presentation **bloom + vignette** post-processing (depth / colour exports stay clean); real-time depth-buffer capture, MSAA 1×–16×, multi-viewport (Perspective + Top / Front / Right), grid and axis indicator, toggleable render stats overlay (FPS / frame time, draw calls, visible objects, triangles, vertices), **static mesh batching** keyed by the full material (albedo, metallic, roughness, emissive, detail) |
| **Graphics & Performance** | Settings → **Graphics & Performance**: quality presets **Performance / Balanced / High / Ultra / Custom**, **render scale** 50–150%, MSAA 1×–16×, **shadow quality** Off / Low (512 px) / Medium (1024 px) / High (2048 px), **post-processing (bloom + vignette)** toggle, **procedural surface detail** toggle and render-stats overlay; changes apply live and persist in `settings.json` |
| **Workspace & UI** | Collapsible single-row toolbar with icon-only history / gizmo controls, grouped **Add** and **Tools** flyouts and a collapse chevron; **collapsible sidebar** (chevron in the sidebar tab strip, slim expand rail at the viewport edge while hidden) with collapsible **Scene** tree / **Quick Tools** and **Plant** hierarchy / **Equipment Library** sections; **collapsible top menu bar** — collapses into a hamburger button whose flyout is cloned from the same menu definition (all submenus, commands, enabled states, separators and `InputGesture` shortcuts stay identical), with **View / Window → Collapse / Expand Menu Bar**; consolidated menus (**File → Export**, **Scene → Add / Inspect**, **View**, **Tools**, **Window**); title-bar pane toggles and Settings; pane, toolbar, section, active sidebar tab and menu-bar state persist across restarts and survive resizing across the compact threshold. **Drag-resizable sidebar & inspector** (thin gutter grips with accent hover, double-click / `Home` reset, arrow-key resizing; 200–440 px and 240–520 px, default 264 / 328 px; persisted); **three responsive width tiers** (compact / regular / wide): title-bar tagline and app title hide before they can collide, pane widths scale in compact mode, the timeline dock and viewport gutter follow the tier, and the simulation playback cards scroll horizontally on narrow windows |
| **Viewport Interaction** | CPU ray-triangle picking, hover outline, blue selection bounding box, double-click to frame, interactive Move / Rotate / Scale gizmo drag (`1` `2` `3`) with plane handles (XY / XZ / YZ), snapping (0.25 units · 15° · 0.1, toggle or hold `Ctrl`), World / Local orientation (`X`) and always-on-top gizmo rendering, single-step undo per drag |
| **CAD Toolkit** | Millimetre (default) / metre display units switchable in Settings (position inputs, bounds, measurements, array spacing); bounding-box **Size** read-out with one-click **Drop to Floor** and **Center XZ**; **Measure** tool (`M`) with vertex / edge-midpoint / face-centre / ground snapping, live preview line + distance label and saved measurement list; **parametric primitives** (box, cylinder, tube, prism) whose dimensions and bevel regenerate the mesh instead of scaling the transform; **align** (min / centre / max on X/Y/Z), **distribute** and **linear / circular arrays** with multi-selection; **STL / OBJ / glTF** import and STL (binary) / OBJ + MTL / glTF export using millimetres for STL/OBJ. **CAD inspection & assembly**: live **section plane** (X / Y / Z axis, offset, flip, shader clipping with an in-scene plane grid), **dimension overlay** (W / H / D lines and labels around the selected object), **interference check** (bounding-box overlap depth and near-gap clearance list, threshold in the active unit), **parts library** (pallet, carton, bolt, flange, bracket, sensor post, gear, roller — floor-resting assemblies inserted as undoable steps), **BOM export** to UTF-8 CSV with world millimetre dimensions, material properties, parametric parameters and hierarchical names |
| **Node Graph & Visual Scripting** | **Scene Graph** builds objects procedurally with 19 node types (parametric primitives, Transform, Linear / Circular / **Path Array** (line or helix), Align, Drop to Floor, seeded Scatter, **Mirror**, **Instance**, **Surface Scatter**, Material, Group → Scene Output) plus **5 built-in industrial presets** (Inspection Line, Pallet Stack, Flange Bolt Circle, Surface Scatter Plate, Helical Steps) and **auto-bake** / undoable **Bake to Scene**; **Logic Graph** drives objects while playing with 13 node types (**On Start / On Tick / On Time** events → **Move / Rotate / Scale Tween / Set Visible / Set Color** actions, **If / Sequence** flow, **Number / Compare / Random** data), deterministic runtime, tween easing, pause and reset-on-stop; custom-drawn canvas with pan / zoom, multi-select (Ctrl+click / marquee), copy / paste / duplicate, right-click context menu, **group frames**, node dragging, port-to-port wires with cycle checks, searchable palette and a schema-driven node inspector |
| **Procedural Industrial Scenes** | 6 detailed scene types built from chamfered meshes, lathes, tubes and extrusions — conveyor line with vision gantry, robot arm, safety fences, control cabinet, stack lights, ribbed steel bins, slatted pallets with taped cartons, machined parts, granite surface plate, V-block, dial indicator, inspection light bar. Every generated scene ships with a stage-fitted lighting rig (warm shadow-casting key light, cool + warm fill lights, ambient), a metallic-roughness material palette, procedural surface detail and emissive lamps, beacons, HMI screens and window glass; the rig persists in `.vpproj` and across undo / redo. Every generated scene also ships with a **looping preset animation** — workpieces riding the conveyor with a sweeping robot arm, a bin part lift-and-spin, infeed cartons with robot sweep, an assembly plate lift with toggle clamps, a dial-indicator needle and gauge-part sweep, and a scanning inspection light bar — previewable on the timeline or streamed live through CameraBridge for `virtual-path-vision` |
| **Virtual Camera** | Desktop window + headless `VirtualPathCore.CameraBridge`: `/cam1` MJPEG stream, `/cam1/depth` (16-bit PNG, millimetres), `/cam1/rgb` (JPEG), `/cam1/intrinsics` (JSON); **lens & sensor parametrisation** in the desktop window — focal length (mm) and 1/2.8″, 1/1.8″, 2/3″ or 1″ sensor presets with live HFOV / VFOV / DFOV read-out, **Apply to viewport** updates the camera FOV and exported intrinsics, persisted to settings |
| **Vision Dataset Export** | `depth.png`, `rgb.png`, `intrinsics.json`, `instances.json`, `manifest.json`, `pointcloud.ply` ready for `virtual-path-vision`; CameraBridge supports `--scene`, `--seed`, `--workpieces`, `--no-defects` and batch `--export-vision --variants N`; `--serve --scene <name>` plays the scene's looping preset animation live |
| **Inspector** | Tabbed layout (**Object** transform / size / parameters, **Look** material / albedo / light, **Arrange** section plane / dimensions / interference check / measurements / align / arrays), reusable `SliderField` rows with editable numeric fields, per-section reset, RGB colour swatch + hex readout, material presets (steel, aluminium, brass, rubber, plastic, wood), texture pickers and clear buttons |
| **Scene Tree** | Multi-select (Ctrl+click), right-click context menu (rename, focus, duplicate, show/hide, move to root, delete), drag-and-drop reparenting, search with clear / no-results state, eye visibility toggles |
| **Timeline & Animation** | Collapsible timeline dock with **per-property tracks** (Position / Rotation / Scale), **draggable keyframes** (0.1 s snapping, merges when dropped onto another key), magnetic **playhead snapping**, per-channel key buttons, keyframe **easing** (Linear, Ease In, Ease Out, Ease In-Out, Step), per-object keyframe list (jump / easing / delete) and live playback sync; channels and easing persist in `.vpproj` |
| **Scenario Scene & Simulation Playback** | **Scenario → scene generation**: every Scenario v1 station becomes a generated station assembly — a clearance pad plus a station body whose nested equipment model is resolved from the library source (`PlantModelMeshResolver`: `builtin:scene/...` extracts conveyor sections, vision gantries, robot cells, …; `builtin:part/roller` becomes a multi-roller conveyor bed with frame and shafts; seven dedicated `builtin:equip/<kind>` procedural machines — delta sorter, carton case packer, stretch wrapper, CNC lathe, VMC850 machining centre, ultrasonic washer and laser marker; legacy `builtin:placeholder/...` sources still get an improved bevelled shell with a category-colour band; unknown ids stay a plain box), mm → scene metres, `rotY`. Identical models share cached `MeshData` across stations, parts batch statically per material, and plants above 80 stations switch to simplified category-coloured silhouettes (`PlantLodPolicy`); a uniform-grid `PlantSpatialIndex` (radius / box / point / ray queries, fit-view bounds) backs station lookup and **View → Fit Plant in View**. Per-station roots sync in place by station id, stay in step with the plant explorer and are filtered from `.vpproj` saves. The **Plant** sidebar tab pairs a plant explorer and equipment library browser with a station inspector that edits name, model, transform, footprint / clearance, process (cycle-time distribution, setup, MTBF, MTTR, scrap rate) and buffer capacities — validated in the error card, merged per field on undo and exported through Scenario v1. **Simulation playback dock** (next to the keyframe timeline): load a run with `GET /api/v1/sim-runs/{runId}` + NDJSON `/events?seed=N` from `virtual-path-sim`, local `run.json` + events files, or events only; play / pause, 1×–60× speed, scrubber, `mm:ss / mm:ss` clock, live completed-unit / order / active-job counters; station bodies and their nested model parts recolour by machine state (idle / setup / processing / blocked / starved / down), rank-1 bottleneck gets a golden glow, pooled job markers move between stations with linear interpolation, and clicking a station shows its KPI panel (utilization, OEE, blocked %, starved %, completed units) — editing and the keyframe timeline pause while playback is active |
| **PLC Closed-Loop 3D Scenario Simulation** | **Tools → PLC Scenario Simulation**: pulls built-in PLC scenarios from `virtual-path-sim` (list / document / run via `/api/v1/plc/*`) and replays them along the trace in a dedicated OpenGL viewport — double-acting cylinders (barrel, rod, pusher, end sensors; rod position linearly interpolated between state transitions with `STALLED` estimation), vision stations (camera, lens, inspection light cone, PASS / NG / IDLE beacon and part colouring), conveyors (running lamp, moving parts), a control cabinet with up to 8 output lamps and a bench slab; the side panel shows live device states, output bits, scenario summary, per-device statistics and KPI / counter text; the bottom bar offers play / pause, 0.25×–4× speed, timeline scrubbing, step one scan and restart; the server URL is editable and errors surface the `INVALID_PLC_SCENARIO` message and details; requires the sim PLC scenario endpoints (see [docs/plc-simulation.md](docs/plc-simulation.md)) |
| **Bilingual & Themes** | Runtime **English / 简体中文** switching (English default) and **Follow System / Dark / Light** appearance; settings persisted to `%APPDATA%\VirtualPathCore\settings.json` |
| **Native-feeling UX** | Custom app-drawn title bars and dialogs, fade-in dialog motion, recent-projects list, drag `.vpproj` / `.gltf` / `.glb` / `.stl` / `.obj` / Scenario `.json` / CAD (`.dxf` `.dwg` `.step` `.stp` `.ifc`) files onto the window (multiple files supported, unsupported types reported, project files take precedence), remembered window & workspace layout, unsaved-changes confirmation when closing the window, `Ctrl+,` settings, About sheet; keyboard shortcuts never hijack typing or text-editing keys (`Ctrl+Z` / `Ctrl+Y` / `Ctrl+N` / `Ctrl+O` inside a text field stay with the field, only `Ctrl+S` / `Ctrl+Shift+S` pass through) |
| **Project Files** | `.vpproj` stores the full scene graph (meshes, transforms, hierarchy, materials, textures, lights, animation keyframes), parametric parameters, measurements and both node graphs; import glTF / GLB / STL / OBJ, export glTF / STL / OBJ; single-step undo for scene generation, clear, align, arrays, parametric edits and node graph edits |

---

## Download

Grab the latest self-contained package from **[GitHub Releases](https://github.com/Virtual-Path/virtual-path-core/releases/latest)** — no .NET installation is required:

| Platform | Package | Notes |
| --- | --- | --- |
| Windows x64 | `VirtualPathCore-<version>-win-x64-setup.exe` | Optional installer with Start-menu shortcut and uninstaller |
| Windows x64 | `VirtualPathCore-<version>-win-x64.zip` | Portable single-file executable |
| Linux x64 | `VirtualPathCore-<version>-linux-x64.AppImage` | Single-file portable AppImage — `chmod +x` and run |
| Linux x64 | `VirtualPathCore-<version>-linux-x64.tar.gz` | Portable folder with `.desktop` launcher |
| macOS Apple Silicon / Intel | `VirtualPathCore-<version>-macos-arm64.zip` · `-macos-x64.zip` | Unzip and drag `Virtual Path Core.app` to Applications (signed/notarized when the optional signing workflow has been run) |
| Checksums | `SHA256SUMS.txt` | SHA-256 of every release asset |

---

## Virtual Camera & CameraBridge

`VirtualPathCore.CameraBridge` renders the scene **without any window** and serves it like a machine-vision camera:

```bash
dotnet run --project VirtualPathCore.CameraBridge -- --serve [--port 8080] [--width 1280] [--height 720] [--fps 30]
```

```text
=== virtual camera server ===
  resolution : 1280x720
  fps        : 30
  stream url : http://127.0.0.1:8080/cam1
  depth url  : http://127.0.0.1:8080/cam1/depth
  rgb url    : http://127.0.0.1:8080/cam1/rgb
  calib url  : http://127.0.0.1:8080/cam1/intrinsics
```

| Endpoint | Output |
| --- | --- |
| `GET /cam1` | MJPEG RGB stream — consume with OpenCV `VideoCapture("http://127.0.0.1:8080/cam1")` |
| `GET /cam1/depth` | One-shot 16-bit greyscale PNG depth, camera Z in millimetres (`0` = background/invalid) |
| `GET /cam1/rgb` | One-shot JPEG colour frame aligned with the depth image |
| `GET /cam1/intrinsics` | JSON intrinsics (`width, height, fx, fy, cx, cy, near, far, depthUnit, depthScale`) + camera pose |

`fx = fy = height / (2 · tan(fov/2))`, `cx = width / 2`, `cy = height / 2`. Add `--scene bin-picking --seed 42 --workpieces 8` to serve any procedural scene with its **looping preset animation** playing automatically; unknown paths return `404` with the endpoint list.

**Batch dataset export**

```bash
dotnet run --project VirtualPathCore.CameraBridge -- --export-vision ./vision-dataset --scene palletizing --variants 5 --seed 100
```

`--scene` accepts `inspection-line`, `bin-picking`, `palletizing`, `assembly`, `measurement`, `surface-defect`; `--no-defects` omits anomalies. Batch packages capture the scene at animation time 0.

Pairing with **virtual-path-vision**: choose source *Network Stream*, host `127.0.0.1`, port `8080`, path `/cam1`; the 3D panel consumes `/cam1/depth`, `/cam1/rgb` and `/cam1/intrinsics` from the same base URL.

**Cross-platform**: CameraBridge runs on Windows, Linux and macOS — JPEG frames are encoded by the managed baseline `JpegEncoder` and PNGs by the managed `Png16Writer` (no `System.Drawing` dependency), and the GLFW native library is resolved per platform. On headless Linux servers run it under a virtual display with Mesa, e.g. `xvfb-run -a dotnet run --project VirtualPathCore.CameraBridge -- --serve --port 8080` (CI runs this smoke test on Ubuntu with Xvfb + Mesa llvmpipe).

### Desktop export commands

In the editor, **File → Export Depth Map...** and **File → Export Camera Intrinsics...** save the current viewport capture directly; **File → Export Vision Package...** writes the full `virtual-path-vision`-ready folder.

---

## Architecture

```mermaid
flowchart TB
    subgraph UI["Avalonia Desktop Editor"]
        MW["MainWindow<br/>Title Bar · Toolbar · Timeline Dock"]
        TREE["Scene Tree<br/>multi-select · drag & drop"]
        INSP["Inspector<br/>numeric sliders · material presets"]
        VP["PBR Viewport<br/>picking · gizmo · selection bounds"]
        DLG["Dialogs<br/>Settings · Industrial Scene · Virtual Camera · Alert Sheets"]
    end

    subgraph CORE["VirtualPathCore"]
        SCENE["SceneService<br/>Scene Graph · Animation · Undo/Redo"]
        GEN["IndustrialSceneGenerator<br/>6 procedural scenes · MeshBuilder"]
        PICK["PickingService<br/>ray-triangle picking · projection"]
        LOC["LocalizationService<br/>Strings.en · Strings.zh-CN"]
        THEME["ThemeService<br/>DarkTheme · LightTheme"]
        SET["SettingsService<br/>%APPDATA%/VirtualPathCore/settings.json"]
        EXP["VisionDatasetExporter<br/>depth · rgb · intrinsics · instances · ply"]
    end

    subgraph GL["OpenGL ES 3.0"]
        RENDER["Renderer<br/>PBR pipeline · FBO · MSAA"]
    end

    subgraph HEADLESS["VirtualPathCore.CameraBridge"]
        CAM["Headless camera server<br/>/cam1 · /cam1/depth · /cam1/rgb · /cam1/intrinsics"]
    end

    VISION["virtual-path-vision<br/>3D panel · OpenCV consumers"]

    UI --> SCENE
    UI --> PICK
    VP --> RENDER
    SCENE --> RENDER
    GEN --> SCENE
    SCENE --> EXP
    SET --> LOC
    SET --> THEME
    LOCALIZATION["Runtime EN / 简体中文 · Dark / Light / System"] --> THEME
    CAM --> RENDER
    CAM --> VISION
    EXP --> VISION

    classDef ui fill:#EAF3FF,stroke:#0A84FF,stroke-width:1.5px,color:#0A0B0D;
    classDef core fill:#F5F5F7,stroke:#8E8E93,stroke-width:1.5px,color:#0A0B0D;
    classDef gl fill:#EEF9F1,stroke:#30D158,stroke-width:1.5px,color:#0A0B0D;
    classDef ext fill:#FFF4E5,stroke:#FF9F0A,stroke-width:1.5px,color:#0A0B0D;
    class MW,TREE,INSP,VP,DLG ui;
    class SCENE,GEN,PICK,EXP,SET,THEME,LOC core;
    class RENDER gl;
    class CAM,VISION ext;
```

### Technology stack

| Layer | Technology |
| --- | --- |
| UI framework | Avalonia UI 12.2 (Fluent theme + custom neutral graphite design system) |
| Language | C# 12 / .NET 8 with nullable reference types (built with the .NET 11 SDK pinned in `global.json`) |
| Graphics | OpenGL ES 3.0 via Silk.NET 2.23, custom PBR / Grid / Gizmo / Shadow / Post shaders |
| MVVM | CommunityToolkit.Mvvm 8.4 source generators |
| Imaging | StbImageSharp, ImageSharp-free PNG16 writer and JPEG encoder |
| Model I/O | glTF 2.0 / GLB, STL (binary + ASCII, mm) and OBJ / MTL (mm) import; glTF, binary STL and OBJ + MTL export; `.vpproj` JSON project format |
| CAD import | Optional Python sidecar (`tools/cad-convert`): DXF, STEP and IFC → GLB (mm, Y-up) + `metadata.json`; Core service with progress, cancellation, timeout and SHA-256 result cache; desktop import wizard, placeholder alignment and geometry export (M1b / M8); **CAD reference rendering**: the converted `model.glb` is loaded through the glTF importer as a non-persisted `CAD Reference` scene root (mm → m), replaced on the next import, toggled from **File → Show / Hide CAD Reference Model**, kept apart from playback recolouring and restored from `CadSource` on project load |
| Node graphs | Built-in scene graph evaluator and visual-script runtime; custom-drawn Avalonia canvas (`NodeGraphControl`) with no external node-editor dependency |
| Tests | xUnit — geometry, project round-trips, picking, animation, scene generator, CAD units / placement / arrays / parametric primitives / STL & OBJ codecs / measurement snapping, section-plane clipping math, interference checker, dimension geometry, lens math, parts library & BOM exporter, node graph evaluation, geometry nodes, presets & visual-script runtime, shadow-map bounds & light fit, material detail / lighting persistence, procedural batching, shader contracts, graphics quality presets / render-scale resolution, plant hierarchy / equipment library / Scenario v1 interop / plant explorer, equipment browser & station inspector UI (process &amp; buffer editing) / plant scene builder with resolved equipment meshes, dedicated `builtin:equip/...` models &amp; legacy placeholders / `.vpproj` document wiring / equipment mesh resolver &amp; palette / LOD policy / plant spatial index (300 stations) / 300-station scene generation &amp; geometry-sharing performance / CAD import pipeline / sidecar runner / metadata validation / cache / CAD import wizard, planner &amp; error cards / placeholder matcher &amp; alignment / plant geometry service &amp; geometry export / CAD GLB reference loader &amp; scene wiring / scenario scene generator / simulation event log parser / run record JSON / playback engine / scene presenter &amp; job markers / sim HTTP client / playback view model &amp; editor wiring / EN–zh-CN localization parity / workspace layout state (compact vs. user preferences), settings persistence &amp; legacy JSON, keyboard shortcut &amp; Delete routing policy, menu-bar flyout cloning, Edit-menu enablement, file drops, thread-state audit (`SafeUiAction`, render-thread GL disposal & capture marshalling, scene-graph / transform snapshots, animation locking, playback load generations, progress marshalling & disposal, CAD wizard stale-progress / cancel races, view-model teardown), resizable-pane width clamping / persistence / reset and compact scaling, width tiers (title bar thresholds, dock height, viewport gutter), static XAML wiring (resource keys, event handlers, x:Name references, no `async void`, resize-grip & responsive-chrome wiring) (874 tests) |

---

## Getting Started

### Prerequisites

- [.NET 11 SDK](https://dotnet.microsoft.com/download/dotnet/11.0) (pinned in `global.json`; Avalonia 12 requires its Roslyn 4.14+ compiler) plus the [.NET 8 runtime](https://dotnet.microsoft.com/download/dotnet/8.0) because the projects target `net8.0`
- A GPU with OpenGL ES 3.0 support (integrated or discrete)

### Build, test and run

```bash
git clone https://github.com/Virtual-Path/virtual-path-core.git
cd virtual-path-core

dotnet build VirtualPathCore.sln
dotnet test  VirtualPathCore.sln

# Run the desktop editor
dotnet run --project VirtualPathCore.Desktop

# Run the headless virtual camera
dotnet run --project VirtualPathCore.CameraBridge -- --serve --port 8080
```

### Publish as standalone

```bash
dotnet publish VirtualPathCore.Desktop -c Release -r win-x64 --self-contained
```

> The desktop project is configured for Windows, Linux and macOS (`win-x64`, `linux-x64`, `osx-x64`, `osx-arm64`) with single-file self-contained publishing support.

---

## Controls

| Input | Action |
| --- | --- |
| **Left-drag** | Orbit camera |
| **Scroll wheel** | Zoom in / out |
| **Right-drag** | Pan camera |
| **Click object** | Select in viewport (hover outline + selection bounds) |
| **`Ctrl`+click object** | Toggle the object in a multi-selection (viewport or scene tree) for align / distribute / arrays |
| **Double-click object** | Frame object |
| **`M`** | Toggle the Measure tool; click two snapped points (vertex / edge midpoint / face centre / ground) to record a distance; `Esc` cancels the pending point |
| **Dimensions** (toolbar) | Toggle width / height / depth dimension lines and labels around the selected object |
| **Arrange tab** | Enable the live **section plane** (axis, offset, flip), run **Check interference** with a clearance threshold, and insert parts from the **Parts** menu |
| **Toolbar chevron / View → Toggle Toolbar** | Collapse or expand the main toolbar; the Scene tab chevrons collapse the **Scene** tree and **Quick Tools** sections, the Plant tab chevrons collapse the **Plant** hierarchy and **Equipment Library** sections |
| **Sidebar collapse button (tab strip) / expand rail** | The chevron-left button in the sidebar tab strip hides the whole sidebar; a slim rail with a chevron-right button appears at the left edge of the viewport (title-bar toggle, **Window → Toggle Scene Panel** and its tooltip/accessible name stay in sync). The active sidebar tab is kept and restored when the sidebar reopens |
| **Resize sidebar / inspector** | Drag the thin grip on the sidebar's right edge (200–440 px) or the inspector's left edge (240–520 px); the bar highlights in the accent colour on hover and while dragging. Double-click the grip (or press `Home` while it is focused) to restore the default width (264 / 328 px); with the grip focused `←` / `→` resize by 16 px (`Shift`: 48 px). Widths are saved with the workspace layout and reset by **Window → Reset Window Layout** |
| **Menu bar chevron / View or Window → Collapse / Expand Menu Bar** | Collapses the text menu bar (File … Help) into a compact hamburger button; pressing it opens a flyout with the same top-level submenus, commands, enabled states and shortcuts. A chevron-down button next to the hamburger (or the menu item) expands the text menu again. Toolbar shortcuts (`Ctrl+S`, `Ctrl+Z`, `Delete`, …) work in both modes |
| **View menu** | Toggle the grid, render stats overlay, toolbar visibility and menu bar collapse |
| **Add / Tools flyouts** | **Add** groups primitives, parametric bodies, lights and the parts library; **Tools** groups Node Graph, Virtual Camera, Measure, Dimensions, section plane, interference check and Export Vision |
| **Node Graph** (sidebar / Tools) | Open the scene / logic node graph editor: drag from an output port to an input port to connect, drag nodes to move (all selected nodes move together), drag empty space to box-select, right-drag to pan, scroll to zoom, `Ctrl+click` toggles selection, `Ctrl+C` / `Ctrl+V` copy / paste, `Ctrl+D` duplicate, `Ctrl+G` / `Ctrl+Shift+G` group / ungroup, `Del` deletes, `Ctrl+Z` / `Ctrl+Y` undo / redo, right-click opens the context menu, **Presets** loads built-in industrial layouts |
| **Drag gizmo handles** | Move / Rotate / Scale selected object; drag the small squares to move in a plane (XY / XZ / YZ) |
| **`1` / `2` / `3`** | Switch gizmo mode: Move / Rotate / Scale |
| **`X`** | Toggle gizmo orientation: World / Local |
| **Hold `Ctrl` while dragging** | Snap to increments: 0.25 units · 15° · 0.1 (or toggle **Snap** in the toolbar) |
| **Drag a timeline keyframe** | Retime the keyframe (snaps to 0.1 s; drops onto another keyframe merge the channels); click a keyframe to jump the playhead to it |
| **`F`** | Frame selected object |
| **`Esc` / click empty space** | Cancel the pending measurement / leave Measure mode, or clear selection; clears the scene-tree search when the search box is focused |
| **`Delete`** | Delete selected object(s); while a plant node is selected on the **Plant** tab (or focus is inside the plant tree) it deletes the plant node instead — the Edit menu's Delete item routes the same way and is disabled when nothing can be deleted or during playback |
| **`Ctrl+Z` / `Ctrl+Y` / `Ctrl+Shift+Z`** | Undo / Redo |
| **`Ctrl+N` / `Ctrl+O` / `Ctrl+S`** | New / Open / Save project |
| **`Ctrl+Shift+S`** | Save project as |
| **`Ctrl+,`** | Open Settings |
| **`W A S D` / `Q E` / `+ -`** | Orbit / pan / zoom with keyboard |
| **Typing in a text field** | Keys and text-editing shortcuts (`Ctrl+Z`, `Ctrl+Y`, `Ctrl+A`, `Ctrl+N`, `Ctrl+O`, `Delete`, `Esc`, `Space`, gizmo keys…) stay with the text field; only `Ctrl+S` / `Ctrl+Shift+S` still save. `Enter` commits inline renames and station fields, `Esc` reverts them |
| **Simulation playback mode** | Editing menus, toolbar editing groups, plant/sidebar controls and inspector fields are disabled; `Space` play/pause, `Esc` clear station selection, `F` frame, camera keys and `Ctrl+S` keep working |

---

## Accessibility

- **Keyboard first** — visible `:focus-visible` focus rings in both themes, full shortcut coverage (see [Controls](#controls)), keyboard-accessible scene tree with `Esc` to clear search, keyboard-resizable sidebar / inspector (`Tab` to the resize grip, `←` / `→`, `Shift` for a coarse step, `Home` or double-click to reset), and default primary actions in custom dialogs.
- **Screen readers** — every icon-only button (title-bar controls, playback, panels, sidebar collapse / rail expand, toolbar / menu-bar collapse, hamburger open menu, sidebar section chevrons, scene-tree visibility toggle, quad-view close buttons, inspector resets, keyframe actions, timeline) declares a localized `AutomationProperties.Name` and a matching tooltip; the sidebar and inspector drag grips announce themselves as **Resize sidebar width** / **Resize inspector width**.
- **WCAG 2.1 AA contrast** — body text ≥ 4.5:1 on every surface, accent text/icons ≥ 4.5:1, white text on filled accent/danger buttons ≥ 4.5:1 (dedicated `AccentButtonBrush` / `DangerButtonBrush` colours) and focus rings ≥ 3:1. The palette is audited automatically by `ThemeContrastTests`, which parses both theme dictionaries.
- Details and current limitations: [`docs/accessibility.md`](docs/accessibility.md).

---

## Settings & storage

All preferences are stored in `%APPDATA%\VirtualPathCore\settings.json`:

| Setting | Options | Notes |
| --- | --- | --- |
| Language | English (default), 简体中文 | Runtime switch, no restart required |
| Appearance | Follow System, Dark, Light | Runtime switch, persisted |
| Graphics preset | Performance, Balanced, High (default), Ultra, Custom | Sets render scale, MSAA, shadow quality, post-processing and procedural detail; individual changes switch to Custom |
| Render scale | 50%, 65%, 75%, 100% (default), 150% | Internal 3D render resolution; presentation always fills the viewport |
| Shadows | Off, Low (512 px), Medium (1024 px, default), High (2048 px) | Directional PCF shadow map resolution; applied live |
| Post-processing | On (default), Off | Bloom + vignette presentation pass; depth / RGB exports stay clean |
| Procedural surface detail | On (default), Off | Brushed metal, epoxy floor joints, cardboard, wood and glass detail |
| Default MSAA | 1×, 2×, 4× (default), 8×, 16× | Applied immediately; preset-controlled, individual change switches preset to Custom |
| Default camera FOV | 20°–90° (default 45°) | Applied immediately and used when the viewport camera is created; scene presets can override it |
| Lens & sensor | focal length 1–500 mm, 1/2.8″ / 1/1.8″ / 2/3″ / 1″ sensor | Set by **Apply to viewport** in Virtual Camera; drives the viewport FOV and intrinsics |
| Show grid on startup | On / Off | Restored on next launch |
| Show render stats overlay | On / Off (default On) | Viewport overlay with FPS, frame time, draw calls, objects, triangles and vertices |
| Auto-save | Off, 30 s, 1 min, 5 min | Writes `%APPDATA%\VirtualPathCore\autosave.vpproj` |
| Window & workspace layout | position, size, maximize, sidebar / inspector panes, sidebar and inspector widths, toolbar visible, Scene tree / Quick Tools / Plant hierarchy / Equipment Library sections, active sidebar tab (Scene / Plant), menu bar collapsed | Restored on launch (older `settings.json` files without the newer fields keep the expanded defaults and default 264 / 328 px widths; out-of-range widths are clamped); compact behaviour follows the window width without overwriting the saved preferences; **Window → Reset Window Layout** resets window bounds, pane widths and expands every surface (toolbar, sections, menu bar, sidebar, inspector, Scene tab) |
| Recent projects | last 10 projects | Opens from the empty inspector |

---

## Project Structure

```text
virtual-path-core/
├── .github/                           # CI, release workflow, issue templates, Dependabot
├── docs/
│   ├── brand/                         # Sigilgen-generated logo, mark, wordmark and brand guide
│   └── screenshots/                   # README screenshots
├── packaging/                         # Windows / Linux / macOS packaging scripts and metadata
├── VirtualPathCore/                   # Engine library (Avalonia + OpenGL ES)
│   ├── Assets/                        # Logo.png, AppIcon.png / .ico
│   ├── Controls/                      # NumericBox, SliderField, TimelineControl, NodeGraphControl (reusable controls)
│   ├── Contracts/                     # Graphics / drawing abstractions
│   ├── Graphics/
│   │   ├── Core/                      # Scene graph, Transform, Camera, Material, Light
│   │   └── OpenGL/                    # Renderer, Shader, Mesh, Texture, Pipeline
│   ├── Helpers/                       # MeshFactory, MeshBuilder, LineIcon, converters
│   ├── Resources/
│   │   ├── Equipment/                 # Equipment library starter manifest (equipment-library.json)
│   │   ├── Localization/              # Strings.en.axaml · Strings.zh-CN.axaml
│   │   ├── Models/                    # Test model fixtures (Sphere.glb)
│   │   ├── Shaders/                   # PBR, Grid, Gizmo, Shadow, Post (GLSL ES 3.0)
│   │   └── Themes/                    # DarkTheme, LightTheme, Icons
│   ├── Services/                      # Scene, generator, picking, settings, themes, localization, export
│   │   └── Graph/                     # NodeRegistry, SceneGraphEvaluator, VisualScriptRuntime
│   ├── ViewModels/                    # MainViewModel, SceneObjectViewModel
│   └── Views/                         # MainWindow, NodeGraphWindow, dialogs, About, StartupWindow
│       └── Components/                # AppMenu, DialogTitleBar, MainView viewport host
├── tools/
│   └── cad-convert/                   # Python CAD sidecar (DXF / STEP / IFC → GLB + metadata.json; local .venv ignored)
├── VirtualPathCore.Desktop/           # Desktop host executable (Avalonia)
├── VirtualPathCore.CameraBridge/      # Headless MJPEG server + batch dataset export
├── VirtualPathCore.Tests/             # xUnit regression tests (874 tests)
└── VirtualPathCore.sln
```

---

## Brand

The Virtual Path mark is the family terrain triangle extruded into a solid: its contour field wraps across the top and side faces, one contour level is highlighted in **Path Blue** and continues through the extrusion, and a blue node marks the peak at the core. The expanded-black wordmark, Inter descriptor and shared palette — **Ink `#0A0B0D` · Paper `#F2F0E9` · Path Blue `#0A84FF`** — let Virtual Path Core, Vision and MES read as one family.

<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/brand/wordmark-dark.png"/>
    <img src="docs/brand/wordmark.png" alt="Virtual Path Core wordmark" width="360"/>
  </picture>
</p>

The deterministic Sigilgen scenes, SVG sources, PNG exports and full rationale live in [`docs/brand/`](docs/brand/README.md). Runtime copies sit in `VirtualPathCore/Assets/`: `Logo.png` (splash, title bars, About), `AppIcon.png` (window icon) and `AppIcon.ico` (Windows executable).

---

## Roadmap

- [x] PBR rendering pipeline and depth-buffer capture
- [x] Multi-viewport layout (Perspective + Top / Front / Right)
- [x] Undo / Redo with coalesced transforms and scene snapshots
- [x] glTF import / export and `.vpproj` project persistence
- [x] Virtual camera endpoints (MJPEG · 16-bit depth · RGB · intrinsics)
- [x] Procedural industrial scene generator with detailed meshes
- [x] Vision dataset export (`depth · rgb · intrinsics · instances · manifest · pointcloud.ply`)
- [x] Apple-inspired UI, Dark / Light / System themes, vector icon set
- [x] Runtime localisation: English (default) and 简体中文
- [x] Viewport picking, interactive gizmo, timeline dock, material presets, recent projects
- [x] Rotation & scale viewport gizmos with snapping, plane handles and World / Local orientation
- [x] Timeline depth: per-property tracks, draggable keyframes, magnetic playhead snapping and easing
- [x] Render performance: FPS / draw-call / triangle stats overlay and static same-material mesh batching
- [x] Cross-platform CameraBridge (managed JPEG/PNG encoders, per-platform GLFW loading, Linux CI smoke test)
- [x] Accessibility pass: keyboard focus rings, screen-reader names and WCAG 2.1 AA palette audit
- [x] Linux & macOS packaging (tar.gz + AppImage · macOS `.app` bundles) and Windows installer; optional macOS signing/notarization workflow
- [x] Avalonia 12.2 migration on the .NET 11 SDK
- [x] Tutorials and reference docs ([first-scene walkthrough](docs/first-scene.md), [CameraBridge API](docs/camerabridge-api.md))
- [x] Node graph & visual scripting: scene graph, logic graph, industrial presets, multi-select, grouping and extra geometry nodes
- [x] CAD second tier: section plane, dimension overlay, interference check, lens parametrisation, parts library and BOM export
- [x] Realistic rendering: linear Cook-Torrance PBR, PCF shadow mapping, analytic environment lighting, procedural surface detail, ACES tone mapping and bloom / vignette presentation
- [x] Graphics quality presets, render scale, shadow / post / detail toggles and collapsible workspace UI with grouped menus, quick tools and a collapsible toolbar
- [x] Scenario → scene generation and simulation playback dock (NDJSON event log replay, machine-state colours, interpolated job markers, bottleneck highlight, station KPI panel)

---

## Roadmap & Good First Issues

The public roadmap lives in a pinned GitHub issue: **[Virtual Path Core — Roadmap (v0.3.0 and beyond)](https://github.com/Virtual-Path/virtual-path-core/issues/18)** (milestone: [v0.3.0 - Editor & Platform](https://github.com/Virtual-Path/virtual-path-core/milestone/1)).

- 🧭 **Roadmap** — gizmo snapping, timeline depth, draw-call batching, cross-platform CameraBridge, accessibility pass, signed packaging, tutorials.
- 🌱 **Good first issues** — newcomer-friendly tasks with clear scope, files and acceptance criteria: [browse `good first issue`](https://github.com/Virtual-Path/virtual-path-core/issues?q=is%3Aissue+is%3Aopen+label%3A%22good+first+issue%22) (each is also listed in the pinned roadmap issue).
- 💡 Have an idea? Open a [feature request](https://github.com/Virtual-Path/virtual-path-core/issues/new?template=feature_request.yml).

---
## Contributing

Contributions are welcome! Please read [CONTRIBUTING.md](CONTRIBUTING.md) first:

1. Fork the repository and create a feature branch.
2. Follow the existing MVVM, service and XAML styling conventions; add new strings to both language dictionaries.
3. Verify with `dotnet build VirtualPathCore.sln` and `dotnet test VirtualPathCore.sln` (874 tests).
4. Open a pull request using the PR template, attaching before/after screenshots for UI work.

By participating you agree to our [Code of Conduct](CODE_OF_CONDUCT.md). For security issues, please follow [SECURITY.md](SECURITY.md) and report privately — never in a public issue.

| Project document | Description |
| --- | --- |
| [CHANGELOG.md](CHANGELOG.md) | Release history and notable changes (Keep a Changelog / SemVer) |
| [CONTRIBUTING.md](CONTRIBUTING.md) | Development setup, coding guidelines and PR process |
| [CONTRIBUTORS.md](CONTRIBUTORS.md) | Maintainer and community contributors, and how to be listed |
| [CODE_OF_CONDUCT.md](CODE_OF_CONDUCT.md) | Contributor Covenant 2.1 |
| [SECURITY.md](SECURITY.md) | Supported versions and private vulnerability reporting |
| [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) | Runtime and test dependencies with licenses and full license texts |
| [docs/first-scene.md](docs/first-scene.md) | First-scene walkthrough tutorial: generate, edit, animate, capture and export |
| [docs/camerabridge-api.md](docs/camerabridge-api.md) | CameraBridge API reference: CLI flags, HTTP endpoints, intrinsics and dataset schemas |
| [docs/accessibility.md](docs/accessibility.md) | Keyboard, screen-reader names, contrast audit and known limitations |
| [docs/plant-and-equipment.md](docs/plant-and-equipment.md) | Plant hierarchy, equipment library manifest format, equipment mesh resolution, LOD / spatial index, Scenario v1 interop and the desktop plant explorer / equipment library / station inspector / CAD import wizard / placeholder alignment UI plus the plant geometry service & export (EN · [简体中文](docs/plant-and-equipment.zh-CN.md)) |
| [docs/cad-import.md](docs/cad-import.md) | CAD import pipeline: sidecar CLI contract, DXF / STEP / IFC conversion, Core service, GLB reference rendering in the editor, import wizard, placeholder alignment, caching and limits (EN · [简体中文](docs/cad-import.zh-CN.md)) |
| [docs/sim-playback.md](docs/sim-playback.md) | Scenario → scene generation / sync, SimEvent v1 NDJSON parsing, run record model, playback engine, simulation HTTP client, playback dock UI, state colours and limits (EN · [简体中文](docs/sim-playback.zh-CN.md)) |
| [docs/plc-simulation.md](docs/plc-simulation.md) | PLC closed-loop 3D simulation: SIM PLC endpoint client, scenario and run-result parsing, playback timeline (bits / device states / cylinder interpolation / conveyor phase), parametric 3D scene presenter, window controls and limits (EN · [简体中文](docs/plc-simulation.zh-CN.md)) |
| [docs/brand/](docs/brand/README.md) | Logo, wordmark, icon and brand guide |

---

## Contributors

<p align="center">
  <a href="https://github.com/xianshi3" title="xianshi3 — creator &amp; maintainer"><img src="https://github.com/xianshi3.png" width="72" alt="@xianshi3"/></a>
  <a href="https://github.com/rajvveer" title="Rajveer (Chiranjeev) Shekhawat — MeshBuilder unit tests"><img src="https://github.com/rajvveer.png" width="72" alt="@rajvveer"/></a>
</p>

Thank you to everyone who has contributed to Virtual Path Core!

- [@xianshi3](https://github.com/xianshi3) — creator & maintainer
- [@rajvveer](https://github.com/rajvveer) — unit tests for `MeshBuilder` primitives (#14, #19)

See [CONTRIBUTORS.md](CONTRIBUTORS.md) for the full list and how to be added after your first merged contribution.

---

## License

Distributed under the **MIT License**. See [`LICENSE`](LICENSE) for details.

<p align="center">
  <sub>Built with .NET 8 · Avalonia · OpenGL ES — Virtual Path Core 0.5.1</sub>
</p>
