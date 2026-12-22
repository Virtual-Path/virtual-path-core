# Changelog

All notable changes to **Virtual Path Core** are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

### Added

- **Industrial scene preset animations**: every generated industrial scene now ships with a seamless looping keyframe animation on the editor timeline and plays it automatically in CameraBridge `--serve --scene <name>` (ready for `virtual-path-vision`):
  - Inspection Line — workpieces ride the conveyor with wrap-around while the robot arm sweeps;
  - Bin Picking — the robot arm sweeps while a bin part lifts out, spins 360° and settles back;
  - Palletizing — infeed cartons advance along the roller conveyor while the robot arm sweeps;
  - Assembly — the plate / bracket / boss assembly lifts and seats while both toggle-clamp handles open and close;
  - Measurement — the dial-indicator needle sweeps and the slotted gauge block turns back and forth;
  - Surface Defect — the inspection light bar scans back and forth over the test plate.
  - `IndustrialSceneOptions.IncludeAnimation` (default `true`) controls the preset, keyframes persist in `.vpproj`, the Industrial Scene dialog shows an animation hint, and children of animated objects stay out of static mesh batches so they follow their parents during playback. Test suite updated (284 tests).

### Changed

- **Repository cleanup & open-source compliance**:
  - Rewrote `THIRD-PARTY-NOTICES.md` with the complete runtime / build / test dependency graph (including transitive Avalonia, SkiaSharp, HarfBuzzSharp, System.* and xunit packages), corrected licenses (ANGLE / Skia BSD-3-Clause, GLFW Zlib, Inter SIL OFL 1.1, xunit Apache-2.0, remaining packages MIT) and embedded the full MIT, Apache-2.0, SIL OFL 1.1, BSD-3-Clause and Zlib license texts; the file is already copied into every release package and the Windows installer.
  - Documented asset provenance: `VirtualPathCore/Resources/Models/README.md` records the MIT-licensed `Sphere.glb` test fixture, and `docs/brand/README.md` adds a license note for the original Sigilgen brand assets and outlined fonts.
  - Refreshed outdated documentation / metadata: `CONTRIBUTING.md` and README test counts (269), `SECURITY.md` supported versions (0.5.x), `packaging/README.md` version examples and shader list, `docs/first-scene.md` Add → Parametric primitives path, bug-report version placeholder, macOS signing default tag and README shader lists.
  - Removed duplicate `.idea/` and `*.userprefs` entries from `.gitignore`; removed stale duplicate README / CONTRIBUTING copies from the parent workspace folder and local ignored IDE caches from the repository root.
- **Repository layout**: flattened the repository so the solution, projects, `docs/`, `packaging/` and `.github/` live directly at the repository root (the `VirtualPath-EngineClient/` wrapper folder was removed); README (EN / zh-CN), `CONTRIBUTING.md` and the project-structure trees now reference root-relative paths.

## [0.5.1] - 2026-12-22

### Fixed

- **Scene tree eye toggles** — tree rows now reserve space on the right for the overlay vertical scrollbar (`Margin="2,0,16,0"`), so the visibility eye icon is no longer covered or clipped when the scrollbar expands on hover or while scrolling.
- **Empty status-bar chip** — the centre status message pill is hidden when `CameraInfo` is empty (`HasCameraInfo` binding), removing the stray grey rounded rectangle at the bottom centre of the window.

## [0.5.0] - 2026-12-22

### Added

- **Graphics quality settings** — Settings was redesigned into grouped cards (Appearance, Graphics & Performance, Scene & Workspace, Storage) and can now tune rendering live:
  - **Quality presets** — **Performance** (65% render scale, MSAA 1, shadows off, post-processing off, procedural detail off), **Balanced** (75%, MSAA 2, Low 512 px shadows, post + detail on), **High** (100%, MSAA 4, Medium 1024 px shadows, post + detail on) and **Ultra** (100%, MSAA 8, High 2048 px shadows, post + detail on); changing any individual option switches the preset to **Custom**. Defaults match the previous High-quality pipeline.
  - **Render scale** — 50% / 65% / 75% / 100% / 150% internal 3D render resolution with a full-size presentation composite; `IRenderSurface.RenderTargetWidth/Height` keep camera aspect, picking, overlays, depth / RGB capture and post-processing aligned with the scaled scene target.
  - **Shadow quality** — Off / Low (512 px) / Medium (1024 px) / High (2048 px); the shadow map is recreated lazily when the size changes and the shadow pass is skipped entirely when off.
  - **Post-processing toggle** — bloom + vignette presentation pass can be disabled (the clean scene FBO is blitted directly to the window with linear scaling when render scale differs).
  - **Procedural surface detail toggle** — disables world-space micro-detail (brushed metal, floor joints, cardboard, wood, etc.) for lower-end GPUs while keeping the PBR lighting model.
  - Settings persist in `%APPDATA%\VirtualPathCore\settings.json` (`RenderScale`, `ShadowQuality`, `PostProcessing`, `ProceduralDetail`, `GraphicsPreset`), apply immediately from the view model to `SceneService.RenderQuality` and the desktop renderer, and reset cleanly with **Reset Defaults**.
- **Workspace & UI refresh**:
  - **Collapsible compact toolbar** — history and gizmo tools became icon-only with tooltips, primitives / parametric bodies / lights / parts are grouped into a single **Add** flyout, and secondary tools (Node Graph, Virtual Camera, Measure, Dimensions, Section plane, interference check, Export Vision) moved into a **Tools** flyout; the chevron at the right collapses / expands the toolbar.
  - **Sidebar sections & Quick Tools** — the scene panel is split into collapsible **Scene** (search + hierarchy) and **Quick Tools** sections (Industrial Scene, Node Graph, Virtual Camera, Measure, Dimensions, Export Vision), each with a chevron toggle, while **Duplicate / Delete** stay pinned at the bottom.
  - **Consolidated menus** — **File → Export** submenu, **Scene → Add / Inspect** submenus, new **View** menu (Show grid, Show render stats, Toggle toolbar), new **Tools** menu (Node Graph, Virtual Camera, Industrial Scene, Export Vision), and **Window** toggles for Scene / Inspector / Toolbar; **Edit** gained Duplicate / Delete.
  - Localisation updated (EN + 简体中文: 663 keys each, parity verified); new `side-action` button/toggle styles for sidebar quick tools.
- Covered by new `GraphicsQuality` / `RenderQualityState` tests (preset mapping, Custom detection, shadow sizes, render-scale clamp, settings defaults) — 269 tests total. App version bumped to **0.5.0**.

## [0.4.0] - 2026-12-22

### Added

- **Realistic rendering pipeline** — the viewport now draws industrial scenes with a physically based, shadowed, linear lighting model instead of flat per-pixel shading:
  - **Cook-Torrance PBR** — `PBR.frag` rewritten around GGX normal distribution, Smith geometry and Schlick Fresnel for the directional key light and up to four point lights; albedo inputs (palette, colour pickers, textures) are linearised from sRGB, lit in linear space and tone-mapped with **ACES filmic** plus a subtle saturation / contrast grade before sRGB output.
  - **Directional shadow mapping** — new `Shadow.vert` / `Shadow.frag` pass renders a 1024² packed-depth (RGBA8) shadow map fitted to the scene bounds (`ShadowMapMath`), sampled with 3×3 PCF, normal offset and slope bias; all batched static geometry and dynamic objects cast shadows, and the existing section-plane clipping is preserved in the main pass.
  - **Analytic factory environment** — hemisphere diffuse irradiance plus roughness-aware specular reflections with overhead strip lights, front-wall windows and a warm side window, Fresnel roughness and an environment BRDF approximation; gives metals and glossy painted surfaces real reflections without an HDRI dependency.
  - **Procedural world-space surface detail** — new `SurfaceDetail` styles evaluated in the shader with triplanar axis selection and normal perturbation: brushed metal streaks, painted-metal orange peel, concrete / plaster mottling, cardboard fibres, wood grain, rubber grain, emissive screen scanlines, epoxy floor mottling / scuffs / expansion joints and window-glass daylight gradient / clouds. `Material.Detail` and `DetailScale` are included in mesh batching keys and persisted in `.vpproj`.
  - **Emissive materials & palette rebalance** — the industrial generator palette was moved to a metallic-roughness workflow (steels / aluminium / brass 0.86–0.98 metallic, painted metals low metallic with clearcoat-like highlights, floor as semi-gloss epoxy) and emissive lamps, beacons, HMI screens and window glass are wired through the shader.
  - **Factory lighting rigs** — every generated industrial scene now sets a shadow-casting warm key light, cool and warm front fill point lights and ambient intensity scaled to its stage bounds (close-up scenes get brighter fill and a softer key). The rig is stored in `LightingData`, persisted in `.vpproj` (`ProjectLightingData`) and restored across undo / redo, clear and graph bake (`ReplaceSceneCommand` lighting snapshots); `SceneService.Clear()` resets lighting to defaults.
  - **Presentation post-processing** — desktop `Renderer` adds a half-resolution bright-pass + separable Gaussian **bloom** and a gentle **vignette** when blitting the resolved scene to the window framebuffer (`Post.vert` / `Post.frag`); the scene FBO stays clean so depth maps, RGB captures, intrinsics and the headless CameraBridge remain untouched.
  - Covered by new `RenderPipelineTests` (shadow-map bounds and light-matrix fit, batching by detail / emissive, material clone, material and lighting project round-trips, undo / redo lighting snapshots, generator lighting / material / emissive checks for all six scenes, shader contracts) — 266 tests total. App version bumped to **0.4.0**.

## [0.3.0] - 2026-12-22

### Added

- **CAD second tier** — inspection, assembly and camera calibration tools:
  - **Live section plane** — `SectionPlaneState` drives new `ClipEnabled` / `ClipPlane` uniforms in the PBR fragment shader so geometry on one side of an axis-aligned plane is discarded live in the viewport (including quad views). Controls live in the Inspector **Arrange** tab: enable, axis X / Y / Z, offset in the active unit, **Flip**; an orange grid marks the cutting plane (`SimpleDrawingService.DrawSectionPlane`).
  - **Dimension overlay** — toolbar **Dimensions** toggle (and **Show dimensions** in Arrange) draws colour-coded width / height / depth lines around the selected object via `DimensionGeometry` plus projected W / H / D labels in the viewport (red X, green Y, cyan Z), formatted in the active unit.
  - **Interference check** — `InterferenceChecker` compares world-space AABBs of every active mesh (including children of assemblies, ignoring lights and hidden objects), reporting overlapping pairs sorted by penetration depth (overlap X / Y / Z) and near contacts within a clearance threshold; the Arrange card shows the summary and a scrollable result list (red for overlaps, yellow for near gaps).
  - **Lens & sensor parametrisation** — Virtual Camera window gains a **Lens & Sensor** card: focal length (1–500 mm), sensor presets 1/2.8″, 1/1.8″, 2/3″ and 1″ (`LensSpec`, `LensPresets`), live HFOV / VFOV / DFOV read-out, and **Apply to viewport** which sets the camera vertical FOV (clamped to 20°–90°), updates the intrinsics preview and persists focal length + sensor in settings.
  - **Parts library** — `PartsLibrary` with eight procedural, floor-resting industrial assemblies (Pallet, Carton, Bolt, Flange, Bracket, Sensor Post, Gear, Roller) inserted from the new **Parts** toolbar menu or **Scene → Parts Library** as undoable steps with unique names; assemblies expand in the scene tree and Carton stays parametric.
  - **BOM export** — **File → Export BOM (CSV)…** (`BomExporter`) writes UTF-8-with-BOM CSV with one row per active mesh: hierarchical name (`Pallet/Runner`), kind, world-space length / height / depth in millimetres, world position, material, metallic, roughness and parametric parameters.
  - Covered by new `CadInspectionTests` + `SettingsTests` (section clip-vector math for all axes and flip, interference overlaps / near gaps / children / hidden / light filtering / result cap, dimension geometry, lens FOV formulas, clamp and sensor presets, all eight parts resting on the floor, BOM rows / hierarchy / CSV escaping / UTF-8 BOM) — 249 tests total. App version bumped to **0.3.0**.
- **Node graph Phase 3** — presets, canvas productivity and extra geometry nodes:
  - **Built-in industrial presets** (Scene Graph → **Presets**): Inspection Line (conveyor + 6 workpieces), Pallet Stack (3 × 2 × 3 cartons), Flange with Bolt Circle (flange + 8 bolts), Surface Scatter Plate (14 chips on a plate), Helical Steps (18 steps on a two-turn helix) — each loads as an undoable graph edit, auto-bakes and frames the view.
  - **New geometry nodes**: **Mirror** (mirrors items across X/Y/Z planes with flipped mesh winding, positions and rotations), **Path Array** (line or helix placement with count, start/end, radius, turns, rise, start angle), **Instance** (replaces marker transforms with prototype copies), **Surface Scatter** (seeded, area-weighted scattering over input mesh surfaces with min-normal-Y filter, normal alignment, offset and scale jitter) — 19 scene nodes in total.
  - **Canvas productivity**: multi-selection (`Ctrl`+click, marquee drag on empty space), dragging moves the whole selection, `Ctrl+C` / `Ctrl+V` / `Ctrl+D` copy / paste / duplicate with internal connections, `Ctrl+A` select all, `Esc` clears, right-click context menu (copy / paste / duplicate / delete / select all / group / ungroup / fit view), and **group frames** (`Ctrl+G` groups selected nodes into a titled frame that moves its contained nodes; rename via the inspector, `Ctrl+Shift+G` or the inspector button ungroups). Panning moved to right-drag / middle-drag; all new UI strings are localised (EN + 简体中文).
  - Covered by extended `GraphTests` (mirror winding, path array line/helix, instance, surface scatter determinism and tilted-normal alignment, preset evaluation counts and floor clearance, group frame cloning) — 230 tests total.
- **Node graph & visual programming** — two node editors in a new **Node Graph** window (custom-drawn `NodeGraphControl`, no external dependency), persisted in `.vpproj` (`SceneGraph`, `LogicGraph`):
  - **Scene Graph** — procedural scene building with 15 node types (Box / Cylinder / Tube / Prism / Cube / Sphere, Transform, Linear Array, Circular Array, Align, Drop to Floor, seeded Scatter, Material, Group, Scene Output). Pull-based `SceneGraphEvaluator` with cycle / unknown-node error reporting; **Auto-bake** re-bakes the scene on every graph edit (merged into the same undo step), **Bake to Scene** applies it as an undoable scene replacement.
  - **Logic Graph** — event/flow visual scripting with 13 node types (On Start / On Tick / On Time events; Move, Rotate, Scale Tween, Set Visible, Set Color actions; If, Sequence flow; Number, Compare, Random data) and a deterministic `VisualScriptRuntime` (eased tweens, one-shot timers, seeded per-tick random, pause, reset-on-stop restoring the scene). Play / Pause / Stop in the toolbar or the node window run the script; target objects are picked from the scene and kept unbatched while affected.
  - Canvas interactions: pan (drag empty / right-drag), zoom (wheel), node dragging with grid snap, port-to-port wire dragging with type checks (Item → Items coercion) and cycle prevention, selection, Delete, Ctrl+Z / Ctrl+Y, Fit View, searchable palette, Add Node menu and a schema-driven parameter inspector built from the reusable `SliderField` / `NumericBox` controls. Node titles, descriptions, ports, parameters and enum options are localised (EN + 简体中文).
  - Covered by `GraphTests` (scene evaluation, arrays / align / scatter determinism, error handling, runtime events / tweens / data flow / reset, project round-trip, registry validation) — 220 tests total.
- **CAD toolkit** — first-tier CAD features for industrial vision scenes:
  - **Millimetre / metre units** — `UnitService` + **Settings → Length unit** (mm default); inspector position inputs/sliders, bounding-box size read-out, measurement labels, array spacing and parametric-dimension fields all follow the active unit and convert live when switched.
  - **Bounding-box size & placement** — inspector **Size** card (world-space X × Y × Z) with one-click **Drop to Floor** (lowest point to Y = 0, works for rotated objects and children) and **Center XZ**; both undoable.
  - **Measure tool (`M`)** — two-click distance measurement in the viewport with pixel-radius snapping to **vertices, edge midpoints, face centres** (hidden back-side features rejected) and the **ground plane**; live preview line/markers and distance label drawn as an overlay, measurement list in the inspector, `Esc` cancels the pending point, measurements persist in `.vpproj`.
  - **Parametric primitives** — `ParametricPrimitive` (box, cylinder, tube, prism) added from the Add menus; editing dimensions, bevel, wall thickness or segment/side count **regenerates the mesh** (no non-uniform scale hacks), GPU buffers are replaced on the render thread, edits are undoable and parameters persist in `.vpproj` (deep-cloned on duplicate).
  - **Align, distribute & arrays** — multi-selection (scene tree or `Ctrl`+click in the viewport) can align min/centre/max on X, Y and Z, distribute gaps evenly along X/Y/Z, and create **linear** (count + spacing X/Y/Z) or **circular** (count + sweep + world axis) arrays, each as a single undo step.
  - **STL / OBJ / MTL import & export** — `MeshFileService` reads binary and ASCII STL and OBJ (quads/n-gons, negative indices, `vt`/`vn`, `mtllib` + `Kd` colours, multiple objects/materials) and writes binary STL and OBJ + MTL with world transforms baked; STL/OBJ coordinates use millimetres (auto-scaled to metres on import); drag-and-drop and **File → Import Model / Export STL / Export OBJ** wired up.
  - Covered by `CadToolsTests`, `MeasurementTests` and `MeshFileTests` (192 tests total).
- **Unit tests for `MeshBuilder` primitives** — beveled-box winding and shared positions, lathe cylinder / hollow-tube cap and wall normals, tube-path walls with optional end caps, prism caps and deterministic builds (67 tests total), contributed by [@rajvveer](https://github.com/rajvveer) in #14 / #19.
- `CONTRIBUTORS.md`, a README **Contributors** section and a **Contributors** link in the About window, crediting everyone whose contributions are merged.
- **Settings: Default camera FOV** (20°–90°, default 45°) — persisted to `settings.json`, applied immediately and used when the viewport camera is created (#15).
- **Editor polish** — `Ctrl+Shift+Z` as an alternative Redo shortcut (#11); localized tooltip and accessible name on the scene-tree visibility toggle (#12); `Esc` clears the scene-tree search filter (#13); quad-view close buttons now use the stroked `LineIcon` set with localized tooltip and accessible name (#17).
- **Gizmo refinement** — translate plane handles (XY / XZ / YZ), snapping to 0.25 units · 15° · 0.1 via the new **Snap** toolbar toggle or by holding `Ctrl` while dragging, **World / Local** gizmo orientation toggle (`X`), local-space rotation and scale axes, and always-on-top gizmo rendering so handles stay visible over the selected mesh. Drag math lives in the unit-tested `GizmoMath` helper (95 tests total).
- **Docs & tutorials** — new [docs/first-scene.md](docs/first-scene.md) walkthrough (install, generate an industrial scene, gizmo snapping, materials, timeline keyframes/easing, settings, virtual camera, exports, troubleshooting) and [docs/camerabridge-api.md](docs/camerabridge-api.md) reference (CLI flags, HTTP endpoints, intrinsics JSON schema, Vision dataset file formats, cross-platform notes); refreshed `docs/demo/demo.gif` showing the generator, gizmo plane handles / World–Local / Snap and the three-lane timeline; README (EN + 简体中文) demo captions and documentation tables updated.
- **Accessibility pass** — keyboard `:focus-visible` rings (`FocusRingBrush`) on buttons, toggles, combo boxes, check boxes, sliders and tree/list items; all 24 icon-only buttons audited for localized `AutomationProperties.Name` + tooltips; WCAG 2.1 AA palette audit in both themes (darker Light-theme accents and tertiary text, lighter Dark-theme tertiary text and accents, dedicated `AccentButtonBrush` / `DangerButtonBrush` so white labels on filled buttons reach ≥ 4.5:1). `ThemeContrastTests` parses both theme dictionaries and asserts text ≥ 4.5:1 on seven surfaces, accents ≥ 4.5:1, white-on-button ≥ 4.5:1 and focus ring ≥ 3:1 (146 tests total). Added `docs/accessibility.md` and README Accessibility sections (EN + 简体中文).
- **Static mesh batching** — `MeshBatcher` merges active, untextured objects that share the same Albedo / Metallic / Roughness into world-space `MeshBatch` meshes (vertices transformed with their normal matrix, indices re-based) so `SimpleDrawingService` draws one call per material instead of one per object; textured, material-less, selected and animated objects stay unbatched and batches rebuild on scene / selection / animation changes. Covered by `MeshBatcherTests` (135 tests total).
- **Packaging** — release workflow now also publishes a Linux **AppImage** (`VirtualPathCore-<version>-linux-x64.AppImage`, assembled from an AppDir with `appimagetool`) and an optional Windows **installer** (`VirtualPathCore-<version>-win-x64-setup.exe`, Inno Setup script `packaging/windows/VirtualPathCore.iss`); `SHA256SUMS.txt` covers every asset. Added an opt-in **Sign & notarize macOS** workflow (`sign-macos.yml` + `packaging/macos/sign-and-notarize.sh` + `entitlements.plist`) that builds natively on macOS, signs with the hardened runtime, notarizes with `notarytool` and staples the ticket when the documented Apple secrets are configured. README gained a **Download** table (EN + 简体中文) with all release assets, and `packaging/README.md` documents AppImage/installer/signing steps (#16).
- **Cross-platform CameraBridge** — removed the Windows-only `System.Drawing.Common` dependency: JPEG frames are produced by a new managed baseline `JpegEncoder` (`VirtualPathCore/Services/ImageEncoding.cs`, 4:4:4, quality 1–100) and PNG snapshots use the managed `Png16Writer.EncodeRgb`; `GlfwNative` resolves `glfw3.dll` / `libglfw.so.3` / `libglfw.3.dylib` per platform from the package runtimes and only falls back to `opengl32.dll` on Windows; the project is now RID-agnostic (no hardcoded `win-x64`). New `camera-bridge-linux` CI job runs the headless Vision export and MJPEG/depth/intrinsics endpoints on Ubuntu under Xvfb + Mesa llvmpipe. Covered by `ImageEncodingTests` (129 tests total).
- **Render stats overlay** — viewport overlay (below the Perspective badge) showing FPS / frame time while rendering (or `Idle` when the on-demand renderer is idle), draw calls for the last frame, visible / total object count, triangles and vertices. Backed by `SceneStatistics` / `RenderStatsFormatter` and per-frame draw-call counting in `SimpleDrawingService`; toggleable from **Settings → Show render stats overlay** (persisted, default on). Covered by `SceneStatisticsTests` (117 tests total).
- **Timeline depth** — per-property tracks (Position / Rotation / Scale lanes) with per-channel key buttons; **draggable keyframes** (0.1 s snapping, dropping onto another keyframe merges channels); magnetic **playhead snapping** to nearby keyframes; per-keyframe **easing** (Linear, Ease In, Ease Out, Ease In-Out, Step) selectable in the keyframe list; `ProjectKeyframeData` now stores `Channels` and `Easing` (legacy projects without those fields load as all-channel Linear keyframes). Covered by `AnimationServiceTests` (112 tests total).
- README hero rebuilt around a live demo GIF (`docs/demo/demo.gif`), a one-sentence pitch and Download buttons; pinned roadmap issue (#18), seven `good first issue` tasks, GitHub About homepage link and a 1280×640 social preview image (`docs/social/social-preview.png`).
- Cross-platform release packaging (Release packages workflow): Windows x64 portable zip, Linux x64 tar.gz with .desktop launcher, macOS x64 / arm64 .app bundles packaged as DMG, plus SHA256SUMS.txt.

### Changed

- **Client layout optimisation** — the main toolbar is reorganised into a single compact row (view toggles became icon-only, the duplicate animation slider and Export Vision button moved out; Export Vision stays in the File menu / quick start), the Scene / Inspector pane toggles and Settings gear moved into the title bar, and the Inspector is split into **Object / Look / Arrange** tabs (auto-switching to Look for lights and to Arrange while measuring) with the measurement list grouped with align / arrays.
- **Reusable UI components** — new `SliderField` control (label + optional slider + `NumericBox` kept in sync through one two-way `Value`; X/Y/Z accent label tones, numeric-only mode, optional separate numeric bounds) now backs all 33 inspector rows in `MainWindow.axaml` (transform, rotation, scale, material, albedo, light and parametric parameter rows), and the duplicated custom title bars of the Settings, Virtual Camera, Industrial Scene and About dialogs were replaced by a shared `DialogTitleBar` component (logo badge, centred title, close button, drag-to-move). `NumericBox` now refreshes its text when `Format`/`Suffix` changes; `MainWindow.axaml` shrank by roughly 500 lines.
- **Repository cleanup** — removed the legacy CameraBridge self-check / diagnostic programs (`VirtualPathCore.CameraBridge/Diagnostics/` and the `RunSpike` pipeline in `Program.cs`; running without `--serve` / `--export-vision` now prints usage and `--help` exits 0), the duplicated CameraBridge copy of `DepthSnapshot` / `Png16Writer` (CameraBridge now reuses the public `VirtualPathCore.Services` implementations), unused `Canvas` shaders and `MeshFactory.GetCanvas`, the unused `ViewportCameraType` enum and `FreeFlyCameraController`, unused helper APIs (`MathHelper` trimmed from 107 to 6 used members, unused `MathExtensions` methods), legacy ECS stubs in `SceneObject` / `Transform`, and unused members in `DialogService`, `IndustrialSceneGenerator`, `ModelImporterService`, `VisionDatasetExporter`, `MainWindow` and `SettingsWindow`.
- Dependency refresh from Dependabot: `Avalonia` 11.3.24, `CommunityToolkit.Mvvm` 8.4.2, `StbImageSharp` 2.30.16, `Silk.NET.GLFW` / `Silk.NET.OpenGLES` 2.23.0, `System.Text.Json` 9.0.23, `System.Drawing.Common` 8.0.34, test stack `xunit` 2.9.3, `xunit.runner.visualstudio` 4.0.2, `Microsoft.NET.Test.Sdk` 18.13.0 and `coverlet.collector` 10.1.1; CI and release workflow actions `actions/checkout` v7, `actions/setup-dotnet` v6, `actions/cache` v6, `actions/upload-artifact` v7 and `actions/download-artifact` v8. Dependabot ignores semver-major `System.Text.Json` and `System.Drawing.Common` bumps to stay on the net8.0-servicing lines.
- **Avalonia 12 migration (#20)** — upgraded Avalonia (and Desktop / Themes.Fluent / Fonts.Inter) from 11.3.24 to **12.2.2** and raised the pinned .NET SDK in `global.json` to **11.0.101** (Avalonia 12 source generators require the Roslyn 4.14+ compiler); CI and release workflows install SDK 11.0.x alongside the .NET 8 runtime the projects still target. Migrated the breaking APIs: `WindowDecorations` (`BorderOnly` / `None`) replaces `ExtendClientAreaChromeHints` / `SystemDecorations`, `TopLevel.GetTopLevel(this).RenderScaling` replaces `Visual.RenderScaling`, clipboard copy uses the `Avalonia.Input.Platform` `SetTextAsync` extension, drag start passes the originating `PointerPressedEventArgs`, `TextBox.PlaceholderText` replaces `Watermark`, tree-item style setters use `ReflectionBinding`, and the `Avalonia.Diagnostics` package plus the `Tmds.DBus.Protocol` pin were removed (Avalonia 12 resolves 0.94.1 itself). Also fixed the inspector texture-picker buttons (`SelectAlbedoMapCommand` / `SelectNormalMapCommand`) that were bound on the wrong view model.

### Fixed

- **Viewport mouse input** — the OpenGL viewport (`Renderer`) now implements `ICustomHitTest` so it is hit-testable under Avalonia 12 (which only hit-tests controls that draw geometry themselves or opt in). Previously pointer events fell through to the surrounding border, so orbit dragging, wheel zoom, hover highlighting, viewport picking and gizmo dragging did not respond to the mouse. Covered by `RendererInputTests`.
- Test isolation: xUnit test classes now run sequentially (`VirtualPathCore.Tests/AssemblyInfo.cs`). Editor, picking and procedural scene tests share `UndoRedoManager.Instance` and its `RecordingEnabled` switch, so parallel classes could record onto another test's undo stack and make `EditorRegressionTests.TransformAndMaterialChanges_ShouldBeUndoable` fail intermittently in Release CI.

## [0.2.0] - 2026-12-18

First public release of the Apple-inspired editor, procedural industrial scenes and virtual camera toolkit.

### Added

- **3D viewport interaction** — CPU ray-triangle picking (`PickingService`), hover outline, blue selection bounding box, double-click to frame and interactive Move / Rotate / Scale gizmo dragging (`1` / `2` / `3` mode shortcuts).
- **Procedural industrial scene generator** — six detailed scene types (Inspection Line, Bin Picking, Palletizing, Assembly, Measurement, Surface Defect) built with chamfered boxes, revolved profiles, tubes, tori and prisms via `MeshBuilder`; includes articulated robot arms, vision gantries with ring lights, control cabinets, stack lights, safety fences, ribbed steel bins, slatted pallets with taped cartons, machined parts, granite surface plate, V-block and dial indicator.
- **Virtual camera** — in-app *Virtual Camera* window and headless `VirtualPathCore.CameraBridge` serving `/cam1` (MJPEG), `/cam1/depth` (16-bit PNG, mm), `/cam1/rgb` (JPEG) and `/cam1/intrinsics` (JSON), plus `--scene`, `--seed`, `--workpieces`, `--no-defects` and batch `--export-vision --variants N`.
- **Vision dataset export** — `depth.png`, `rgb.png`, `intrinsics.json`, `instances.json`, `manifest.json` and coloured `pointcloud.ply` for `virtual-path-vision`.
- **Bilingual UI** — runtime **English (default) / 简体中文** switching backed by merged Avalonia resource dictionaries (`Strings.en.axaml`, `Strings.zh-CN.axaml`).
- **Apple-inspired design system** — neutral graphite **Dark / Light / Follow System** themes switched at runtime (`ThemeService`), SF Symbols-style stroked vector icons (`LineIcon` + `Icons.axaml`), grouped toolbar segments, custom app-drawn title bars, dialogs, alert sheets and a redesigned splash screen.
- **Settings window** — appearance, language, default MSAA, grid-on-startup, auto-save interval, reset defaults, and window-layout memory with **Window → Reset Window Layout**.
- **Inspector editing** — editable numeric fields beside every slider, per-section reset buttons, RGB swatch + hex readout, material presets and texture clear buttons.
- **Scene tree** — multi-select (Ctrl+click), right-click context menu (rename, focus, duplicate, show/hide, move to root, delete), drag-and-drop reparenting, search clear / no-results state and eye visibility toggles.
- **Timeline dock** — scrubbable ruler, playhead, keyframe markers, per-object keyframe list (jump / delete) and live playback sync with `AnimationService.Seek` / keyframe removal.
- **Recent projects, auto-save & drag-and-drop** — recent project list in the empty inspector, auto-save to `%APPDATA%\VirtualPathCore\autosave.vpproj`, drop `.vpproj` / `.gltf` / `.glb` onto the window.
- **About window** — logo, assembly version, feature chips, GitHub / documentation links; splash version now reads the assembly version.
- **Project documentation** — bilingual `README.md` / `README.zh-CN.md`, brand guide and screenshots under `docs/`, plus `CONTRIBUTING.md`, `CODE_OF_CONDUCT.md`, `SECURITY.md`, `CHANGELOG.md`, `THIRD-PARTY-NOTICES.md`, issue/PR templates and Dependabot.

### Changed

- Rebuilt the editor layout as a responsive three-pane workspace with a wrapping grouped toolbar and compact-window behaviour.
- Virtual camera and industrial scene dialogs now share the centered-title dialog frame, grouped cards and primary/secondary footer actions.
- Generating or clearing a scene is recorded as a single undoable `ReplaceSceneCommand`.
- Replaced the default message box with custom app-drawn alert sheets and fade-in dialog motion.

### Fixed

- Title bar logo and window controls are inset when maximized so they are no longer clipped by the invisible Windows resize border.
- Scene-tree clicks on the name field now select the row; selection survives timeline-dock layout changes.
- Virtual camera intrinsics and industrial scene camera presets are honoured by headless and desktop renderers alike.
- Upgraded `Tmds.DBus.Protocol` to 0.92.0 (known vulnerability fix); removed the unused `MessageBox.Avalonia` dependency.

## [0.1.0] - 2025-12-18

### Added

- Initial editor foundation: PBR OpenGL ES renderer, multi-viewport (Perspective + Top / Front / Right), primitive library, transform/material/light inspectors, glTF 2.0 import/export, `.vpproj` project persistence, animation keyframes and undo/redo.
- Headless `CameraBridge` MJPEG server with depth / RGB / intrinsics endpoints.
- Brand identity: terrain-triangle logo, wordmark, app icon and brand guide (`docs/brand/`).

[Unreleased]: https://github.com/Virtual-Path/virtual-path-core/compare/v0.5.1...HEAD
[0.5.1]: https://github.com/Virtual-Path/virtual-path-core/compare/v0.5.0...v0.5.1
[0.5.0]: https://github.com/Virtual-Path/virtual-path-core/compare/v0.4.0...v0.5.0
[0.4.0]: https://github.com/Virtual-Path/virtual-path-core/compare/v0.3.0...v0.4.0
[0.3.0]: https://github.com/Virtual-Path/virtual-path-core/compare/v0.2.0...v0.3.0
[0.2.0]: https://github.com/Virtual-Path/virtual-path-core/releases/tag/v0.2.0
