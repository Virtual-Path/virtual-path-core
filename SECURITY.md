# Security Policy

## Supported Versions

| Version | Supported |
| --- | --- |
| 0.2.x | ✅ Active development |
| < 0.2 | ❌ No longer supported |

Only the latest release on the `master` branch receives fixes.

## Reporting a Vulnerability

**Please do not report security vulnerabilities through public GitHub issues, discussions or pull requests.**

1. Use GitHub's private vulnerability reporting on this repository:
   **Security → Report a vulnerability** (Private vulnerability reporting is enabled for this repository), or open the [advisories page](https://github.com/Virtual-Path/virtual-path-core/security/advisories/new).
2. Include as much of the following as possible:
   - a description of the issue and its impact;
   - the affected component (editor, `VirtualPathCore.CameraBridge`, exporter/importer, …) and version (see **Help → About**);
   - reproduction steps, proof-of-concept files or sample `.vpproj` / `.gltf` / dataset inputs;
   - OS and runtime details.
3. Please allow the maintainers reasonable time to respond and remediate before any public disclosure. We aim to acknowledge reports within **5 working days**, provide a status update within **10 working days**, and coordinate a disclosure date (typically within **30–90 days**) depending on severity and upstream dependencies.

We welcome responsible disclosure and will credit reporters in the release notes unless you prefer to stay anonymous.

## Scope

In scope:

- **VirtualPathCore** desktop editor (`.vpproj` and glTF/GLB parsing, project loading, file pickers, update/UI logic);
- **VirtualPathCore.CameraBridge** (unauthenticated local HTTP server, MJPEG, PNG/JPEG/PLY encoders, CLI argument handling);
- **Exporters / importers** (`ProjectService`, `ModelImporterService`, `ModelExporterService`, `VisionDatasetExporter`) handling untrusted files.

Out of scope:

- vulnerabilities in third-party packages (please report them upstream — see `THIRD-PARTY-NOTICES.md`);
- issues requiring a compromised local machine, physical access or malicious local administrators;
- social engineering and denial-of-service against the local loopback server by an attacker who can already bind/connect locally.

## Security Notes

- Virtual Path Core stores **no credentials or secrets**. Preferences (`%APPDATA%\VirtualPathCore\settings.json`) contain only UI preferences, recent file paths and window geometry. Auto-save writes `autosave.vpproj` next to the settings file.
- The desktop application does not send telemetry. Opening **Help → About → GitHub / Documentation** launches the system browser only on explicit user action.
- `VirtualPathCore.CameraBridge --serve` binds to **127.0.0.1** only and has no authentication by design; do not expose it to untrusted networks.
- Project files (`.vpproj`), glTF/GLB models and picker-selected paths are treated as untrusted input. If you find a crash, out-of-bounds access, path traversal or memory-safety issue while parsing them, it is in scope.
- Releases are built from source in public CI (`.github/workflows/ci.yml`).
