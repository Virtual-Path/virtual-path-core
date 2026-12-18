
<p align="center">
  <img src="https://img.shields.io/badge/.NET-8.0-512BD4?style=for-the-badge&logo=dotnet" alt=".NET 8"/>
  <img src="https://img.shields.io/badge/Avalonia-11.3-8B5CF6?style=for-the-badge&logo=avalonia" alt="Avalonia 11.3"/>
  <img src="https://img.shields.io/badge/OpenGL-ES%203.00-5586A4?style=for-the-badge&logo=opengl" alt="OpenGL ES 3.0"/>
  <img src="https://img.shields.io/badge/license-MIT-green?style=for-the-badge" alt="MIT License"/>
</p>

<p align="center">
  <img src="https://img.shields.io/badge/platform-Windows%20%7C%20Linux%20%7C%20macOS-0078D4?style=flat-square" alt="Cross-platform"/>
  <img src="https://img.shields.io/badge/build-passing-brightgreen?style=flat-square" alt="Build"/>
  <img src="https://img.shields.io/badge/PRs-welcome-orange?style=flat-square" alt="PRs Welcome"/>
</p>

<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/brand/logo-dark.png"/>
    <img src="docs/brand/logo.png" alt="Virtual Path Core" width="300"/>
  </picture>
</p>

<h1 align="center">Virtual Path Core</h1>

<p align="center">
  <b>A cross-platform 3D scene engine with PBR rendering, real-time editing, and multi-viewport support — built with Avalonia UI + OpenGL.</b>
</p>

<p align="center">
  <i>Edit, visualize, and export 3D scenes with a modern dark-themed interface.</i>
</p>

---

## Features

<table>
  <tr>
    <td width="50%">
      <h3> PBR Rendering</h3>
      <p>Physically Based Rendering with Cook-Torrance BRDF, metallic-roughness workflow, IBL-ready lighting, and normal/albedo texture mapping.</p>
    </td>
    <td width="50%">
      <h3> Multi-Viewport</h3>
      <p>Up to 4 simultaneous views: Perspective + Top / Front / Right orthographic projections with dynamic reflow layout and per-viewport labels.</p>
    </td>
  </tr>
  <tr>
    <td>
      <h3> Primitive Library</h3>
      <p>Built-in primitives: Cube, Sphere, Cylinder, Cone, Torus — each with generated geometry, custom colors, and PBR materials.</p>
    </td>
    <td>
      <h3> Transform Editing</h3>
      <p>Real-time position, rotation, and scale sliders with numeric readouts. Gizmo overlay for visual translation.</p>
    </td>
  </tr>
  <tr>
    <td>
      <h3> GLTF Import</h3>
      <p>Import GLTF/GLB models with full mesh data: positions, normals, texture coordinates, and node hierarchy.</p>
    </td>
    <td>
      <h3> MSAA Anti-Aliasing</h3>
      <p>Configurable multi-sample anti-aliasing (up to 16x) for crisp, high-quality rendering.</p>
    </td>
  </tr>
  <tr>
    <td>
      <h3> Interactive Gizmo</h3>
      <p>RGB axis gizmo at selected object position with distance-adaptive scaling for precise manipulation.</p>
    </td>
    <td>
      <h3> Grid & Axis Indicator</h3>
      <p>Configurable scene grid with subdivisions and a 3-axis orientation widget in the viewport corner.</p>
    </td>
  </tr>
  <tr>
    <td>
      <h3> Undo / Redo</h3>
      <p>Undo/redo for scene edits (add, delete, duplicate, transforms and materials) with a 100-level stack; slider changes are coalesced into a single entry.</p>
    </td>
    <td>
      <h3> Dark Theme</h3>
      <p>Modern Apple-inspired dark UI with card-based layout, consistent typography, and smooth interactions.</p>
    </td>
  </tr>
</table>

---

## Screenshots

> *(Replace these with actual screenshots of your app)*

| Multi-Viewport Layout |
|:---:|
| ![Multi-Viewport Layout](https://github.com/user-attachments/assets/06009b4a-3bdd-4e04-83ee-bd6b5c3d7571) |

---

##  Architecture

---

<img width="1717" height="916" alt="Image" src="https://github.com/user-attachments/assets/1ff8cfd0-d315-4b90-892b-0e471c6d7b73" />

---

### Design Principles

- **MVVM Architecture** — Clean separation between UI and business logic via `CommunityToolkit.Mvvm` with source generators
- **Abstraction-First** — `IGraphicsHost<T>` interface decouples the GL context from rendering services
- **Observable Everywhere** — `INotifyPropertyChanged` drives both UI updates and render invalidation
- **Thread-Safe Scene** — Lock-free snapshot pattern for thread-safe scene iteration during rendering

---

## 🛠️ Technology Stack

| Category | Technology |
|----------|-----------|
| **UI Framework** | [Avalonia UI](https://www.avaloniaui.net/) 11.3 — cross-platform desktop |
| **Language** | C# 12 (.NET 8.0) with nullable reference types |
| **Graphics API** | OpenGL ES 3.0 via [Silk.NET](https://github.com/dotnet/Silk.NET) 2.22 |
| **MVVM Toolkit** | [CommunityToolkit.Mvvm](https://github.com/CommunityToolkit/dotnet) 8.4 — source generators |
| **Model Import** | Custom glTF/GLB parser (`System.Text.Json`), PBR factors, embedded textures |
| **Serialization** | System.Text.Json for project files (.vpproj) |
| **Packaging** | Single executable with self-contained publish support |

---

## Getting Started

### Prerequisites

- [.NET 8.0 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) or later
- A GPU with OpenGL ES 3.0 support (integrated or discrete)

### Build & Run

```bash
# Clone the repository
git clone https://github.com/yourusername/VirtualPath-Core.git
cd VirtualPath-Core

# Build the solution
dotnet build

# Run the desktop application
dotnet run --project VirtualPathCore.Desktop
```

### Publish as Standalone

```bash
dotnet publish VirtualPathCore.Desktop -c Release -r win-x64 --self-contained
```

---

## Virtual Camera (headless MJPEG server)

`VirtualPathCore.CameraBridge` can run the production-line scene **without any window** and serve
it as an MJPEG stream, so machine-vision software can treat the 3D engine as a camera:

```bash
dotnet run --project VirtualPathCore.CameraBridge -- --serve [--port 8080] [--width 1280] [--height 720] [--fps 30]
```

```
=== virtual camera server ===
  resolution : 1280x720
  fps        : 30
  stream url : http://127.0.0.1:8080/cam1
  depth url  : http://127.0.0.1:8080/cam1/depth
  rgb url    : http://127.0.0.1:8080/cam1/rgb
  calib url  : http://127.0.0.1:8080/cam1/intrinsics
```

- **`/cam1`** — MJPEG RGB video stream. Consume it with OpenCV directly: `new VideoCapture("http://127.0.0.1:8080/cam1")`.
- **`/cam1/depth`** — one-shot 16-bit greyscale PNG depth image in millimetres, captured from the
  render target's OpenGL depth buffer (camera Z, background/invalid = 0).
- **`/cam1/rgb`** — one-shot JPEG colour frame aligned with the depth image.
- **`/cam1/intrinsics`** — JSON camera intrinsics (`width, height, fx, fy, cx, cy, near, far,
  depthUnit: "mm", depthScale`) plus camera position/orientation. `fx = fy = height / (2*tan(fov/2))`,
  `cx = width/2`, `cy = height/2`.
- Unknown paths get a 404; the 404 body lists the available endpoints.
- Log lines worth knowing:
  - `[serve] client connected: <addr>` — a consumer attached
  - `[serve] streaming... frame N, pushed M` — frames flowing (`M < N` means a write failed)
  - `[serve] rejected /xxx (allowed: /cam1, /cam1/depth, /cam1/rgb, /cam1/intrinsics)` — a consumer asked for the wrong path
- The scene (`DemoScene`) is a production inspection station: gantry, yellow warning lines,
  a three-colour tower beacon, conveyor, upstream/downstream totes, and workpieces that include
  deliberately non-conforming parts (dark red with a black marker post). Same-coloured decoy
  blocks sit on the back wall so detection is not trivially easy.
- `DemoScene.InspectionX` and `DemoScene.InspectionHalfWidth` (0 and 0.75) give the inspection
  station's world position — use them to align a vision ROI.

Pairing with `virtual-path-vision`: source *Network Stream*, host `127.0.0.1`, port `8080`,
path **`/cam1`**. The vision app's **3D** panel consumes `/cam1/depth`, `/cam1/rgb` and
`/cam1/intrinsics` from the same base URL.

### Desktop editor UI

The desktop editor exposes the same capture data without running the headless server:

- **Toolbar → Virtual Camera** or **File → Virtual Camera...** opens the *Virtual Camera* window.
  It shows the headless endpoint list (base URL editable, *Copy endpoints*, *Copy run command*) and
  the current viewport capture: resolution, `fx, fy, cx, cy`, near/far and the intrinsics JSON preview.
- **File → Export Depth Map...** saves the current editor viewport as a 16-bit greyscale PNG depth
  map in millimetres (0 = background/invalid), pixel-aligned with the current framing.
- **File → Export Camera Intrinsics...** saves the matching camera intrinsics JSON.
- The desktop renderer resolves depth from its scene FBO (including the MSAA depth resolve) and
  shares the linearization / PNG16 encoding logic with CameraBridge.

### Industrial scene generator and Vision export

- **Toolbar → Industrial Scene** or **Scene → Generate Industrial Scene...** opens the generator
  window: choose scene type, random seed, workpiece count and whether to include anomalies, then
  click **Generate into editor**. Generated objects are regular editor objects (scene tree,
  transform/material properties, undo of edits, save `.vpproj`, import/export glTF).
- Scene types are built from detailed procedural meshes (`Helpers/MeshBuilder.cs`: chamfered boxes,
  revolved profiles, tubes along paths, torus rings, hex prisms) instead of plain primitives, with a
  shared cast of industrial props (articulated robot arm, vision gantry with ring light, control
  cabinet with HMI/e-stop/lamps, stack lights, safety fencing, factory wall with columns and windows,
  extruded conveyor with rollers, drive motor and guide rails, ribbed totes, slatted pallets,
  taped/labelled cartons, machined shafts/nuts/bushings, granite stand, V-block, dial indicator,
  inspection light bar and clamps):
  - **Inspection Line** — conveyor line with belt, rollers, drive unit and yellow guides, a vision
    gantry with camera and ring light, safety light-curtain posts, control cabinet, stack light,
    e-stop, safety fences, OK/NG totes, a robot arm and workpieces (red control box, green valve body,
    blue steel drum, taped carton, defect box with marker).
  - **Bin Picking** — ribbed steel bin with reinforced rim, robot arm reaching in from the side and
    scattered machined parts (stepped steel shafts, brass blocks with bores, anodized blue balls,
    hex nuts, copper bushings, optional missing-hole defect block).
  - **Palletizing** — slatted wood pallet with taped, labelled cartons (brown/blue/white), an
    optional tilted damaged carton, a robot arm, infeed roller conveyor with waiting cartons,
    hazard-striped floor zone, spare pallet stack, control cabinet, stack light and safety fence.
  - **Assembly** — cast machine base, aluminum tooling plate with mounting-hole grid, four precision
    locator pins, blue anodized workpiece plate with milled pocket/bores, L-bracket with gussets and
    bolts, brass flanged bushing, toggle clamps, spare-parts tray and an optional misplaced red
    spacer under a lifted plate corner.
  - **Measurement** — granite surface plate on a steel stand with threaded inserts, stepped gauge
    blocks, precision pin, reference sphere, slotted block, V-block, and a dial indicator on a stand
    with its probe touching the first step; optional red bump defect.
  - **Surface Defect** — heavy machine table, clamped brushed-steel test plate with mounting holes,
    overhead gantry with a lit inspection bar, and scratches, pit and stain defects.
  Each scene has its own framed camera preset.
- **File → Export Vision Package...** writes a `virtual-path-vision`-ready folder:
  `depth.png` (16-bit mm), `rgb.png`, `intrinsics.json`, `instances.json` (labels, transforms,
  material colour), `manifest.json` (scene type, seed, options, point count, instances) and
  `pointcloud.ply` (binary coloured point cloud in millimetres).
- Headless CameraBridge can serve or batch-export the same scenes:
  ```powershell
  dotnet run --project VirtualPathCore.CameraBridge -- --serve --scene bin-picking --seed 42 --workpieces 8 --width 640 --height 480
  dotnet run --project VirtualPathCore.CameraBridge -- --export-vision ./vision-dataset --scene palletizing --variants 5 --seed 100
  ```
  `--scene` accepts `inspection-line`, `bin-picking`, `palletizing`, `assembly`, `measurement`,
  `surface-defect`; add `--no-defects` to omit anomalies.

---

## Editor UI

The desktop editor uses a responsive three-pane layout (scene hierarchy · 3D viewport · inspector)
and an Apple-inspired design system with **Dark, Light and Follow System** appearance (runtime
switchable in Settings, persisted in `settings.json`): macOS system gray surfaces, flat system-blue
accents, hairline separators, Inter / Segoe UI Variable typography, SF Symbols-style stroked vector
icons (`Helpers/LineIcon.cs`, `Resources/Themes/Icons.axaml`), grouped toolbar segments with ghost
buttons, editable numeric fields, right-aligned app-drawn window controls (inset when maximized)
and app-drawn alert sheets.

**Editing workflow**
- **Viewport picking**: click objects to select (hover outline, blue selection bounds, double-click
  to frame, Esc / empty click deselects).
- **Interactive gizmo**: drag Move / Rotate / Scale handles directly in the viewport (`1` / `2` / `3`
  switch modes; the active mode is highlighted; drags are one undo step).
- **Inspector**: numeric fields (type / Enter / arrow keys) beside every slider, per-section reset
  buttons, RGB swatch + hex readout, material presets (steel, aluminium, brass, rubber, plastic,
  wood) and texture clear buttons.
- **Scene tree**: multi-select (Ctrl+click), right-click menu (rename, focus, duplicate,
  show/hide, move to root, delete), search clear / no-results message, drag-and-drop reparenting;
  `.vpproj` / `.gltf` / `.glb` files can be dropped onto the window.
- **Timeline**: collapsible dock with scrubbable ruler, playhead, keyframe markers and a per-object
  keyframe list (jump / delete); playback position stays in sync with the toolbar.
- **Recent projects, auto-save and layout memory**: recent projects are listed when nothing is
  selected, Settings can auto-save to `%APPDATA%\VirtualPathCore\autosave.vpproj`, and window
  bounds / panes are restored on the next launch (**Window → Reset Window Layout** resets them).
- **About / help**: **Help → About** shows the logo and assembly version; menus show shortcut
  accelerators; `Ctrl+,` opens Settings. Generating or clearing a scene is a single undo step.
- **Wide windows (≥ 1080 px):** all three panes are visible; the toolbar wraps into grouped tool clusters
  (history/gizmo, camera views, add primitive/light, animation, industrial scene/virtual camera/export,
  pane toggles).
- **Compact windows (< 1080 px):** side panes collapse automatically and can be opened one at a time
  from the **Scene** / **Inspector** toggle buttons in the toolbar (or **Window** menu). Toolbar groups
  wrap onto multiple rows instead of clipping.
- **Inspector quick start:** when no object is selected, shortcuts to generate an industrial scene,
  open the Virtual Camera window and export a Vision package are shown directly in the inspector.
- **Add primitives/lights** are grouped into toolbar/sidebar dropdowns to keep the workspace uncluttered.

### Settings and language

- **Toolbar → Settings** or **Edit → Settings...** opens the Settings window (custom title bar, same
  card style as the other dialogs).
- **Language** switches the whole editor at runtime between **English** and **简体中文**. The
  string dictionaries (`Resources/Localization/Strings.en.axaml` and `Strings.zh-CN.axaml`) are
  swapped in place by `LocalizationService`, so open windows, menus, tooltips and status messages
  update immediately without restarting.
- **Default MSAA** (1/2/4/8/16) and **Show grid on startup** are applied immediately and restored on
  the next launch.
- Preferences (language, MSAA, grid default, recent projects) are saved to
  `%APPDATA%\VirtualPathCore\settings.json`; the Settings window shows the exact file path.

##  Controls

| Input | Action |
|-------|--------|
| **Left-click + drag** | Orbit camera |
| **Scroll wheel** | Zoom in/out |
| **Right-click + drag** | Pan camera |
| **Click object in tree** | Select object |
| **Slider drag** | Modify transform / material |

---

##  Project Structure

```
VirtualPath-Core/
├── VirtualPathCore/                    # Core library
│   ├── Contracts/                      # Abstraction interfaces
│   ├── Graphics/
│   │   ├── Core/                       # Scene graph, Transform, Camera, Material, Light
│   │   └── OpenGL/                     # Renderer, Shader, Mesh, Texture, Pipeline
│   ├── Helpers/                        # MeshFactory, Math utilities, Converters
│   ├── Models/                         # Serializable data models
│   ├── Resources/
│   │   ├── Shaders/                    # GLSL shaders (PBR, Grid, Gizmo)
│   │   └── Themes/                     # UI theme resources (Dark)
│   ├── Services/                       # Scene management, project persistence, settings, undo/redo
│   ├── ViewModels/                     # MVVM view models
│   └── Views/                          # Avalonia XAML+code-behind
├── VirtualPathCore.Desktop/            # Desktop host executable (Avalonia)
├── VirtualPathCore.CameraBridge/        # Headless host: offscreen rendering + MJPEG server
│   ├── Program.cs                      # Entry point / argument dispatch
│   ├── ServeProgram.cs                 # --serve: virtual camera
│   ├── MjpegServer.cs                  # Minimal multipart/x-mixed-replace server (/cam1)
│   ├── DemoScene.cs                    # Production inspection station scene
│   ├── HeadlessGraphicsHost.cs         # Offscreen GL context
│   └── Diagnostics/                    # One-off matrix/GPU/scene probes
└── VirtualPathCore.Tests/              # xunit regression tests
    ├── TransformTests.cs               # Matrix/camera math
    └── RenderingRegressionTests.cs     # Projection and clipping invariants
```

> The `Diagnostics/` files in `VirtualPathCore.CameraBridge` are **throwaway
> diagnostics** kept for reproducibility: each one settled a specific question that static
> reading could not (matrix upload conventions, GPU ground truth, tangents). Run them
> explicitly rather than expecting them in normal use.

---

##  Roadmap

- [x] PBR rendering pipeline
- [x] Primitive generation (Cube, Sphere, Cylinder, Cone, Torus)
- [x] GLTF model import
- [x] Multi-viewport layout
- [x] Transform editing (position, rotation, scale)
- [x] Undo / Redo system (add, delete, duplicate, transform, material)
- [x] Translation gizmo
- [x] Dark theme UI
- [ ] Rotation & scale gizmo
- [x] Material editor (texture selection)
- [x] Scene hierarchy drag-and-drop
- [x] Export to GLTF
- [x] Scene animation / keyframing
- [x] Settings window (language, MSAA, grid) with persistent storage
- [x] Runtime localization: English / 简体中文
- [ ] Linux & macOS packaging

---

## Brand

The mark is the Virtual Path terrain triangle extruded into a solid: its contour field is carried
across the top and side faces, one contour level is highlighted in path blue and continues through
the extrusion, and a blue node marks the peak at the core. The expanded-black wordmark, Inter
descriptor and ink/paper/blue palette are shared with Virtual Path Vision, so the two applications
read as one family.

The editable Sigilgen scenes, SVG and PNG exports and the full rationale live in
[`docs/brand/`](docs/brand/README.md). Runtime copies sit in `VirtualPathCore/Assets/`: `Logo.png`
for the startup splash, `AppIcon.png` for the window icon and `AppIcon.ico` for the Windows
executable.

---

##  Contributing

Contributions are welcome! Please feel free to submit a Pull Request.

1. Fork the project
2. Create your feature branch (`git checkout -b feat/amazing-feature`)
3. Commit your changes (`git commit -m 'feat: add amazing feature'`)
4. Push to the branch (`git push origin feat/amazing-feature`)
5. Open a Pull Request

---

## 📄 License

Distributed under the **MIT License**. See `LICENSE` for more information.

---

<p align="center">
  Made with ❤️ by <a href="https://github.com/anomalyco">anomalyco</a>
</p>
