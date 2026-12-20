# Packaging Virtual Path Core

Release packages are built automatically by [`.github/workflows/release.yml`](../.github/workflows/release.yml)
on Windows and Linux runners (the macOS bundles are cross-published from Linux with the Avalonia / .NET
runtime packs) and uploaded to the matching GitHub Release together with `SHA256SUMS.txt`.

| Platform | Runtime identifier | Format | Contents |
| --- | --- | --- | --- |
| Windows x64 | `win-x64` | `.zip` | Single-file self-contained `VirtualPathCore.Desktop.exe`, `Resources/Shaders`, `LICENSE`, `THIRD-PARTY-NOTICES.md`, `README.md` |
| Linux x64 | `linux-x64` | `.tar.gz` | Single-file self-contained `VirtualPathCore.Desktop`, `Resources/Shaders`, `virtual-path-core.desktop`, `virtual-path-core.png`, docs |
| macOS Apple Silicon | `osx-arm64` | `.zip` | `Virtual Path Core.app` bundle (`Info.plist`, `AppIcon.icns`, all assemblies & native dylibs) — unzip and drag to Applications |
| macOS Intel | `osx-x64` | `.zip` | Same `.app` bundle built for Intel Macs |

## Triggering a release build

- **Tag push:** pushing a tag such as `v0.2.0` runs the workflow and creates/updates the release.
- **Manual:** Actions → **Release packages** → Run workflow, enter the existing tag (e.g. `v0.2.0`).
  Assets are uploaded with `gh release upload --clobber`, so rebuilding a tag replaces its assets.

## Local packaging

The desktop host uses standard .NET + Avalonia publish settings (`RuntimeIdentifiers` in
`VirtualPathCore.Desktop.csproj`): `win-x64`, `linux-x64`, `osx-x64`, `osx-arm64`, self-contained.

```bash
# Windows / Linux single-file package
dotnet publish VirtualPathCore.Desktop/VirtualPathCore.Desktop.csproj -c Release -r linux-x64 \
  --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true \
  -p:DebugType=none -p:DebugSymbols=false -o publish/linux-x64

# macOS app bundle (non-single-file for fast startup)
dotnet publish VirtualPathCore.Desktop/VirtualPathCore.Desktop.csproj -c Release -r osx-arm64 \
  --self-contained true -p:PublishSingleFile=false -p:DebugType=none -p:DebugSymbols=false \
  -o publish/osx-arm64
```

Keep the `Resources/Shaders` folder next to the executable (or in `Contents/MacOS/Resources/Shaders` inside
the `.app`) — the PBR, grid, gizmo and canvas shaders are loaded from `AppContext.BaseDirectory`.

macOS assets: `packaging/macos/Info.plist` is the bundle manifest (`__VERSION__` is substituted at package
time); `packaging/macos/make_icns.py` builds `AppIcon.icns` from `VirtualPathCore/Assets/AppIcon.png` using
Pillow so the bundle can be assembled on Linux.
Linux launcher: `packaging/linux/virtual-path-core.desktop`.

> CameraBridge is Windows-only (`System.Drawing.Common` + GLFW native host) and is intentionally not part
> of the cross-platform desktop release packages; build it separately on Windows with
> `dotnet publish VirtualPathCore.CameraBridge`.
