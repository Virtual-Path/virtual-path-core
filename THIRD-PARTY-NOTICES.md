# Third-Party Notices

Virtual Path Core is licensed under the [MIT License](LICENSE). It builds on the open-source
projects listed below. Their licenses apply to those components; please refer to each upstream
project for the full license text and copyright notices.

## Runtime dependencies

| Package | Version | License | Project |
| --- | --- | --- | --- |
| Avalonia | 12.2.2 | MIT | https://github.com/AvaloniaUI/Avalonia |
| Avalonia.Desktop | 12.2.2 | MIT | https://github.com/AvaloniaUI/Avalonia |
| Avalonia.Themes.Fluent | 12.2.2 | MIT | https://github.com/AvaloniaUI/Avalonia |
| Avalonia.Fonts.Inter | 12.2.2 | MIT | https://github.com/AvaloniaUI/Avalonia |
| Avalonia.FreeDesktop.AtSpi (transitive via Avalonia.Desktop) | 12.2.2 | MIT | https://github.com/AvaloniaUI/Avalonia |
| CommunityToolkit.Mvvm | 8.4.2 | MIT | https://github.com/CommunityToolkit/dotnet |
| Silk.NET.OpenGLES | 2.23.0 | MIT | https://github.com/dotnet/Silk.NET |
| Silk.NET.GLFW (CameraBridge) | 2.23.0 | MIT | https://github.com/dotnet/Silk.NET |
| Silk.NET.Maths / Silk.NET.Core (transitive) | 2.23.0 | MIT | https://github.com/dotnet/Silk.NET |
| Microsoft.Extensions.DependencyModel (transitive via Silk.NET.Core) | 9.0.9 | MIT | https://github.com/dotnet/runtime |
| Ultz.Native.GLFW (transitive via Silk.NET.GLFW) | 3.4.0 | MIT | https://github.com/Ultz/GLFW |
| StbImageSharp | 2.30.16 | MIT | https://github.com/StbSharp/StbImageSharp |
| System.Drawing.Common (CameraBridge) | 8.0.34 | MIT | https://github.com/dotnet/runtime |
| System.Text.Json | 9.0.23 | MIT | https://github.com/dotnet/runtime |
| Tmds.DBus.Protocol (transitive via Avalonia.FreeDesktop) | 0.94.1 | MIT | https://github.com/tmds/Tmds.DBus |
| SkiaSharp / HarfBuzzSharp / ANGLE (transitive via Avalonia) | 3.119.4 / 8.3.1.3 / 2.1.27548.20260419 | MIT | https://github.com/mono/SkiaSharp |

## Development & test dependencies

| Package | Version | License | Project |
| --- | --- | --- | --- |
| Microsoft.NET.Test.Sdk | 18.13.0 | MIT | https://github.com/microsoft/vstest |
| xunit | 2.9.3 | Apache-2.0 | https://github.com/xunit/xunit |
| xunit.runner.visualstudio | 4.0.2 | Apache-2.0 | https://github.com/xunit/visualstudio.xunit |
| coverlet.collector | 10.1.1 | MIT | https://github.com/coverlet-coverage/coverlet |

## Fonts & brand assets

- **Inter** font is distributed via the `Avalonia.Fonts.Inter` package (SIL Open Font License 1.1).
- The Virtual Path Core logo, wordmark, icon and brand assets under `docs/brand/` and
  `VirtualPathCore/Assets/` are original works generated with the project's Sigilgen tooling and are
  released under the same MIT License as the rest of the repository (see `docs/brand/README.md`).

If you believe a dependency or license notice is missing or inaccurate, please open an issue or
submit a pull request.
