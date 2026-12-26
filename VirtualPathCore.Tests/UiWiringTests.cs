using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using VirtualPathCore.Helpers;
using Xunit;

namespace VirtualPathCore.Tests;

/// <summary>
/// Static wiring checks over every <c>.axaml</c> file and its code-behind: resource keys resolve, theme and
/// localization dictionaries stay in sync, every event handler named in XAML exists on the code-behind class,
/// and every named control referenced from code-behind exists in that file's XAML.
/// </summary>
public class UiWiringTests
{
    private static readonly XNamespace X = "http://schemas.microsoft.com/winfx/2006/xaml";

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "VirtualPathCore", "Resources", "Localization", "Strings.en.axaml")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new FileNotFoundException("Could not locate the repository root from " + AppContext.BaseDirectory);
    }

    private static string CoreDirectory => Path.Combine(FindRepoRoot(), "VirtualPathCore");

    private static List<string> AxamlFiles()
    {
        char sep = Path.DirectorySeparatorChar;
        return Directory.EnumerateFiles(CoreDirectory, "*.axaml", SearchOption.AllDirectories)
            .Where(p => !p.Contains($"{sep}bin{sep}", StringComparison.OrdinalIgnoreCase)
                        && !p.Contains($"{sep}obj{sep}", StringComparison.OrdinalIgnoreCase))
            .OrderBy(p => p, StringComparer.Ordinal)
            .ToList();
    }

    private static string Relative(string path)
        => Path.GetRelativePath(CoreDirectory, path).Replace('\\', '/');

    private static HashSet<string> KeysIn(string relativePath)
    {
        var doc = XDocument.Load(Path.Combine(CoreDirectory, relativePath));
        return new HashSet<string>(
            doc.Descendants().Select(e => e.Attribute(X + "Key")?.Value).Where(k => !string.IsNullOrEmpty(k))!,
            StringComparer.Ordinal);
    }

    [Fact]
    public void StaticAndDynamicResourceKeys_AllResolveToDefinedResources()
    {
        var defined = new HashSet<string>(StringComparer.Ordinal);
        var files = AxamlFiles();
        foreach (var file in files)
        {
            var doc = XDocument.Load(file);
            foreach (var key in doc.Descendants().Select(e => e.Attribute(X + "Key")?.Value))
            {
                if (!string.IsNullOrEmpty(key))
                    defined.Add(key);
            }
        }

        // App.axaml must merge the theme, icons and both localization dictionaries.
        string app = File.ReadAllText(Path.Combine(CoreDirectory, "App.axaml"));
        Assert.Contains("Resources/Themes/DarkTheme.axaml", app);
        Assert.Contains("Resources/Themes/Icons.axaml", app);
        Assert.Contains("Resources/Localization/Strings.en.axaml", app);

        var unresolved = new List<string>();
        int usages = 0;
        foreach (var file in files)
        {
            string text = File.ReadAllText(file);
            foreach (Match match in Regex.Matches(text, @"\{(?:DynamicResource|StaticResource)\s+([A-Za-z_][A-Za-z0-9_.]*)\s*\}"))
            {
                usages++;
                string key = match.Groups[1].Value;
                if (!defined.Contains(key))
                    unresolved.Add($"{Relative(file)} -> {key}");
            }
        }

        Assert.True(usages > 300, $"Expected hundreds of resource references across the views, found {usages}.");
        Assert.True(unresolved.Count == 0,
            "Resource keys used in XAML but not defined in any resource dictionary: " + string.Join(", ", unresolved.Distinct()));
    }

    [Fact]
    public void ThemeAndLocalizationDictionaries_DefineIdenticalKeySets()
    {
        AssertSameKeys("Resources/Themes/DarkTheme.axaml", "Resources/Themes/LightTheme.axaml");
        var en = KeysIn("Resources/Localization/Strings.en.axaml");
        var zh = KeysIn("Resources/Localization/Strings.zh-CN.axaml");
        var onlyEn = en.Except(zh).OrderBy(k => k, StringComparer.Ordinal).ToList();
        var onlyZh = zh.Except(en).OrderBy(k => k, StringComparer.Ordinal).ToList();
        Assert.True(onlyEn.Count == 0 && onlyZh.Count == 0,
            $"Localization dictionaries drifted. Only EN: [{string.Join(", ", onlyEn)}], only zh-CN: [{string.Join(", ", onlyZh)}]");
        Assert.True(en.Count > 900, $"Expected the full localization dictionary, found {en.Count} keys.");

        // Every localized string must be non-empty in both languages.
        foreach (string relative in new[] { "Resources/Localization/Strings.en.axaml", "Resources/Localization/Strings.zh-CN.axaml" })
        {
            var doc = XDocument.Load(Path.Combine(CoreDirectory, relative));
            var empty = doc.Descendants()
                .Where(e => e.Name.LocalName == "String")
                .Where(e => string.IsNullOrWhiteSpace(e.Value))
                .Select(e => e.Attribute(X + "Key")?.Value ?? "?")
                .ToList();
            Assert.True(empty.Count == 0, $"{relative} has empty strings: {string.Join(", ", empty)}");
        }
    }

    private static void AssertSameKeys(string firstRelative, string secondRelative)
    {
        var first = KeysIn(firstRelative);
        var second = KeysIn(secondRelative);
        var onlyFirst = first.Except(second).OrderBy(k => k, StringComparer.Ordinal).ToList();
        var onlySecond = second.Except(first).OrderBy(k => k, StringComparer.Ordinal).ToList();
        Assert.True(onlyFirst.Count == 0 && onlySecond.Count == 0,
            $"{firstRelative} and {secondRelative} drifted. Only first: [{string.Join(", ", onlyFirst)}], only second: [{string.Join(", ", onlySecond)}]");
    }

    private static HashSet<string> KnownEventNames()
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var assembly in new[] { typeof(Button).Assembly, typeof(App).Assembly })
        {
            foreach (var type in assembly.GetTypes().Where(t => t.IsPublic))
            {
                foreach (var ev in type.GetEvents(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
                    names.Add(ev.Name);
            }
        }
        return names;
    }

    [Fact]
    public void EventHandlersReferencedInXaml_ExistInTheirCodeBehind()
    {
        var eventNames = KnownEventNames();
        int checkedHandlers = 0;
        var problems = new List<string>();

        foreach (var file in AxamlFiles())
        {
            var doc = XDocument.Load(file);
            string? className = doc.Root?.Attribute(X + "Class")?.Value;
            foreach (var element in doc.Descendants())
            {
                foreach (var attribute in element.Attributes())
                {
                    if (attribute.IsNamespaceDeclaration || attribute.Name.NamespaceName.Length != 0)
                        continue; // x:Name, x:Class, attached properties with prefixes...
                    if (!eventNames.Contains(attribute.Name.LocalName))
                        continue;
                    string value = attribute.Value.Trim();
                    if (!Regex.IsMatch(value, "^[A-Za-z_][A-Za-z0-9_]*$"))
                        continue; // markup extension or literal, not a code-behind handler name
                    checkedHandlers++;
                    if (className == null)
                    {
                        problems.Add($"{Relative(file)}: {attribute.Name.LocalName}=\"{value}\" has no x:Class");
                        continue;
                    }
                    var type = typeof(App).Assembly.GetType(className);
                    if (type == null)
                    {
                        problems.Add($"{Relative(file)}: x:Class '{className}' not found");
                        continue;
                    }
                    var method = type.GetMethod(value, BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                    if (method == null)
                        problems.Add($"{Relative(file)}: {className}.{value}() (for {attribute.Name.LocalName}) does not exist");
                }
            }
        }

        Assert.True(checkedHandlers > 100, $"Expected the views to wire > 100 event handlers, found {checkedHandlers}.");
        Assert.True(problems.Count == 0, "XAML event handlers missing from code-behind: " + string.Join("; ", problems.Distinct()));
    }

    [Fact]
    public void NamedControlsReferencedInCodeBehind_ExistInTheirXaml()
    {
        // Names that collide with public Avalonia / app type names (e.g. x:Name="Canvas" vs Canvas.SetLeft)
        // cannot be told apart from type references by a text scan, so they are skipped as cross-file candidates.
        var typeNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (var assembly in new[] { typeof(Button).Assembly, typeof(Window).Assembly, typeof(App).Assembly })
        {
            foreach (var type in assembly.GetTypes())
            {
                if (type.IsPublic && !string.IsNullOrEmpty(type.Name))
                    typeNames.Add(type.Name);
            }
        }

        var byCodeBehind = new Dictionary<string, (string Xaml, HashSet<string> Names)>(StringComparer.OrdinalIgnoreCase);
        var allNames = new HashSet<string>(StringComparer.Ordinal);
        int namedControls = 0;
        foreach (var file in AxamlFiles())
        {
            var doc = XDocument.Load(file);
            var names = new HashSet<string>(
                doc.Descendants().Select(e => e.Attribute(X + "Name")?.Value).Where(v => !string.IsNullOrEmpty(v))!,
                StringComparer.Ordinal);
            if (names.Count == 0) continue;
            namedControls += names.Count;
            foreach (var name in names) allNames.Add(name);
            string codeBehind = file + ".cs";
            if (File.Exists(codeBehind))
                byCodeBehind[codeBehind] = (file, names);
        }

        var candidates = allNames.Where(n => n.Length >= 3 && !typeNames.Contains(n)).ToList();
        var problems = new List<string>();
        int references = 0;
        foreach (var pair in byCodeBehind)
        {
            string code = File.ReadAllText(pair.Key);
            foreach (var name in candidates)
            {
                if (!Regex.IsMatch(code, $@"(?<![\w.]){Regex.Escape(name)}(?![\w])"))
                    continue;
                references++;
                if (!pair.Value.Names.Contains(name))
                    problems.Add($"{Path.GetFileName(pair.Key)} references '{name}' which is not an x:Name in {Path.GetFileName(pair.Value.Xaml)}");
            }
        }

        Assert.True(namedControls > 80, $"Expected the views to declare > 80 x:Name controls, found {namedControls}.");
        Assert.True(references > 100, $"Expected code-behind to reference > 100 named controls, found {references}.");
        Assert.True(problems.Count == 0, "Named controls referenced in code-behind but missing from XAML: " + string.Join("; ", problems.Distinct()));
    }

    // ---------- feature wiring for the collapsible sidebar / menu bar & interaction fixes ----------

    [Fact]
    public void CollapsibleSidebarMenuBar_AndInteractionFixes_AreWiredInXaml()
    {
        string main = File.ReadAllText(Path.Combine(CoreDirectory, "Views", "MainWindow.axaml"));
        string mainCode = File.ReadAllText(Path.Combine(CoreDirectory, "Views", "MainWindow.axaml.cs"));
        string menu = File.ReadAllText(Path.Combine(CoreDirectory, "Views", "Components", "AppMenu.axaml"));
        string menuCode = File.ReadAllText(Path.Combine(CoreDirectory, "Views", "Components", "AppMenu.axaml.cs"));

        // Sidebar collapse control inside the sidebar + slim expand rail at the viewport edge.
        Assert.Contains("x:Name=\"SidebarCollapseButton\"", main);
        Assert.Contains("Click=\"CollapseSidebar\"", main);
        Assert.Contains("x:Name=\"SidebarRail\"", main);
        Assert.Contains("x:Name=\"SidebarExpandButton\"", main);
        Assert.Contains("Click=\"ExpandSidebarFromRail\"", main);
        Assert.Contains("DynamicResource TipSidebarCollapse", main);
        Assert.Contains("DynamicResource TipSidebarExpand", main);

        // Plant tab sections mirror the Scene tab pattern (toggle + chevrons + section).
        Assert.Contains("x:Name=\"PlantSectionToggle\"", main);
        Assert.Contains("Click=\"TogglePlantSection\"", main);
        Assert.Contains("x:Name=\"PlantTreeSection\"", main);
        Assert.Contains("x:Name=\"PlantLibrarySectionToggle\"", main);
        Assert.Contains("Click=\"TogglePlantLibrarySection\"", main);
        Assert.Contains("x:Name=\"PlantLibrarySection\"", main);
        Assert.Contains("DynamicResource TipPlantSection", main);
        Assert.Contains("DynamicResource TipPlantLibrarySection", main);

        // Menu bar collapse: toggle button + hamburger + expand control, and collapse items in View & Window.
        Assert.Contains("x:Name=\"TopMenu\"", menu);
        Assert.Contains("x:Name=\"MenuCollapseButton\"", menu);
        Assert.Contains("x:Name=\"MenuHamburgerButton\"", menu);
        Assert.Contains("x:Name=\"MenuExpandButton\"", menu);
        Assert.Contains("x:Name=\"ViewMenuCollapseItem\"", menu);
        Assert.Contains("x:Name=\"WindowMenuCollapseItem\"", menu);
        Assert.Contains("Click=\"ToggleMenuCollapsed\"", menu);
        Assert.Contains("MenuCloner.Populate", menuCode);

        // Root grid: sidebar | rail | viewport | inspector, title bar spanning all four columns.
        Assert.Contains("<ColumnDefinition Width=\"264\"/>", main);
        Assert.Contains("<ColumnDefinition Width=\"0\"/>", main);
        Assert.Contains("<ColumnDefinition Width=\"328\"/>", main);
        Assert.Contains("Grid.ColumnSpan=\"4\"", main);
        Assert.Contains("x:Name=\"SidebarRail\" Grid.Row=\"2\" Grid.Column=\"1\"", main);
        Assert.Contains("x:Name=\"ContentBorder\" Grid.Row=\"2\" Grid.Column=\"2\"", main);
        Assert.Contains("x:Name=\"PropertiesBorder\" Grid.Row=\"2\" Grid.Column=\"3\"", main);

        // Edit menu: enablement properties and routed delete command.
        Assert.Contains("IsEnabled=\"{Binding CanUndoEditing}\"", menu);
        Assert.Contains("IsEnabled=\"{Binding CanRedoEditing}\"", menu);
        Assert.Contains("IsEnabled=\"{Binding CanDuplicateSelection}\"", menu);
        Assert.Contains("Command=\"{Binding DeleteSelectionCommand}\"", menu);
        // Scene / File mutating actions pause during playback.
        Assert.Contains("Header=\"{DynamicResource MenuClearScene}\" Command=\"{Binding ClearSceneCommand}\" IsEnabled=\"{Binding IsEditingEnabled}\"", menu);

        // One-way bound ToggleButtons with commands resync after click.
        foreach (string toggle in new[] { "GizmoMoveToggle", "GizmoRotateToggle", "GizmoScaleToggle", "AnimationPlayToggle", "DockTimelineTab", "DockPlaybackTab", "PlaybackModeToggle" })
        {
            Assert.Contains($"x:Name=\"{toggle}\"", main);
        }
        Assert.Contains("OnSyncToggleClick", main);
        Assert.Contains("OnSyncToggleClick", mainCode);

        // Key routing uses the focus manager + policy, and unsaved changes are confirmed before closing.
        Assert.Contains("KeyboardShortcutPolicy.ShouldWindowHandle", mainCode);
        Assert.Contains("FocusManager?.GetFocusedElement()", mainCode);
        Assert.Contains("OnClosing(WindowClosingEventArgs", mainCode);
        Assert.Contains("ConfirmCloseAsync", mainCode);
    }

    // ---------- drag-resizable side panes, responsive tiers & safe async handlers ----------

    [Fact]
    public void ResizablePanes_AreWiredInXamlAndCodeBehind()
    {
        string main = File.ReadAllText(Path.Combine(CoreDirectory, "Views", "MainWindow.axaml"));
        string mainCode = File.ReadAllText(Path.Combine(CoreDirectory, "Views", "MainWindow.axaml.cs"));
        string app = File.ReadAllText(Path.Combine(CoreDirectory, "App.axaml"));

        // Grips: thin, keyboard-focusable, localized accessible name + tooltip, horizontal resize cursor.
        // The sidebar grip is an overlay at the left edge of the viewport column (inside ContentBorder's gutter),
        // declared AFTER ContentBorder and raised with ZIndex so the viewport never intercepts its hit-test; the
        // old column-0 placement with a negative margin landed in the zero-width rail column and stayed un-draggable.
        Assert.Contains("x:Name=\"SidebarResizeGrip\" Grid.Row=\"2\" Grid.Column=\"2\" Classes=\"pane-grip\" ZIndex=\"10\"", main);
        Assert.Contains("x:Name=\"InspectorResizeGrip\" Grid.Row=\"2\" Grid.Column=\"3\" Classes=\"pane-grip\" ZIndex=\"10\"", main);
        Assert.True(
            main.IndexOf("x:Name=\"SidebarResizeGrip\"", StringComparison.Ordinal) > main.IndexOf("x:Name=\"ContentBorder\"", StringComparison.Ordinal),
            "SidebarResizeGrip must be declared after ContentBorder so it sits on top for hit-testing.");
        Assert.True(
            main.IndexOf("x:Name=\"InspectorResizeGrip\"", StringComparison.Ordinal) > main.IndexOf("x:Name=\"PropertiesBorder\"", StringComparison.Ordinal),
            "InspectorResizeGrip must be declared after PropertiesBorder so it sits on top for hit-testing.");
        Assert.Contains("x:Name=\"ToolbarBorder\"", main);
        Assert.Contains("x:Name=\"ToolbarExpandButton\"", main);
        Assert.Contains("ToolbarBorder.IsVisible = visible", mainCode);
        Assert.Contains("ToolbarExpandButton.IsVisible = !visible", mainCode);
        Assert.Equal(2, Regex.Matches(main, "Cursor=\"SizeWestEast\"").Count);
        Assert.Equal(2, Regex.Matches(main, "Focusable=\"True\"").Count);
        Assert.Contains("AutomationProperties.Name=\"{DynamicResource ResizeSidebarName}\"", main);
        Assert.Contains("AutomationProperties.Name=\"{DynamicResource ResizeInspectorName}\"", main);
        Assert.Contains("ToolTip.Tip=\"{DynamicResource TipSidebarResize}\"", main);
        Assert.Contains("ToolTip.Tip=\"{DynamicResource TipInspectorResize}\"", main);

        // Pointer + keyboard handlers are wired on both grips and implemented in code-behind.
        foreach (string handler in new[]
                 {
                     "OnSidebarGripPointerPressed", "OnSidebarGripPointerMoved", "OnSidebarGripPointerReleased",
                     "OnSidebarGripPointerCaptureLost", "OnSidebarGripKeyDown",
                     "OnInspectorGripPointerPressed", "OnInspectorGripPointerMoved", "OnInspectorGripPointerReleased",
                     "OnInspectorGripPointerCaptureLost", "OnInspectorGripKeyDown"
                 })
        {
            Assert.Contains($"{handler}\"", main);
            Assert.Contains($"void {handler}(", mainCode);
        }

        // The overlay grips sit in the existing sidebar / inspector columns: the 4-column root grid (sidebar,
        // rail, star viewport, inspector) and the title / toolbar / dock / status ColumnSpan=4 stay intact.
        Assert.Contains("<ColumnDefinition Width=\"264\"/>", main);
        Assert.Contains("<ColumnDefinition Width=\"0\"/>", main);
        Assert.Contains("<ColumnDefinition Width=\"*\"/>", main);
        Assert.Contains("<ColumnDefinition Width=\"328\"/>", main);
        Assert.Equal(4, Regex.Matches(main, "Grid.ColumnSpan=\"4\"").Count);
        Assert.DoesNotContain("ColumnDefinitions[2].Width", mainCode);
        Assert.DoesNotContain("SetCompact(", mainCode);

        // Dragging / keyboard resizing / double-click reset go through the clamped layout state.
        Assert.Contains("e.Pointer.Capture(grip)", mainCode);
        Assert.Contains("grip.Classes.Add(\"dragging\")", mainCode);
        Assert.Contains("active.Classes.Remove(\"dragging\")", mainCode);
        Assert.Contains("_layout.SetSidebarWidth(", mainCode);
        Assert.Contains("_layout.SetInspectorWidth(", mainCode);
        Assert.Contains("_layout.ResizeSidebarBy(", mainCode);
        Assert.Contains("_layout.ResizeInspectorBy(", mainCode);
        Assert.Contains("_layout.ResetSidebarWidth()", mainCode);
        Assert.Contains("_layout.ResetInspectorWidth()", mainCode);
        Assert.Contains("e.ClickCount == 2", mainCode);
        Assert.Contains("Key.Left", mainCode);
        Assert.Contains("Key.Right", mainCode);
        Assert.Contains("Key.Home", mainCode);
        Assert.Contains("_layout.SetSidebarWidth(Math.Round(target))", mainCode);
        Assert.Contains("_layout.SetInspectorWidth(Math.Round(target))", mainCode);

        // Widths are persisted with the workspace layout and reset by Reset Window Layout.
        string settings = File.ReadAllText(Path.Combine(CoreDirectory, "Services", "SettingsService.cs"));
        Assert.Contains("_settings.SidebarWidth = WorkspaceLayoutState.ClampSidebarWidth(layout.SidebarWidthPreference)", settings);
        Assert.Contains("_settings.InspectorWidth = WorkspaceLayoutState.ClampInspectorWidth(layout.InspectorWidthPreference)", settings);
        Assert.Contains("_settings.SidebarWidth = WorkspaceLayoutState.WideSidebarWidth;", settings);
        Assert.Contains("_settings.InspectorWidth = WorkspaceLayoutState.WideInspectorWidth;", settings);
        Assert.Contains("public double SidebarWidth { get; set; } = WorkspaceLayoutState.WideSidebarWidth;", settings);
        Assert.Contains("public double InspectorWidth { get; set; } = WorkspaceLayoutState.WideInspectorWidth;", settings);

        // Theme: grip + segmented-control track styles and selected-hover surface exist and are theme-keyed.
        Assert.Contains("Selector=\"Border.pane-grip\"", app);
        Assert.Contains("Selector=\"Border.pane-grip:pointerover\"", app);
        Assert.Contains("Selector=\"Border.pane-grip.dragging\"", app);
        Assert.Contains("Selector=\"Border.pane-grip:focus-visible\"", app);
        Assert.Contains("Selector=\"Border.pane-grip:pointerover Border.grip-bar\"", app);
        Assert.Contains("Selector=\"Border.tab-track\"", app);
        Assert.Contains("SelectedBgHoverBrush", app);
        Assert.Contains("Classes=\"tab-track\"", main);
        Assert.Equal(3, Regex.Matches(main, "Classes=\"tab-track\"").Count);
    }

    [Fact]
    public void ResponsiveChrome_IsWiredInMainWindow()
    {
        string main = File.ReadAllText(Path.Combine(CoreDirectory, "Views", "MainWindow.axaml"));
        string mainCode = File.ReadAllText(Path.Combine(CoreDirectory, "Views", "MainWindow.axaml.cs"));

        Assert.Contains("x:Name=\"TitleBarAppTitle\"", main);
        Assert.Contains("x:Name=\"TitleBarTagline\"", main);
        Assert.Contains("x:Name=\"TimelineDockBody\"", main);
        Assert.Contains("x:Name=\"ContentBorder\" Grid.Row=\"2\" Grid.Column=\"2\"", main);

        Assert.Contains("WorkspaceLayoutState.TierForWidth(width)", mainCode);
        Assert.Contains("_layout.SetTier(WorkspaceLayoutState.TierForWidth(width))", mainCode);
        Assert.Contains("WorkspaceLayoutState.ShowTagline(width)", mainCode);
        Assert.Contains("WorkspaceLayoutState.ShowTitleText(width)", mainCode);
        Assert.Contains("TitleBarAppTitle.IsVisible = WorkspaceLayoutState.ShowTitleText(width)", mainCode);
        Assert.Contains("TitleBarTagline.IsVisible = WorkspaceLayoutState.ShowTagline(width)", mainCode);
        Assert.Contains("TimelineDockBody.Height = _layout.TimelineDockHeight", mainCode);
        Assert.Contains("ContentBorder.Padding = new Thickness(_layout.ViewportPadding)", mainCode);
        Assert.Contains("SidebarResizeGrip.IsVisible = sceneVisible", mainCode);
        Assert.Contains("InspectorResizeGrip.IsVisible = inspectorVisible", mainCode);
        Assert.Contains("ApplyResponsiveChrome(width)", mainCode);
        // Pane layout must not call SetCompact anymore (it would discard the wide tier).
        Assert.DoesNotContain("_layout.SetCompact(", mainCode);
    }

    [Fact]
    public void CoreProject_HasNoAsyncVoidMethods()
    {
        // async void event handlers crash the process on any unhandled exception. UI handlers route their
        // awaited work through SafeUiAction.Run; the audit keeps it that way.
        var offenders = new List<string>();
        var declaration = new Regex(@"^\s*(?:private|public|internal|protected)\s+(?:static\s+|sealed\s+|override\s+|virtual\s+)*async\s+void\s+[A-Za-z_]", RegexOptions.Multiline);
        foreach (string file in Directory.EnumerateFiles(CoreDirectory, "*.cs", SearchOption.AllDirectories))
        {
            if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
                || file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
                continue;
            string text = File.ReadAllText(file);
            if (declaration.IsMatch(text))
                offenders.Add(Relative(file));
        }
        Assert.True(offenders.Count == 0, "async void methods found (route through SafeUiAction instead): " + string.Join(", ", offenders));
    }

    [Fact]
    public void AsyncUiHandlers_RouteThroughSafeUiAction_AndAreTested()
    {
        string helper = File.ReadAllText(Path.Combine(CoreDirectory, "Helpers", "SafeUiAction.cs"));
        Assert.Contains("public static void Run(Func<Task> action, Action<Exception>? onError = null)", helper);
        Assert.Contains("public static async Task RunAsync(Func<Task> action, Action<Exception>? onError = null)", helper);
        Assert.Contains("catch (Exception ex)", helper);

        string mainCode = File.ReadAllText(Path.Combine(CoreDirectory, "Views", "MainWindow.axaml.cs"));
        Assert.Contains("SafeUiAction.Run(() => HandleDroppedFilesAsync(e), OnUiActionError)", mainCode);
        Assert.Contains("SafeUiAction.Run(() => ConfirmCloseAndCloseAsync(vm), OnUiActionError)", mainCode);
        Assert.Contains("await DragDrop.DoDragDropAsync", mainCode);
        Assert.Contains("SafeUiAction.Run(async () =>", mainCode);
        Assert.Contains("private void OnUiActionError(Exception ex)", mainCode);
        Assert.Contains("vm.ShowUnexpectedErrorAsync(ex.Message)", mainCode);
        Assert.Contains("vm?.Dispose();", mainCode);
        Assert.Contains("MainViewControl.RendererReady -= NotifyRendererReady;", mainCode);

        string cameraCode = File.ReadAllText(Path.Combine(CoreDirectory, "Views", "VirtualCameraWindow.axaml.cs"));
        Assert.Contains("SafeUiAction.Run(RefreshCaptureAsync, OnActionError)", cameraCode);
        Assert.Contains("SafeUiAction.Run(ExportDepthAsync, OnActionError)", cameraCode);
        Assert.Contains("SafeUiAction.Run(ExportIntrinsicsAsync, OnActionError)", cameraCode);
        Assert.Contains("CopyToClipboardAsync", cameraCode);
        Assert.Contains("private void OnActionError(Exception ex)", cameraCode);
        Assert.Contains("FocalBox.PropertyChanged -= OnFocalBoxPropertyChanged;", cameraCode);
        Assert.DoesNotContain("CaptureFrameProvider?.Invoke()", cameraCode);

        string sceneCode = File.ReadAllText(Path.Combine(CoreDirectory, "Views", "IndustrialSceneWindow.axaml.cs"));
        Assert.Contains("SafeUiAction.Run(ExportVisionPackageAsync, OnExportError)", sceneCode);

        string cadCode = File.ReadAllText(Path.Combine(CoreDirectory, "Views", "CadImportWindow.axaml.cs"));
        Assert.Contains("SafeUiAction.Run(() => main.ShowCadAlignmentAsync(", cadCode);
        Assert.DoesNotContain("_ = main.ShowCadAlignmentAsync", cadCode);

        string appCode = File.ReadAllText(Path.Combine(CoreDirectory, "App.axaml.cs"));
        Assert.Contains("SafeUiAction.Run(() => InitializeAsync(startup, desktop)", appCode);
    }

    [Fact]
    public void LightTheme_CheckedAndSelectedStates_ReassertThemeForegroundTokens()
    {
        // FluentTheme paints checked ToggleButton / selected tree/list/combo content with a hard-coded white
        // Foreground that vanishes on the light palette. App.axaml must re-assert our theme tokens on both the
        // template ContentPresenter and the item itself, and LineIcon must share TextElement.ForegroundProperty
        // so icons without an explicit Foreground inherit the ambient colour instead of defaulting to white.
        string app = File.ReadAllText(Path.Combine(CoreDirectory, "App.axaml"));

        string Block(string selector)
        {
            int start = app.IndexOf($"<Style Selector=\"{selector}\">", StringComparison.Ordinal);
            Assert.True(start >= 0, $"App.axaml is missing style '{selector}'");
            int end = app.IndexOf("</Style>", start, StringComparison.Ordinal);
            Assert.True(end > start, $"Unterminated style '{selector}'");
            return app.Substring(start, end - start);
        }

        foreach (string selector in new[]
                 {
                     "ToggleButton:checked /template/ ContentPresenter#PART_ContentPresenter",
                     "ToggleButton:checked:pointerover /template/ ContentPresenter#PART_ContentPresenter",
                     "ToggleButton.tool /template/ ContentPresenter#PART_ContentPresenter",
                     "ToggleButton.tool:pointerover /template/ ContentPresenter#PART_ContentPresenter",
                     "ToggleButton.tool:checked /template/ ContentPresenter#PART_ContentPresenter",
                     "ToggleButton.tool:checked:pointerover /template/ ContentPresenter#PART_ContentPresenter",
                     "ToggleButton.inspector-tab /template/ ContentPresenter#PART_ContentPresenter",
                     "ToggleButton.inspector-tab:pointerover /template/ ContentPresenter#PART_ContentPresenter",
                     "ToggleButton.inspector-tab:checked /template/ ContentPresenter#PART_ContentPresenter",
                     "ToggleButton.inspector-tab:checked:pointerover /template/ ContentPresenter#PART_ContentPresenter",
                     "ToggleButton.side-action:checked /template/ ContentPresenter#PART_ContentPresenter",
                 })
        {
            string block = Block(selector);
            Assert.True(
                block.Contains("Property=\"Foreground\"", StringComparison.Ordinal) ||
                block.Contains("Property=\"TextElement.Foreground\"", StringComparison.Ordinal),
                $"Style '{selector}' must re-assert a Foreground setter so light-theme checked content stays legible.");
        }

        foreach (string selector in new[]
                 {
                     "TreeViewItem:selected", "TreeViewItem:pointerover",
                     "ListBoxItem:selected", "ListBoxItem:selected /template/ ContentPresenter",
                     "ComboBoxItem:selected", "ComboBoxItem:pointerover",
                     "MenuItem:pointerover"
                 })
        {
            Assert.Contains("Property=\"Foreground\"", Block(selector));
        }

        Assert.Same(TextElement.ForegroundProperty, LineIcon.ForegroundProperty);
    }

    [Fact]
    public void Toolbar_ViewToggles_UseDistinctIcons()
    {
        string main = File.ReadAllText(Path.Combine(CoreDirectory, "Views", "MainWindow.axaml"));
        string icons = File.ReadAllText(Path.Combine(CoreDirectory, "Resources", "Themes", "Icons.axaml"));
        foreach (string name in new[] { "IconViewTop", "IconViewFront", "IconViewRight" })
        {
            Assert.Contains($"x:Key=\"{name}\"", icons);
            Assert.Contains($"StaticResource {name}", main);
        }
    }
}
