# Accessibility

Virtual Path Core aims to be usable with a keyboard and a screen reader in both Dark and Light themes and in English or 简体中文. This page summarises what is implemented and how it is verified.

## Keyboard & focus

- **Full keyboard shortcuts** — see the [Controls table](../README.md#controls): `Ctrl+Z` / `Ctrl+Y` / `Ctrl+Shift+Z` undo/redo, `Ctrl+N/O/S`, `Ctrl+Shift+S`, `Ctrl+,`, `1` `2` `3` gizmo modes, `X` World/Local gizmo space, `F` frame, `Delete`, `Esc` (clear selection or scene-tree search), `W A S D`, `Q E`, `+ -`.
- **Visible focus rings** — `:focus-visible` styles in `VirtualPathCore/App.axaml` draw a 2 px `FocusRingBrush` outline around keyboard-focused buttons, toggle buttons, combo boxes, check boxes, sliders, tree items and list items (dead `FocusRing` colour per theme: `#74B9FF` in Dark, `#005FCC` in Light). Text fields already highlight their border with the accent colour on focus.
- **Scene tree** — multi-select with `Ctrl+click`, right-click context menu, double-click rename (Enter commits), and `Esc` clears the search box without clearing the viewport selection.
- **Plant explorer** — sidebar `Plant` tab: inline rename in the tree (Enter commits, Esc reverts), `Delete` removes the selected plant node while focus is inside the plant tree, `Esc` clears the station selection, and the equipment library search, filters and `Add as station` are keyboard reachable with localized accessible names.
- **Dialogs** — custom sheets keep keyboard focus, the primary action is the default button and `Esc` / the close button cancels.

## Screen-reader names

Every icon-only control declares a localized `AutomationProperties.Name` (and a matching tooltip):

- Title-bar window buttons (minimize / maximize-restore / close) and dialog close buttons.
- Toolbar undo / redo, Move / Rotate / Scale, top / front / right view toggles, play / pause / stop, the toolbar collapse chevron, sidebar section chevrons, expand / collapse all and clear scene search.
- Scene-tree visibility eye toggle (`Show / hide object` / `显示 / 隐藏对象`).
- Quad-view close buttons (`Close view` / `关闭视图`), now drawn with the stroked `LineIcon` set.
- Inspector reset buttons, texture clear buttons, keyframe delete button, timeline channel buttons and the timeline control itself.
- The custom About sheet (logo, version, GitHub / documentation / contributors buttons).

Visible text labels always come from the merged localization dictionaries (`Strings.en.axaml`, `Strings.zh-CN.axaml`) and a test-friendly key parity is kept between the two files.

## Colour contrast (WCAG 2.1 AA)

Targets:

| Element | Target | Result |
| --- | --- | --- |
| Body text (`TextPrimary`, `TextSecondary`, `TextTertiary`) on window / sidebar / panel / card / input / toolbar surfaces | ≥ 4.5 : 1 | Lowest pair: Dark `TextTertiary` on `CardBg` **4.86 : 1**, Light `TextTertiary` on `PanelBg` **4.70 : 1** |
| Accent text / icons (`AccentBlue`, `AccentRed`, `AccentGreen`, `AccentOrange`, `AccentCyan`, `AccentPurple`, `AccentYellow`) on window / panel / card | ≥ 4.5 : 1 | All pass; e.g. Dark `AccentBlue` on `CardBg` **4.92 : 1**, Light `AccentBlue` on `PanelBg` **4.72 : 1** |
| White text on filled accent and danger buttons (`AccentButton*`, `DangerButton*`) | ≥ 4.5 : 1 | Dark base **4.70 : 1**, Light base **5.57 : 1**, danger **5.65 : 1** |
| Keyboard focus ring on window / panel / card | ≥ 3 : 1 | Dark **6.72 : 1**, Light **5.98 : 1** |

Filled accent buttons use dedicated `AccentButtonBrush` / `DangerButtonBrush` colours (slightly deeper than the bright accent used for icons and highlights) so that white button labels reach AA contrast in both themes. Light-theme accent colours are darkened and dark-theme accent colours lightened accordingly.

### Automated check

`VirtualPathCore.Tests/ThemeContrastTests.cs` parses `DarkTheme.axaml` and `LightTheme.axaml`, resolves every brush to its colour and asserts the ratios above (text on seven surfaces, accents on three surfaces, white on filled buttons, focus ring non-text contrast). Run it with the rest of the suite:

```bash
dotnet test VirtualPathCore.Tests/VirtualPathCore.Tests.csproj
```

## Known limitations

- Custom entrance animations (dialog fade/scale) are short (~150 ms) and do not yet read an OS "reduce motion" preference.
- High-contrast forced-colours modes are not separately themed.
- The 3D viewport is mouse / keyboard driven; gizmo dragging has keyboard shortcuts for mode and space but no keyboard-only nudge/rotate equivalent yet.
