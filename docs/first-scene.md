# Your First Scene — Virtual Path Core Walkthrough

This tutorial takes about 15 minutes and covers the whole editor loop: generate a procedural
industrial scene, inspect and edit objects, animate them on the timeline, capture the virtual
camera and export a labelled Vision dataset.

## 1. Install and launch

**Option A — download a release** (no .NET installation needed): grab the package for your OS
from [GitHub Releases](https://github.com/Virtual-Path/virtual-path-core/releases/latest)
(`-setup.exe` or portable `.zip` for Windows, `.AppImage` or `.tar.gz` for Linux, `.app`
zip for macOS).

**Option B — run from source**: install the [.NET 11 SDK](https://dotnet.microsoft.com/download/dotnet/11.0)
(required by Avalonia 12's compiler; pinned in `global.json`) and the [.NET 8 runtime](https://dotnet.microsoft.com/download/dotnet/8.0),
then:

```bash
git clone https://github.com/Virtual-Path/virtual-path-core.git
cd virtual-path-core
dotnet run --project VirtualPathCore.Desktop
```

The editor opens with a dark neutral-graphite theme. The window is organised as:

- **Title bar** — app menu (File / Edit / Scene / View / Tools / Window / Help), pane toggles, Settings
  and window controls on the right.
- **Toolbar** — a compact, collapsible single row: icon-only Undo / Redo and Move / Rotate / Scale,
  gizmo **World / Local** and **Snap**, camera (Frame / Reset / Top / Front / Right views), a grouped
  **Add** flyout (primitives, parametric bodies, lights, parts), animation controls (Add Key,
  playhead chip, Play / Pause / Stop, Timeline), **Industrial Scene**, a **Tools** flyout (Node Graph,
  Virtual Camera, Measure, Dimensions, section plane, interference check, Export Vision) and a
  chevron that collapses / expands the toolbar.
- **Scene** (left) — collapsible **Scene** section (search, hierarchy, drag-and-drop reparenting,
  visibility eye toggles) plus a collapsible **Quick Tools** grid (Industrial Scene, Node Graph,
  Virtual Camera, Measure, Dimensions, Export Vision) and pinned **Duplicate / Delete** actions.
- **Viewport** (centre) — real-time OpenGL ES PBR view with a **render stats overlay** (FPS, draw
  calls, objects, triangles, vertices) under the *Perspective* badge.
- **Inspector** (right) — transform, rotation, scale, material and light editors.
- **Timeline dock** (toggle **Timeline** in the toolbar) — three property tracks with a scrubbable ruler.
- **Status bar** — modified indicator, camera messages, MSAA selector and shortcut hint.

## 2. Generate an industrial scene

1. Click **Industrial Scene** in the toolbar (also available in **Quick Tools** on the sidebar and
   **Tools → Industrial Scene** / **Scene → Generate Industrial Scene...**).
2. Pick a scene type — *Inspection Line* is a good start — and optionally tweak **Seed**,
   **Workpiece count** and **Include defects**.
3. Click **Generate into editor**.

The generator builds a detailed scene (Inspection Line: 41 objects, ~26k triangles) with a conveyor,
vision gantry and ring light, robot arm, safety fences, control cabinet, stack lights, parts, bins
and a granite inspection table. The camera is framed with the matching scene preset, and the whole
generation is a **single undo step** (`Ctrl+Z` restores the previous scene).

> With static mesh batching enabled you will see the **Draws** figure in the stats overlay stay far
> below the object count: active objects that share the same metallic-roughness material are merged
> into one world-space draw call each.

## 3. Navigate and select

| Action | Input |
| --- | --- |
| Orbit | Left-drag in the viewport |
| Zoom | Mouse wheel (or `+` / `-`) |
| Pan | Right-drag (or `Q` / `E`, `W A S D` orbits) |
| Select | Click an object in the viewport or click its row in the Scene tree |
| Frame selection | Double-click the object, press `F`, or use **Frame** |
| Clear selection | Click empty space or press `Esc` |

Hovering an object shows a faint white outline; the selected object gets a blue bounding box and
a transform gizmo. The Scene tree search box filters the hierarchy live — press `Esc` in the box to
clear the filter.

## 3b. Sidebar, toolbar & menus

- **Sidebar sections** — click the chevron beside **SCENE** to fold or unfold the search box and
  hierarchy; click the chevron beside **QUICK TOOLS** to fold the six shortcut buttons. The
  **Duplicate / Delete** bar stays pinned at the bottom.
- **Quick Tools** — one click opens **Industrial Scene**, **Node Graph** or **Virtual Camera**,
  toggles **Measure** or **Dimensions**, or starts **Export Vision**.
- **Collapsible toolbar** — the chevron at the far right folds the toolbar to a slim bar and expands
  it again (also **View → Toggle Toolbar** / **Window → Toggle Toolbar**). Icon-only buttons keep
  tooltips and accessible names.
- **Grouped Add flyout** — the toolbar **Add** button opens submenus for **Primitives**,
  **Parametric primitives**, **Lights** and the **Parts Library**.
- **Tools flyout** — Node Graph, Virtual Camera, Measure, Dimensions, section plane, interference
  check and Export Vision live in one toolbar menu; **Quick Tools** and the **Tools** menu mirror the
  most-used entries.
- **Menus** — **File → Export** collects model, STL, OBJ, BOM, depth, intrinsics and Vision package
  exports; **Scene → Add / Inspect** groups creation and inspection commands; **Edit** adds
  Duplicate / Delete; **View** toggles grid, render stats and the toolbar; **Tools** opens the
  node graph, virtual camera, industrial scene generator and Vision export; **Window** toggles the
  Scene / Inspector / toolbar and resets the layout.

## 4. Move, rotate and scale with the gizmo

- Switch modes with `1` (Move), `2` (Rotate), `3` (Scale) or the toolbar buttons.
- **Move** shows red/green/blue axis arrows plus three small square **plane handles** (XY / XZ / YZ):
  drag an arrow to move along an axis, or drag a square to slide in that plane.
- **Rotate** shows three rings; **Scale** shows three axis handles with cube knobs.
- Toggle **Snap** in the toolbar (or hold `Ctrl` while dragging) to snap translation to 0.25 units,
  rotation to 15° and scale to 0.1 increments.
- Toggle the gizmo orientation with **World / Local** (shortcut `X`): in **Local** space the gizmo
  rotates with the object and rotation uses the object's own axes; scale is always local.
- Every drag is recorded as one undo step; `Ctrl+Y` or `Ctrl+Shift+Z` redoes.
- For precise values use the **Inspector**: transform/rotation/scale rows have editable number
  fields beside each slider, plus per-section reset buttons.

## 5. Edit materials, lights and textures

Select a mesh object and scroll to **Material** in the Inspector:

- Pick a preset swatch (steel, aluminium, brass, rubber, plastic, wood) or drag **Metallic** /
  **Roughness** and the **Albedo R/G/B** channels; the hex readout updates live.
- **Albedo Map** / **Normal Map** open a file picker for a texture image; the clear (`×`) button
  removes the texture again. Textured objects are drawn individually rather than batched.
- Add a **Directional Light** or **Point Light** from **+ Light** in the toolbar; select it to edit
  intensity and colour in the Inspector.

## 6. Animate with the timeline

1. Toggle **Timeline** in the toolbar to open the dock. It shows three tracks — **Position**,
   **Rotation**, **Scale** — for the selected object.
2. With the playhead at `0.00s`, select an object and click **Add Key** to key all three channels
   (or use the **+ Position / + Rotation / + Scale** buttons to key a single channel).
3. Scrub the ruler (it magnetically snaps to nearby keyframes) or drag the playhead, move the object
   with the gizmo, and click **Add Key** again at the new time.
4. **Drag a keyframe diamond** on any track to retime it (0.1 s snapping); dropping it onto another
   keyframe merges the channels. Click a diamond to jump the playhead to it.
5. Change a keyframe's interpolation in the **easing** combo box in the keyframe list: *Linear*,
   *Ease In*, *Ease Out*, *Ease In-Out* or *Step*.
6. Press **Play** (triangle) to preview, **Pause** to hold, **Stop** to return to `0.00s`. Objects
   with keyframes — and their children — stay unbatched while playing so animation updates every
   frame.
7. Every generated industrial scene comes with a **looping preset animation** already on the
   timeline: select any moving object to inspect its keyframes, or press **Play** immediately to
   preview the conveyor, robot, clamp, gauge or light-bar motion. The same preset plays
   automatically in CameraBridge `--serve --scene <name>`.

## 7. Tune settings

Open **Settings** with the gear button or `Ctrl+,`. Preferences are grouped into **Appearance**,
**Graphics & Performance**, **Scene & Workspace** and **Storage** cards and saved to
`%APPDATA%\VirtualPathCore\settings.json`:

- **Appearance** — **Language** (English or 简体中文, switched at runtime) and **Appearance**
  (Follow System, Dark or Light).
- **Graphics & Performance** — a **Quality preset** (Performance / Balanced / High / Ultra / Custom)
  that resolves to concrete values for:
  - **Render scale** — 50% / 65% / 75% / 100% / 150% internal 3D resolution (presentation still
    fills the viewport; depth / RGB captures use the scaled resolution).
  - **Default MSAA** — 1× to 16× anti-aliasing for the viewport.
  - **Shadows** — Off / Low (512 px) / Medium (1024 px) / High (2048 px) directional shadow map.
  - **Post-processing (bloom + vignette)** — display-only presentation pass; exports stay clean.
  - **Procedural surface detail** — brushed metal, epoxy floor joints, cardboard, wood and glass
    micro-detail.
  - **Show render stats overlay** — FPS / draw-call / geometry overlay in the viewport.
  Changing any individual option switches the preset to **Custom**; the default **High** preset is
  100% render scale, MSAA 4, Medium (1024 px) shadows, post-processing and detail on.
- **Scene & Workspace** — **Show grid on startup**, **Length unit** (millimetres or metres for all
  length inputs and read-outs), **Default camera FOV** (20°–90°, applied immediately and when the
  viewport camera is created) and **Auto-save** (off, 30 s, 1 min or 5 min to `autosave.vpproj`).
- **Storage** — shows the path of the settings file.
- **Reset Defaults** restores every option (including graphics quality) to the defaults; **Save**
  applies the graphics settings to the live viewport immediately.

## 7b. CAD tools

- **Parametric primitives** — the **Add → Parametric primitives** menu (toolbar **Add** flyout or
  **Scene → Add**) adds a Parametric Box, Cylinder, Tube or
  Prism. Select it and edit **Parameters** in the Inspector (dimensions, bevel, wall thickness,
  segments/sides): the mesh is regenerated at the exact size instead of scaling the transform, and
  every edit is undoable.
- **Size & placement** — the **Size** card shows world-space X × Y × Z in the active unit.
  **Drop to Floor** puts the lowest point on Y = 0 (also for rotated objects); **Center XZ** moves
  the selection to the world origin.
- **Measure (`M`)** — toggle **Measure** in the toolbar, then click two points. The cursor snaps to
  vertices, edge midpoints and face centres within 12 px, or to the ground plane when the ray misses
  geometry. A yellow preview line and distance label follow the cursor; clicking the second point
  commits the measurement to the Inspector list (persisted in `.vpproj`). `Esc` cancels the pending
  point or leaves Measure mode.
- **Align, distribute & arrays** — multi-select with `Ctrl`+click in the viewport or scene tree.
  The **Align & Array** card aligns min/centre/max on X/Y/Z, equalises gaps (3+ objects) and builds
  **linear** (count, spacing X/Y/Z) or **circular** (count, sweep, axis) arrays in one undo step.
- **STL / OBJ** — **File → Import Model…** (or drag-and-drop) reads `.stl` (binary or ASCII) and
  `.obj` (with `.mtl` colours) alongside glTF; **File → Export STL…** and **File → Export OBJ…**
  write world-space meshes. STL and OBJ coordinates are millimetres (scaled ×0.001 into scene
  metres on import and ×1000 on export).
- **Section plane** — in the **Arrange** tab enable **Section plane**, pick the axis (X / Y / Z),
  type an offset in the active unit and use **Flip** to swap the cut side. Geometry on the positive
  side of the plane is discarded in the PBR shader and an orange grid marks the cutting plane in the
  viewport; orbit or offset the plane to see the cut clearly. The plane is a viewport tool and is not
  saved in the project.
- **Dimensions** — toggle the **Dimensions** icon in the toolbar (or **Show dimensions** in the
  Arrange tab) to draw colour-coded width / height / depth lines and labels (red X, green Y, cyan Z)
  around the selected object, in the active unit.
- **Interference check** — in the Arrange tab set the **Clearance** threshold and click **Check
  interference**. Every pair of mesh objects (including children of assemblies) is tested by
  world-space bounding boxes: overlaps are listed first with overlap depth and per-axis overlap,
  followed by pairs closer than the threshold with their gap. Hidden objects and lights are ignored;
  results are cleared when the scene is replaced.
- **Parts library** — the **Parts** toolbar menu (or **Scene → Parts Library**) inserts ready-made
  industrial assemblies resting on the floor: Pallet, Carton, Bolt, Flange, Bracket, Sensor Post,
  Gear and Roller. Each insertion is a single undo step; assemblies expand in the scene tree.
- **BOM export** — **File → Export BOM (CSV)…** writes a UTF-8 (BOM) CSV with one row per mesh
  object: hierarchical name, kind, world-space length / height / depth in millimetres, world
  position, material name, metallic, roughness and parametric parameters (for parametric
  primitives).

## 7c. Node graph & visual scripting

Click **Node Graph** in the toolbar to open the node graph editor. It has two modes, both saved in
the `.vpproj` project:

- **Scene Graph** builds objects procedurally. The starter graph is a **Box → Scene Output** link.
  Add nodes from the left palette (or **Add Node**): parametric primitives, Transform, Linear /
  Circular Array, Align, Drop to Floor, Scatter (seeded), Material, Group and Scene Output. Drag
  from an output port to an input port to connect (invalid or cyclic links are rejected), drag
  nodes to move them, drag empty space to pan and scroll to zoom. With **Auto-bake** enabled every
  edit immediately re-bakes the scene; **Bake to Scene** applies the graph as an undoable step.
  Selecting a node shows its parameters in the right inspector.
- **Logic Graph** drives existing scene objects while the timeline plays. Connect an event
  (**On Start**, **On Tick** with `Delta` / `Time` outputs, or **On Time**) to actions (**Move**,
  **Rotate**, **Scale Tween**, **Set Visible**, **Set Color**); use **If** / **Sequence** for flow
  and **Number** / **Compare** / **Random** for data. Each action picks its **Target** object from
  the scene. Press **Run** (or the toolbar Play button) to execute, **Pause** to hold and **Reset**
  (or Stop) to restore every touched object to its original transform, colour and visibility.
- **Presets** (Scene Graph toolbar) loads ready-made industrial layouts: Inspection Line, Pallet
  Stack, Flange with Bolt Circle, Surface Scatter Plate and Helical Steps. Each preset is a normal
  editable graph (with group frames) and is applied as one undo step.
- **Extra geometry nodes**: **Mirror** (flip across X/Y/Z), **Path Array** (place copies along a
  line or helix), **Instance** (turn marker transforms into prototype copies) and **Surface
  Scatter** (scatter copies across the up-facing surfaces of a mesh with normal alignment).
- **Canvas**: drag on empty space to box-select, `Ctrl`+click to toggle nodes, drag to move the
  whole selection, `Ctrl+C` / `Ctrl+V` / `Ctrl+D` copy / paste / duplicate, right-click for the
  context menu, `Ctrl+G` to wrap the selection in a titled **group frame** (drag its header to
  move the frame with its nodes, rename it in the inspector, `Ctrl+Shift+G` to ungroup). Pan with
  right-drag / middle-drag and zoom with the wheel. Undo / redo (`Ctrl+Z` / `Ctrl+Y`) works for
  all graph edits, `Del` deletes the selection and **Fit View** frames the whole graph.

## 7d. Realistic rendering & lighting

- **Linear PBR** — albedo colours from the palette, colour pickers and textures are converted from
  sRGB to linear, lit with a Cook-Torrance GGX / Smith / Schlick model and tone-mapped with ACES
  before sRGB output. Metallic / roughness now behave like a standard metallic-roughness workflow:
  bare metals use high metallic values and tinted reflections, painted parts use low metallic and
  sharp clearcoat-like highlights, and rubber / cardboard / wood stay rough and diffuse.
- **Shadows** — the directional key light renders a 1024² packed-depth shadow map fitted to the
  scene bounds (including children and moving objects) and samples it with 3×3 PCF, normal offset
  and slope bias. Shadows are visible on the floor, walls and other objects; `CastShadows` /
  `ShadowStrength` on a directional light control the effect. The section plane still clips the
  main pass normally.
- **Environment & emissive lighting** — ambient lighting uses a procedural factory environment
  (cool sky / ceiling, neutral horizon, dark floor bounce) for diffuse irradiance and roughness-aware
  specular reflections with soft overhead strip lights and window panels. Emissive materials make
  lamps, stack-light beacons, HMI screens, the inspection ring light and window glass glow.
- **Procedural surface detail** — generated materials carry a `SurfaceDetail` style evaluated in
  world space with normal perturbation: brushed metal streaks, painted-metal orange peel, concrete
  mottling, cardboard fibres, wood grain, rubber grain, screen scanlines, epoxy floor mottling /
  scuffs / expansion joints and window-glass daylight gradient. Detail settings are stored per
  material and persist in `.vpproj`.
- **Lighting rigs** — every generated industrial scene sets a warm shadow-casting key light, cool
  and warm fill point lights and ambient intensity scaled to the stage bounds (close-up scenes get
  brighter fill and a softer key). The rig is saved in the project file and restored on undo / redo,
  clear and scene-graph bake; clearing a scene resets lighting to defaults.
- **Presentation post-processing** — the desktop viewport adds a half-resolution bright-pass bloom
  (soft glow around bright lamps, glass and highlights) and a subtle vignette when presenting the
  frame. These effects are display-only: the scene render target used for depth / RGB export,
  intrinsics and the headless CameraBridge stays clean and physically consistent.
- **Performance** — shadow and post passes are skipped/cached when nothing changes, static
  same-material geometry is still merged by full material key (including detail and emissive), and
  the renderer remains on-demand: it only draws when the scene, camera or UI requests a frame.
  **Settings → Graphics & Performance** exposes presets (Performance / Balanced / High / Ultra),
  render scale 50–150%, shadow resolution, bloom / vignette and procedural-detail toggles; turning
  an effect off skips its pass entirely.

## 8. Virtual camera and exports

- **Virtual Camera** in the toolbar opens a window with a **Lens & Sensor** card, the live endpoint
  URLs (`/cam1`, `/cam1/depth`, `/cam1/rgb`, `/cam1/intrinsics`), a copy button for the headless
  `--serve` command, a capture summary, and buttons to export the current depth map or intrinsics.
- **Lens parametrisation** — in the Lens & Sensor card enter a focal length (mm) and pick a sensor
  preset (1/2.8″, 1/1.8″, 2/3″ or 1″). The card shows the resulting horizontal, vertical and diagonal
  field of view; **Apply to viewport** sets the viewport vertical FOV (clamped to 20°–90°), updates
  the intrinsics preview (`fx = fy = height / (2·tan(VFOV/2))`) and remembers the focal length and
  sensor in settings. Reopening the window derives the focal length from the current viewport FOV.
- **File → Export Depth Map…** writes the current viewport as a 16-bit millimetre PNG;
  **File → Export Camera Intrinsics…** writes `intrinsics.json`; **Export Vision** / **Export Vision
  Package…** asks for a folder and writes the complete dataset (`depth.png`, `rgb.png`,
  `intrinsics.json`, `instances.json`, `manifest.json`, `pointcloud.ply`).
- For a live camera feed from the command line:

  ```bash
  # Windows / macOS
  dotnet run --project VirtualPathCore.CameraBridge -- --serve --scene inspection-line --port 8080

  # Headless Linux (Xvfb + Mesa)
  xvfb-run -a dotnet run --project VirtualPathCore.CameraBridge -- --serve --scene inspection-line
  ```

  Then open `http://127.0.0.1:8080/cam1` in OpenCV/virtual-path-vision or fetch single frames:

  ```bash
  curl -s -o rgb.jpg http://127.0.0.1:8080/cam1/rgb
  curl -s -o depth.png http://127.0.0.1:8080/cam1/depth
  ```

- Batch export without the UI:

  ```bash
  dotnet run --project VirtualPathCore.CameraBridge -- --export-vision ./vision-dataset \
    --scene palletizing --variants 5 --seed 100
  ```

See the [CameraBridge API reference](camerabridge-api.md) for every endpoint, CLI option and file schema.

## 9. Save and reopen

- **Ctrl+S** saves the project as `.vpproj` (scene graph, materials, textures, lights, animation
  keyframes with channels and easing, camera-independent data). **Ctrl+Shift+S** saves a copy.
- **Ctrl+O** opens a project; you can also drag a `.vpproj`, `.gltf`, `.glb`, `.stl` or `.obj` file onto the window.
- Measurements, parametric primitive parameters, material detail / emissive settings, the scene
  lighting rig and both node graphs (scene / logic) are stored in the project file as well.
- Recent projects appear in the empty Inspector when nothing is selected.
- Window layout, open panes and appearance are remembered between sessions (**Window → Reset Window
  Layout** restores the default).

## Troubleshooting

- **CameraBridge fails on a headless Linux box** — GLFW needs a display: run under
  `xvfb-run -a` and make sure Mesa is installed (`libgl1-mesa-dri libglx-mesa0 libegl1 libgles2`).
- **macOS says the app is from an unidentified developer** — release bundles are unsigned unless
  the optional signing workflow has been run; right-click the app and choose **Open**, or clear the
  quarantine flag: `xattr -dr com.apple.quarantine "Virtual Path Core.app"`.
- **Build fails after switching branches** — the solution needs the .NET 11 SDK selected by
  `global.json` plus the .NET 8 runtime for tests; run `dotnet --version` to confirm `11.0.x`.
- **Viewport feels slow** — choose the **Performance** or **Balanced** preset in **Settings →
  Graphics & Performance** (or lower **Render scale**, turn shadows off, disable post-processing /
  procedural detail or lower **Default MSAA**), close extra orthographic views, and check the
  draw-call / triangle numbers in the render stats overlay.

## Next steps

- [CameraBridge API reference](camerabridge-api.md) — endpoints, CLI flags, dataset schemas.
- [Accessibility](accessibility.md) — shortcuts, screen-reader names and contrast notes.
- [CONTRIBUTING.md](../CONTRIBUTING.md) — pick a `good first issue` and open your first pull request.
