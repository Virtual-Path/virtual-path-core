# Contributing to Virtual Path Core

First of all — thank you for taking the time to contribute! 🎉

This document explains how to set up the project, our coding conventions and the pull-request
process. By participating you agree to follow our [Code of Conduct](CODE_OF_CONDUCT.md).

## Ways to contribute

- **Report bugs** using the [bug report form](https://github.com/Virtual-Path/virtual-path-core/issues/new?template=bug_report.yml).
- **Request features** using the [feature request form](https://github.com/Virtual-Path/virtual-path-core/issues/new?template=feature_request.yml).
- **Improve documentation** (README, README.zh-CN, docs, screenshots, XML comments).
- **Submit code** for bugs, editor UX, procedural scenes, exporters, performance or tests.
- **Report security issues privately** — please follow [SECURITY.md](SECURITY.md) instead of opening a public issue.

## Development setup

Requirements: [.NET 11 SDK](https://dotnet.microsoft.com/download/dotnet/11.0) (pinned in `global.json`; Avalonia 12 requires its Roslyn 4.14+ compiler) plus the [.NET 8 runtime](https://dotnet.microsoft.com/download/dotnet/8.0) since the projects target `net8.0`, a GPU with OpenGL ES 3.0 support, Windows for the desktop host, and (for headless CameraBridge on Linux) Xvfb + Mesa.

```bash
git clone https://github.com/Virtual-Path/virtual-path-core.git
cd virtual-path-core

dotnet restore VirtualPathCore.sln
dotnet build VirtualPathCore.sln
dotnet test  VirtualPathCore.sln            # 646 tests

# Desktop editor
dotnet run --project VirtualPathCore.Desktop

# Headless virtual camera
dotnet run --project VirtualPathCore.CameraBridge -- --serve --port 8080
```

The solution contains four projects:

| Project | Purpose |
| --- | --- |
| `VirtualPathCore` | Engine library: scene graph, OpenGL renderer, services, view models, Avalonia views |
| `VirtualPathCore.Desktop` | Desktop editor host |
| `VirtualPathCore.CameraBridge` | Headless virtual camera (MJPEG / depth / RGB / intrinsics) and batch Vision export |
| `VirtualPathCore.Tests` | xUnit regression tests |

The optional CAD sidecar (DXF / STEP / IFC → glTF + metadata) lives in `tools/cad-convert` and has its own pytest suite; install its venv and run it as described in [docs/cad-import.md](docs/cad-import.md). The Core tests do not require Python.

## Coding guidelines

- **Architecture** — keep MVVM separation: view models (`ViewModels/`) hold state and commands, services (`Services/`) hold engine/persistence logic, views (`Views/`) stay declarative. Use `CommunityToolkit.Mvvm` source generators (`[ObservableProperty]`, `[RelayCommand]`).
- **Graphics** — scene changes go through `SceneService`; invalidate with `RequestRender()`/`Invalidate()`; release GPU resources in `Dispose`/`Unload`. The engine uses row-vector matrix conventions — see comments in `Transform.cs`, `Camera.cs` and `SimpleDrawingService.cs`.
- **Localization** — never hardcode user-visible text in XAML or code-behind. Add every key to **both** `Resources/Localization/Strings.en.axaml` (default) and `Strings.zh-CN.axaml`, and reference it with `{DynamicResource Key}` or `LocalizationService.Instance["Key"]`.
- **Theming** — use brush resources from `Resources/Themes/DarkTheme.axaml` / `LightTheme.axaml` via `{DynamicResource ...Brush}` so Dark, Light and Follow System all work at runtime. Both theme dictionaries must expose the same keys. Icons use the stroked `helpers:LineIcon` control with geometry from `Resources/Themes/Icons.axaml`.
- **Scene generation** — procedural models are built with `Helpers/MeshBuilder.cs` (chamfered boxes, lathes, tubes, tori, prisms) rather than raw primitives; keep normals unit-length and winding outward-facing. New scene types should be covered in `VirtualPathCore.Tests/IndustrialSceneTests.cs`.
- **Tests** — add regression tests for engine, persistence, picking, animation and exporter changes. Keep tests fast and deterministic (no GPU or network required).
- **Dependencies & licensing** — new runtime or test packages must be added to [`THIRD-PARTY-NOTICES.md`](THIRD-PARTY-NOTICES.md) with their exact version and license (and a full license text if it is not already reproduced there). Do not add assets without a clear license/provenance note.
- **XAML** — follow the existing card/toolbar design system; prefer `Border.card`, `Border.toolgroup`, `Button.primary/secondary/ghost` and the spacing tokens already in use. UI strings must stay localizable.

## Pull requests

1. Fork the repository and branch from `master` (`feat/...`, `fix/...`, `docs/...`, `style/...`).
2. Keep changes focused; update documentation (`README.md`, `README.zh-CN.md`, `CHANGELOG.md`) when behaviour or UI changes.
3. Make sure the build is warning-free and all tests pass:
   ```bash
   dotnet build VirtualPathCore.sln -c Release
   dotnet test  VirtualPathCore.Tests/VirtualPathCore.Tests.csproj -c Release --no-build
   ```
4. For UI changes, attach **before/after screenshots** (Dark and Light, English or 简体中文) to the pull request.
5. Write a clear PR description: what changed, why, how it was tested, linked issues (`Closes #123`).
6. Be responsive to review comments; maintainers may squash-merge.

## Commit messages

Use short, imperative, conventional-style subjects:

```text
feat(editor): add snapping to the rotate gizmo
fix(camera): keep depth capture aligned after window resize
docs(readme): document the vision dataset layout
```

## Reporting good bugs

Please include: OS and .NET version, app version (Help → About), reproduction steps, expected vs actual behaviour, screenshots or a sample `.vpproj` / log snippet when possible.

## Recognition

Merged contributions are credited in [CONTRIBUTORS.md](CONTRIBUTORS.md) (with your GitHub avatar and a short note on what you worked on) and in the [CHANGELOG.md](CHANGELOG.md) entry for the release that ships them.

## License

By contributing, you agree that your contributions are licensed under the [MIT License](LICENSE).
