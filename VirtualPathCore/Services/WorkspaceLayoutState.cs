namespace VirtualPathCore.Services;

/// <summary>
/// UI-free workspace layout preferences for the main window: side panes, toolbar, collapsible sidebar
/// sections and the top menu bar. User preferences are kept separate from the transient compact (narrow
/// window) behaviour so that resizing across the compact threshold never overwrites a manual choice.
/// </summary>
public sealed class WorkspaceLayoutState
{
    /// <summary>Windows narrower than this use the compact layout (narrower panes, hidden tagline, one pane at a time).</summary>
    public const double CompactWidthThreshold = 1080;

    public const double WideSidebarWidth = 264;
    public const double CompactSidebarWidth = 232;
    public const double WideInspectorWidth = 328;
    public const double CompactInspectorWidth = 300;
    /// <summary>Width of the slim expand rail shown at the left edge of the viewport while the sidebar is hidden.</summary>
    public const double SidebarRailWidth = 24;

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

    /// <summary>Transient: true while the window is narrower than <see cref="CompactWidthThreshold"/>.</summary>
    public bool Compact { get; private set; }

    // In compact mode both panes cannot fit side by side: when both are preferred open, both stay hidden
    // until the user opens one explicitly (which closes the other). Preferences are never mutated by resizing.
    private bool BothPreferredInCompact => Compact && ScenePaneOpen && InspectorPaneOpen;

    public bool IsScenePaneVisible => ScenePaneOpen && !BothPreferredInCompact;
    public bool IsInspectorPaneVisible => InspectorPaneOpen && !BothPreferredInCompact;

    public double SidebarWidth => Compact ? CompactSidebarWidth : WideSidebarWidth;
    public double InspectorWidth => Compact ? CompactInspectorWidth : WideInspectorWidth;
    /// <summary>Width of the expand rail column: visible only while the sidebar is hidden.</summary>
    public double SidebarRailColumnWidth => IsScenePaneVisible ? 0 : SidebarRailWidth;

    public static bool IsCompactWidth(double width) => width > 0 && width < CompactWidthThreshold;

    /// <summary>Restore persisted preferences (missing JSON properties keep their defaults).</summary>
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
    }

    /// <summary>Update the transient compact flag; never touches user preferences.</summary>
    public void SetCompact(bool compact) => Compact = compact;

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

    /// <summary>Restore every preference to its default (expanded secondary surfaces, both panes open).</summary>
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
    }
}
