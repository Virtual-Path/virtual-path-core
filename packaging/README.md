# Packaging Virtual Path Core

Release packages are built automatically by [`.github/workflows/release.yml`](../.github/workflows/release.yml)
on Windows and Linux runners (the macOS bundles are cross-published from Linux with the Avalonia / .NET
runtime packs) and uploaded to the matching GitHub Release together with `SHA256SUMS.txt`.

| Platform | Runtime identifier | Format | Contents |
| --- | --- | --- | --- |
| Windows x64 | `win-x64` | `.zip` | Portable single-file self-contained `VirtualPathCore.Desktop.exe`, `Resources/Shaders`, `LICENSE`, `THIRD-PARTY-NOTICES.md`, `README.md` |
| Windows x64 | `win-x64` | `-setup.exe` | Optional Inno Setup installer (`packaging/windows/VirtualPathCore.iss`): Start-menu/desktop shortcuts, uninstaller, per-user install (`%LOCALAPPDATA%\Programs\VirtualPathCore`) while an older per-machine install defaults to Program Files |
| Linux x64 | `linux-x64` | `.tar.gz` | Single-file self-contained `VirtualPathCore.Desktop`, `Resources/Shaders`, `virtual-path-core.desktop`, `virtual-path-core.png`, docs |
| Linux x64 | `linux-x64` | `.AppImage` | Single-file portable AppImage assembled from an AppDir (`AppRun`, desktop entry, 256×256 icon) with `appimagetool` |
| macOS Apple Silicon | `osx-arm64` | `.zip` | `Virtual Path Core.app` bundle (`Info.plist`, `AppIcon.icns`, all assemblies & native dylibs) — unzip and drag to Applications |
| macOS Intel | `osx-x64` | `.zip` | Same `.app` bundle built for Intel Macs |

All assets are listed in `SHA256SUMS.txt` on the release page.

## Triggering a release build

- **Tag push:** pushing a tag such as `v0.5.1` runs the workflow and creates/updates the release.
- **Manual:** Actions → **Release packages** → Run workflow, enter the existing tag (e.g. `v0.5.1`).
  Assets are uploaded with `gh release upload --clobber`, so rebuilding a tag replaces its assets.

The workflow installs both the .NET 11 SDK (pinned in `global.json`; Avalonia 12 requires its Roslyn 4.14+
compiler) and the .NET 8 runtime used to run the `net8.0` projects.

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
the `.app`) — the PBR, grid, gizmo, shadow and post-processing shaders are loaded from `AppContext.BaseDirectory`.
`LICENSE`, `THIRD-PARTY-NOTICES.md` (which contains the full third-party license texts) and `README.md` are
copied into every release package by the workflow.

### Linux AppImage locally

```bash
v=0.5.1
appdir=dist/VirtualPathCore.AppDir
mkdir -p "$appdir/usr/bin" "$appdir/usr/share/applications" "$appdir/usr/share/icons/hicolor/256x256/apps"
cp -R publish/linux-x64/. "$appdir/usr/bin/"
cp VirtualPathCore/Assets/AppIcon.png "$appdir/virtual-path-core.png"
cp VirtualPathCore/Assets/AppIcon.png "$appdir/usr/share/icons/hicolor/256x256/apps/virtual-path-core.png"
cp packaging/linux/virtual-path-core.desktop "$appdir/" && cp packaging/linux/virtual-path-core.desktop "$appdir/usr/share/applications/"
printf '#!/bin/sh\nHERE="$(dirname "$(readlink -f "$0")")"\nexec "$HERE/usr/bin/VirtualPathCore.Desktop" "$@"\n' > "$appdir/AppRun"
chmod +x "$appdir/AppRun"
curl -fsSL -o /tmp/appimagetool https://github.com/AppImage/appimagetool/releases/download/continuous/appimagetool-x86_64.AppImage
chmod +x /tmp/appimagetool
ARCH=x86_64 /tmp/appimagetool --appimage-extract-and-run "$appdir" "dist/VirtualPathCore-$v-linux-x64.AppImage"
```

### Windows installer locally

Install [Inno Setup 6](https://jrsoftware.org/isinfo.php), publish `win-x64` into `publish/win-x64`, replace
`__VERSION__` in `packaging/windows/VirtualPathCore.iss` with the version string and compile:

```powershell
(Get-Content packaging/windows/VirtualPathCore.iss -Raw) -replace '__VERSION__', '0.5.1' |
  Set-Content packaging/windows/_generated.iss -Encoding ASCII
& "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe" packaging/windows/_generated.iss
Remove-Item packaging/windows/_generated.iss
```

## macOS bundle & code signing

macOS assets: `packaging/macos/Info.plist` is the bundle manifest (`__VERSION__` is substituted at package
time); `packaging/macos/make_icns.py` builds `AppIcon.icns` from `VirtualPathCore/Assets/AppIcon.png` using
Pillow so the bundle can be assembled on Linux.

The default **Release packages** workflow produces **unsigned** macOS bundles. To ship signed and notarized
builds, configure these repository secrets and run **Actions → Sign & notarize macOS**:

| Secret | Value |
| --- | --- |
| `MACOS_CERTIFICATE_P12` | Base64 of the *Developer ID Application* certificate exported as `.p12` (`base64 -i cert.p12`) |
| `MACOS_CERTIFICATE_PASSWORD` | Password used when exporting the `.p12` |
| `MACOS_SIGN_IDENTITY` | Exact identity name, e.g. `Developer ID Application: Your Name (TEAMID)` |
| `APPLE_ID` | Apple ID email for notarization |
| `APPLE_TEAM_ID` | 10-character Apple Developer Team ID |
| `APPLE_APP_SPECIFIC_PASSWORD` | App-specific password for `notarytool` |

[`.github/workflows/sign-macos.yml`](../.github/workflows/sign-macos.yml) builds both `.app` bundles natively
on a macOS runner, codesigns every Mach-O binary and the bundle with the hardened runtime and
`packaging/macos/entitlements.plist`, submits the archive to Apple's notary service, staples the ticket and
uploads the signed `VirtualPathCore-<version>-macos-<arch>.zip` assets to the release (clobbering the
unsigned ones). The same flow can be run locally with `packaging/macos/sign-and-notarize.sh`.

## CameraBridge

`VirtualPathCore.CameraBridge` is cross-platform (Windows, Linux, macOS): JPEG/PNG output is produced by the
managed encoders in `VirtualPathCore.Services` and the GLFW native library is resolved per platform. On
headless Linux servers run it under Xvfb with Mesa, e.g.
`xvfb-run -a dotnet run --project VirtualPathCore.CameraBridge -- --serve --port 8080`. It is distributed as
source/tool rather than inside the desktop release packages; build it with
`dotnet publish VirtualPathCore.CameraBridge -c Release -r linux-x64 --self-contained true` if needed.
