# Changelog

All notable changes to **Virtual Path Core** are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

### Added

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

[Unreleased]: https://github.com/Virtual-Path/virtual-path-core/compare/v0.2.0...HEAD
[0.2.0]: https://github.com/Virtual-Path/virtual-path-core/releases/tag/v0.2.0
