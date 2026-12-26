# Accessibility

Virtual Path Core aims to be usable with a keyboard and a screen reader in both Dark and Light themes and in English or 简体中文. This page summarises what is implemented and how it is verified.

## Keyboard & focus

- **Full keyboard shortcuts** — see the [Controls table](../README.md#controls): `Ctrl+Z` / `Ctrl+Y` / `Ctrl+Shift+Z` undo/redo, `Ctrl+N/O/S`, `Ctrl+Shift+S`, `Ctrl+,`, `1` `2` `3` gizmo modes, `X` World/Local gizmo space, `F` frame, `Delete`, `Esc` (clear selection or scene-tree search), `W A S D`, `Q E`, `+ -`. Shortcuts are routed by the focused element (`KeyboardShortcutPolicy`): while an editable text control has focus (tree/plant inline rename boxes, station name, process/buffer fields, search boxes, numeric fields, playback data-source fields) typing keys, `Delete`, `Esc`, `Space` and text-editing shortcuts (`Ctrl+Z`, `Ctrl+Y`, `Ctrl+A`, `Ctrl+N`, `Ctrl+O`, `Ctrl+,` …) stay with the text field; only `Ctrl+S` / `Ctrl+Shift+S` pass through. The same rule applies in simulation playback mode, where only `Ctrl+S` and the unmodified playback/camera keys (`Space`, `Esc`, `F`, `W A S D`, `Q E`, `+ -`) reach the window.
- **Visible focus rings** — `:focus-visible` styles in `VirtualPathCore/App.axaml` draw a 2 px `FocusRingBrush` outline around keyboard-focused buttons, toggle buttons, combo boxes, check boxes, sliders, tree items and list items (dead `FocusRing` colour per theme: `#74B9FF` in Dark, `#005FCC` in Light). Text fields already highlight their border with the accent colour on focus.
- **Scene tree** — multi-select with `Ctrl+click`, right-click context menu, double-click rename (Enter commits, Esc reverts to the name the object had when editing started, focus loss commits), and `Esc` clears the search box without clearing the viewport selection.
- **Plant explorer** — sidebar `Plant` tab: inline rename in the tree (Enter commits, Esc reverts), `Delete` removes the selected plant node while focus is inside the plant tree or the `Plant` tab is active (`Edit → Delete` routes the same way; on the `Scene` tab it deletes the scene selection and never a plant node), `Esc` clears the station selection, and the equipment library search, filters and `Add as station` are keyboard reachable with localized accessible names.
- **Collapsible panes, sections & menu bar** — every toggle button (`ScenePaneToggle`, `InspectorPaneToggle`, `SidebarCollapseButton`, `SidebarExpandButton`, `ToolbarCollapseButton`, `SceneSectionToggle`, `ToolsSectionToggle`, `PlantSectionToggle`, `PlantLibrarySectionToggle`, `MenuCollapseButton`, `MenuHamburgerButton`, `MenuExpandButton`, sidebar and inspector tabs, dock tabs, one-way toolbar toggles) exposes its checked state, keeps the visual in sync with the view model after keyboard or screen-reader activation, and updates its tooltip and accessible name on language change. Toggle buttons are activated with `Invoke`/`Toggle` automation patterns; the hamburger flyout and its submenus are plain `MenuItem`s with the same commands, enabled states, separators and input gestures as the expanded menu bar.
  - **Resizable sidebar & inspector** — the thin drag grips on the sidebar's right edge (`SidebarResizeGrip`, accessible name **Resize sidebar width** / `调整侧边栏宽度`) and the inspector's left edge (`InspectorResizeGrip`, **Resize inspector width** / `调整属性面板宽度`) sit in the viewport gutter with `Cursor="SizeWestEast"`, a localized tooltip explaining the gestures, and a subtle accent bar on hover / drag / keyboard focus. Drag with the mouse to resize between 200–440 px (sidebar) and 240–520 px (inspector); **double-click** resets the pane to its default width (264 / 328 px); with the grip focused, **Left / Right** move the pane edge in the arrow's direction (`Left` narrows the sidebar and widens the inspector, `Right` the opposite, 16 px per press, `Shift` = 48 px) and **Home** resets the default width. Grips are removed from the focus order while their pane is collapsed; sizes are persisted with the workspace layout and reset by **Window → Reset Window Layout**.
  - **Responsive title bar & dock** — below 960 px the decorative app title text hides (logo, menu, pane toggles, settings and window buttons remain) and below 1280 px the tagline hides, so nothing collides at the 820 px minimum width; compact windows show one pane at a time and scale the user's pane widths; the keyframe timeline dock is 128 / 136 / 148 px tall in the compact / regular / wide tiers and the simulation playback cards scroll horizontally instead of clipping.
- **Dialogs & unsaved changes** — custom sheets keep keyboard focus, the primary action is the default button and `Esc` / the close button cancels. Closing the main window (title-bar close button, Alt+F4 or the OS) with unsaved changes shows the same Save / Don't Save / Cancel sheet as **File → Exit**.

## Screen-reader names

Every icon-only control declares a localized `AutomationProperties.Name` (and a matching tooltip):

- Title-bar window buttons (minimize / maximize-restore / close) and dialog close buttons.
- Title-bar pane toggles (`Scene`, `Inspector`) and the in-sidebar **Collapse sidebar** chevron (`折叠侧边栏` / “Collapse sidebar”); the slim expand rail's **Expand sidebar** button (`展开侧边栏` / “Expand sidebar”) appears at the left edge of the viewport while the sidebar is hidden.
- Sidebar and inspector resize grips: **Resize sidebar width** (`调整侧边栏宽度`) and **Resize inspector width** (`调整属性面板宽度`), each with a tooltip that spells out drag, double-click reset and arrow-key resizing; both are `Focusable` tab stops only while their pane is visible.
- Menu bar controls: **Collapse menu bar** (`折叠菜单栏`), **Open menu** (`打开菜单`, hamburger) and **Expand menu bar** (`展开菜单栏`); the View / Window menu entries read **Collapse Menu Bar** / **Expand Menu Bar** depending on the current state, and the menu bar can be collapsed and expanded again entirely from the keyboard or a screen reader.
- Toolbar undo / redo, Move / Rotate / Scale, top / front / right view toggles, play / pause / stop, the toolbar collapse chevron, Scene (`场景层级` / `快捷工具`) and Plant (`厂区树` / `设备库`) section chevrons, expand / collapse all and clear scene search.
- Plant tab: **+ Zone / + Line / + Station / + Equipment**, inline rename, Delete, **Align CAD placeholders**, equipment library search, category / tag filters, clear-filters, the model list and **Add as station**, all with localized names and tooltips.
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
| Selected / selected-hover tab and list surfaces (`SelectedBgBrush`, `SelectedBgHoverBrush`) with primary text | ≥ 4.5 : 1 | Dark `#48484D` hover **8.4 : 1**, Light `#CFE0F7` hover **12.7 : 1** (asserted by `Theme_SelectedSurfacesMeetTextContrast`) |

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
