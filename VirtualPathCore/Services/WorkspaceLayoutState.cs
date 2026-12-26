namespace VirtualPathCore.Services;

/// <summary>Width tier of the main window, derived from its client width on every resize.</summary>
public enum WorkspaceWidthTier
{
    /// <summary>Narrow window (&lt; 1080 px): one pane at a time, compact widths, trimmed title bar.</summary>
    Compact,
    /// <summary>Standard window (1080–1439 px): both panes allowed at the user's preferred widths.</summary>
    Regular,
    /// <summary>Wide window (≥ 1440 px): regular layout plus tagline and a roomier dock / viewport gutter.</summary>
    Wide
}

/// <summary>
/// UI-free workspace layout preferences for the main window: side panes, toolbar, collapsible sidebar
/// sections, user-resized pane widths and the top menu bar. User preferences are kept separate from the
/// transient width-tier behaviour so that resizing across tier thresholds never overwrites a manual choice.
/// </summary>
public sealed class WorkspaceLayoutState
{
    /// <summary>Windows narrower than this use the compact layout (narrower panes, hidden tagline, one pane at a time).</summary>
    public const double CompactWidthThreshold = 1080;
    /// <summary>Windows at least this wide are in the wide tier (tagline shown, roomier dock / viewport gutter).</summary>
    public const double WideWidthThreshold = 1440;
    /// <summary>Title-bar tagline is hidden below this width so it cannot collide with the menu / window buttons.</summary>
    public const double TaglineWidthThreshold = 1280;
    /// <summary>The app title text in the title bar is hidden below this width (compact tier keeps logo + menu + buttons).</summary>
    public const double TitleTextWidthThreshold = 960;

    /// <summary>Default (wide / regular tier) sidebar width; also the reset value for the user preference.</summary>
    public const double WideSidebarWidth = 264;
    public const double CompactSidebarWidth = 232;
    /// <summary>Default (wide / regular tier) inspector width; also the reset value for the user preference.</summary>
    public const double WideInspectorWidth = 328;
    public const double CompactInspectorWidth = 300;
    /// <summary>Width of the slim expand rail shown at the left edge of the viewport while the sidebar is hidden.</summary>
    public const double SidebarRailWidth = 24;

    /// <summary>Drag / restore clamp for the sidebar width (normal tiers).</summary>
    public const double MinSidebarWidth = 200;
    public const double MaxSidebarWidth = 440;
    /// <summary>Drag / restore clamp for the inspector width (normal tiers).</summary>
    public const double MinInspectorWidth = 240;
    public const double MaxInspectorWidth = 520;
    /// <summary>Upper bound of the effective compact-tier widths (the proportional scale maps defaults to 232 / 300).</summary>
    public const double CompactMaxSidebarWidth = 360;
    public const double CompactMaxInspectorWidth = 380;
    /// <summary>Keyboard resize step for a focused pane resize grip (Shift multiplies it by 3).</summary>
    public const double ResizeKeyboardStep = 16;

    /// <summary>Height of the keyframe timeline dock body per tier (the compact tier still fits the 122 px timeline canvas + card padding).</summary>
    public const double CompactDockHeight = 128;
    public const double RegularDockHeight = 136;
    public const double WideDockHeight = 148;
    /// <summary>Gutter between the viewport card and the window / panes per tier.</summary>
    public const double CompactViewportPadding = 8;
    public const double RegularViewportPadding = 10;
    public const double WideViewportPadding = 12;

    /// <summary>User preference: the sidebar should be open in a wide window.</summary>
    public bool ScenePaneOpen { get; private set; } = true;

    /// <summary>User preference: the inspector should be open in a wide window.</summary>
    public bool InspectorPaneOpen { get; private set; } = true;

    public bool ToolbarVisible { get; private set; } = true;
    public bool SceneSectionOpen { get; private set; } = true;
    public bool SceneToolsOpen { get; private set; } = true;
    public bool PlantTreeSectionOpen { get; private set; } = true;
    public bool PlantLibrarySectionOpen { get; private set; } = true;
    public bool MenuBarCollapsed { get; private set; }

    /// <summary>Transient: current width tier (never persisted).</summary>
    public WorkspaceWidthTier WidthTier { get; private set; } = WorkspaceWidthTier.Regular;

    /// <summary>Transient: true while the window is in the compact tier (width &lt; <see cref="CompactWidthThreshold"/>).</summary>
    public bool Compact => WidthTier == WorkspaceWidthTier.Compact;

    /// <summary>Transient: true while the window is in the wide tier (≥ <see cref="WideWidthThreshold"/>).</summary>
    public bool IsWideTier => WidthTier == WorkspaceWidthTier.Wide;

    /// <summary>User-resized sidebar width saved for the normal tiers (clamped to <see cref="MinSidebarWidth"/>..<see cref="MaxSidebarWidth"/>).</summary>
    public double SidebarWidthPreference { get; private set; } = WideSidebarWidth;

    /// <summary>User-resized inspector width saved for the normal tiers (clamped to <see cref="MinInspectorWidth"/>..<see cref="MaxInspectorWidth"/>).</summary>
    public double InspectorWidthPreference { get; private set; } = WideInspectorWidth;

    // In compact mode both panes cannot fit side by side: when both are preferred open, both stay hidden
    // until the user opens one explicitly (which closes the other). Preferences are never mutated by resizing.
    private bool BothPreferredInCompact => Compact && ScenePaneOpen && InspectorPaneOpen;

    public bool IsScenePaneVisible => ScenePaneOpen && !BothPreferredInCompact;
    public bool IsInspectorPaneVisible => InspectorPaneOpen && !BothPreferredInCompact;

    /// <summary>
    /// Effective sidebar width for the current tier: the user preference in regular / wide tiers and a
    /// proportionally scaled, clamped value in the compact tier (defaults 264 → 232).
    /// </summary>
    public double SidebarWidth => ComputeSidebarWidth();

    /// <summary>
    /// Effective inspector width for the current tier: the user preference in regular / wide tiers and a
    /// proportionally scaled, clamped value in the compact tier (defaults 328 → 300).
    /// </summary>
    public double InspectorWidth => ComputeInspectorWidth();

    /// <summary>Height of the keyframe timeline dock body for the current tier.</summary>
    public double TimelineDockHeight => WidthTier switch
    {
        WorkspaceWidthTier.Compact => CompactDockHeight,
        WorkspaceWidthTier.Wide => WideDockHeight,
        _ => RegularDockHeight
    };

    /// <summary>Outer gutter around the viewport card for the current tier.</summary>
    public double ViewportPadding => WidthTier switch
    {
        WorkspaceWidthTier.Compact => CompactViewportPadding,
        WorkspaceWidthTier.Wide => WideViewportPadding,
        _ => RegularViewportPadding
    };

    /// <summary>Width of the expand rail column: visible only while the sidebar is hidden.</summary>
    public double SidebarRailColumnWidth => IsScenePaneVisible ? 0 : SidebarRailWidth;

    public static bool IsCompactWidth(double width) => width > 0 && width < CompactWidthThreshold;

    /// <summary>Resolve the width tier for a window client width (non-positive / non-finite widths fall back to Regular).</summary>
    public static WorkspaceWidthTier TierForWidth(double width)
    {
        if (!double.IsFinite(width) || width <= 0)
            return WorkspaceWidthTier.Regular;
        if (width < CompactWidthThreshold)
            return WorkspaceWidthTier.Compact;
        return width >= WideWidthThreshold ? WorkspaceWidthTier.Wide : WorkspaceWidthTier.Regular;
    }

    /// <summary>Tagline in the title bar: shown only when there is comfortable horizontal room (≥ 1280 px).</summary>
    public static bool ShowTagline(double width) => double.IsFinite(width) && width >= TaglineWidthThreshold;

    /// <summary>App title text in the title bar: hidden in the narrowest compact windows (&lt; 960 px) to avoid collisions.</summary>
    public static bool ShowTitleText(double width) => !double.IsFinite(width) || width <= 0 || width >= TitleTextWidthThreshold;

    /// <summary>Clamp a sidebar width for persistence / normal tiers; invalid values restore the default.</summary>
    public static double ClampSidebarWidth(double width)
        => double.IsFinite(width) && width > 0
            ? System.Math.Clamp(width, MinSidebarWidth, MaxSidebarWidth)
            : WideSidebarWidth;

    /// <summary>Clamp an inspector width for persistence / normal tiers; invalid values restore the default.</summary>
    public static double ClampInspectorWidth(double width)
        => double.IsFinite(width) && width > 0
            ? System.Math.Clamp(width, MinInspectorWidth, MaxInspectorWidth)
            : WideInspectorWidth;

    // Tier-aware effective widths: the preferred width is scaled proportionally inside the compact tier so the
    // defaults land exactly on CompactSidebarWidth / CompactInspectorWidth and a dragged width keeps its shape.
    private double ComputeSidebarWidth()
    {
        double width = Compact
            ? SidebarWidthPreference * CompactSidebarWidth / WideSidebarWidth
            : SidebarWidthPreference;
        return System.Math.Clamp(width, MinSidebarWidth, Compact ? System.Math.Min(MaxSidebarWidth, CompactMaxSidebarWidth) : MaxSidebarWidth);
    }

    private double ComputeInspectorWidth()
    {
        double width = Compact
            ? InspectorWidthPreference * CompactInspectorWidth / WideInspectorWidth
            : InspectorWidthPreference;
        return System.Math.Clamp(width, MinInspectorWidth, Compact ? System.Math.Min(MaxInspectorWidth, CompactMaxInspectorWidth) : MaxInspectorWidth);
    }

    /// <summary>Set the user's sidebar width from the current tier's effective width (drag, keyboard or reset).</summary>
    public void SetSidebarWidth(double width)
    {
        if (!double.IsFinite(width)) return;
        double effectiveMax = Compact ? System.Math.Min(MaxSidebarWidth, CompactMaxSidebarWidth) : MaxSidebarWidth;
        double clamped = System.Math.Clamp(width, MinSidebarWidth, effectiveMax);
        SidebarWidthPreference = Compact
            ? ClampSidebarWidth(clamped * WideSidebarWidth / CompactSidebarWidth)
            : ClampSidebarWidth(clamped);
    }

    /// <summary>Set the user's inspector width from the current tier's effective width (drag, keyboard or reset).</summary>
    public void SetInspectorWidth(double width)
    {
        if (!double.IsFinite(width)) return;
        double effectiveMax = Compact ? System.Math.Min(MaxInspectorWidth, CompactMaxInspectorWidth) : MaxInspectorWidth;
        double clamped = System.Math.Clamp(width, MinInspectorWidth, effectiveMax);
        InspectorWidthPreference = Compact
            ? ClampInspectorWidth(clamped * WideInspectorWidth / CompactInspectorWidth)
            : ClampInspectorWidth(clamped);
    }

    /// <summary>Resize the sidebar by a delta (keyboard arrows); positive widens.</summary>
    public void ResizeSidebarBy(double delta) => SetSidebarWidth(SidebarWidth + delta);

    /// <summary>Resize the inspector by a delta (keyboard arrows); positive widens.</summary>
    public void ResizeInspectorBy(double delta) => SetInspectorWidth(InspectorWidth + delta);

    /// <summary>Reset the sidebar width preference to its default (double-click on the resize grip).</summary>
    public void ResetSidebarWidth() => SidebarWidthPreference = WideSidebarWidth;

    /// <summary>Reset the inspector width preference to its default (double-click on the resize grip).</summary>
    public void ResetInspectorWidth() => InspectorWidthPreference = WideInspectorWidth;

    /// <summary>Restore persisted preferences (missing JSON properties keep their defaults; widths are clamped).</summary>
    public void Load(AppSettings settings)
    {
        ScenePaneOpen = settings.ScenePaneOpen;
        InspectorPaneOpen = settings.InspectorPaneOpen;
        ToolbarVisible = settings.ToolbarVisible;
        SceneSectionOpen = settings.SceneSectionOpen;
        SceneToolsOpen = settings.SceneToolsOpen;
        PlantTreeSectionOpen = settings.PlantTreeSectionOpen;
        PlantLibrarySectionOpen = settings.PlantLibrarySectionOpen;
        MenuBarCollapsed = settings.MenuBarCollapsed;
        SidebarWidthPreference = ClampSidebarWidth(settings.SidebarWidth);
        InspectorWidthPreference = ClampInspectorWidth(settings.InspectorWidth);
    }

    /// <summary>Update the transient width tier; never touches user preferences (including pane widths and visibility).</summary>
    public void SetTier(WorkspaceWidthTier tier) => WidthTier = tier;

    /// <summary>Update the transient compact flag; never touches user preferences.</summary>
    public void SetCompact(bool compact) => WidthTier = compact ? WorkspaceWidthTier.Compact : WorkspaceWidthTier.Regular;

    public void SetScenePaneOpen(bool open)
    {
        if (open)
        {
            ScenePaneOpen = true;
            if (Compact) InspectorPaneOpen = false;
        }
        else
        {
            ScenePaneOpen = false;
        }
    }

    public void SetInspectorPaneOpen(bool open)
    {
        if (open)
        {
            InspectorPaneOpen = true;
            if (Compact) ScenePaneOpen = false;
        }
        else
        {
            InspectorPaneOpen = false;
        }
    }

    public void ToggleScenePane() => SetScenePaneOpen(!IsScenePaneVisible);
    public void ToggleInspectorPane() => SetInspectorPaneOpen(!IsInspectorPaneVisible);

    public void ToggleToolbar() => ToolbarVisible = !ToolbarVisible;
    public void ToggleSceneSection() => SceneSectionOpen = !SceneSectionOpen;
    public void ToggleSceneTools() => SceneToolsOpen = !SceneToolsOpen;
    public void TogglePlantTreeSection() => PlantTreeSectionOpen = !PlantTreeSectionOpen;
    public void TogglePlantLibrarySection() => PlantLibrarySectionOpen = !PlantLibrarySectionOpen;
    public void SetMenuBarCollapsed(bool collapsed) => MenuBarCollapsed = collapsed;

    /// <summary>Restore every preference to its default (expanded secondary surfaces, both panes open, default widths).</summary>
    public void Reset()
    {
        ScenePaneOpen = true;
        InspectorPaneOpen = true;
        ToolbarVisible = true;
        SceneSectionOpen = true;
        SceneToolsOpen = true;
        PlantTreeSectionOpen = true;
        PlantLibrarySectionOpen = true;
        MenuBarCollapsed = false;
        SidebarWidthPreference = WideSidebarWidth;
        InspectorWidthPreference = WideInspectorWidth;
    }
}
