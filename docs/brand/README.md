# Visual identity

Brand kit for Virtual Path Core. The emblem is the Virtual Path terrain triangle extruded into a
solid, with one contour level highlighted in path blue and a blue node marking the core. Every asset
is rendered through the Sigilgen MCP `render_scene` tool as an editable `.scene.json` document. Every
SVG is flat vector geometry and every PNG is a 1024 px preview.

## The mark

Virtual Path Vision maps terrain on a flat inverted triangle; Core gives that triangle volume. The
front face carries a topographic contour field over a single terrain peak, and the prism recedes up
and to the right. Contours that meet the top or right edge continue across the adjacent face as
rulings parallel to the extrusion, so the terrain reads as a solid rather than a decal. One contour
level is set in `#0A84FF`, the shared family blue: it loops around the peak and runs out across the
right face, doubling as the virtual path through the object. A small blue node sits at the measured
peak, the core of the mark.

The front face is the family triangle; the top and right faces use paper-derived facets on dark
surfaces and graphite facets on light surfaces. Below the symbol, the name is set in Archivo Expanded
Black with a tracked Inter SemiBold `CORE` descriptor and a blue accent node. A faint isometric grid,
registration crosses and mono annotations frame the composition as a technical drawing, not a seal.

## Files

| File | Use |
| --- | --- |
| `logo-dark.svg` / `logo-dark.png` | Primary logo on dark surfaces: ink field, paper prism, ink contours, blue path and core |
| `logo.svg` / `logo.png` | Light-surface copy: paper field, ink prism, paper contours, same blue path and core |
| `icon.svg` / `icon.png` | Rounded-square app tile: ink tile carrying the full prism mark |
| `mark.svg` / `mark.png` | Transparent emblem for dark surfaces (paper prism); used for the startup splash |
| `mark-light.svg` / `mark-light.png` | Transparent emblem for light surfaces (ink prism) |
| `wordmark.svg` / `wordmark.png` | Horizontal lockup on light surfaces: icon tile, `VIRTUAL PATH`, blue node and `CORE` |
| `wordmark-dark.svg` / `wordmark-dark.png` | Horizontal lockup on dark surfaces: paper type over the same tile |
| `*.scene.json` | Editable Sigilgen scene document for each asset (open in the studio or pass to `render_scene`) |

Runtime copies live in `VirtualPathCore/Assets/`:

| File | Use |
| --- | --- |
| `Logo.png` | Transparent `mark.png` shown in the startup splash |
| `AppIcon.png` | 512 px rounded tile used as the window icon |
| `AppIcon.ico` | Multi-size executable icon rebuilt from `icon.png` at 16, 24, 32, 48, 64, 128 and 256 px |

The README uses the square poster logo (`logo.png` / `logo-dark.png`) as its theme-aware hero image.

## Colours

| Role | Hex | Where |
| --- | --- | --- |
| Ink | `#0A0B0D` | Dark field, light-theme prism, contours on dark surfaces, app tile |
| Paper | `#F2F0E9` | Front face on dark surfaces, contour lines, dark-theme wordmark type |
| Path blue | `#0A84FF` | Highlighted contour, extrusion ruling, core node and accent nodes |
| Top facet | `#D6D0C3` / `#34373D` | Top face, dark-surface / light-surface variant |
| Side facet | `#A19B8F` / `#181A1D` | Right face, dark-surface / light-surface variant |
| Annotation | `#9A9EA6` | Corner labels and microcopy on the dark logo |

## Typography

The logo and wordmark use outlines compiled from the generator's brain: Archivo Expanded Black for
the name, Inter SemiBold for the descriptor and IBM Plex Mono for the technical labels. Nothing here
relies on a system font, and the runtime assets are images, so the app needs no embedded brand fonts.

## License

All brand assets in this directory and the runtime copies in `VirtualPathCore/Assets/` are original
works created for Virtual Path Core and are released under the repository's [MIT License](../../LICENSE).
The font outlines baked into the logo artwork remain subject to their respective font licenses
(Inter and IBM Plex Mono under the SIL Open Font License 1.1; Archivo under the SIL Open Font
License 1.1) — no font files are distributed with the brand kit.

## Regenerating

The scenes are plain JSON. Change a fill, layout or title in any `*.scene.json` and call `render_scene`
through the Sigilgen MCP server with an `outputDir`; it rewrites the matching `.svg`, `.scene.json`
and `.png` in place. The runtime copies in `VirtualPathCore/Assets/` carry the PNG and ICO outputs
only.
