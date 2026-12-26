using System;
using System.IO;
using System.Text.Json;
using VirtualPathCore.Services;

namespace VirtualPathCore.Tests;

public class WorkspaceLayoutTests
{
    // ---------- defaults ----------

    [Fact]
    public void Defaults_ShowBothPanesToolbarSections_AndExpandedMenu()
    {
        var layout = new WorkspaceLayoutState();
        Assert.True(layout.ScenePaneOpen);
        Assert.True(layout.InspectorPaneOpen);
        Assert.True(layout.IsScenePaneVisible);
        Assert.True(layout.IsInspectorPaneVisible);
        Assert.True(layout.ToolbarVisible);
        Assert.True(layout.SceneSectionOpen);
        Assert.True(layout.SceneToolsOpen);
        Assert.True(layout.PlantTreeSectionOpen);
        Assert.True(layout.PlantLibrarySectionOpen);
        Assert.False(layout.MenuBarCollapsed);
        Assert.False(layout.Compact);
        Assert.Equal(0, layout.SidebarRailColumnWidth);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1079, true)]
    [InlineData(1079.9, true)]
    [InlineData(1080, false)]
    [InlineData(1600, false)]
    public void IsCompactWidth_UsesThreshold(double width, bool expected)
    {
        Assert.Equal(expected, WorkspaceLayoutState.IsCompactWidth(width));
    }

    // ---------- responsive behaviour keeps user preferences ----------

    [Fact]
    public void ManualCloseWhileWide_SurvivesShrinkAndGrow()
    {
        var layout = new WorkspaceLayoutState();
        layout.ToggleScenePane(); // user closes the sidebar while wide
        Assert.False(layout.ScenePaneOpen);
        Assert.False(layout.IsScenePaneVisible);
        Assert.True(layout.IsInspectorPaneVisible);

        // Shrink below the compact threshold: the inspector stays (the only preferred pane), nothing reopens.
        layout.SetCompact(true);
        Assert.False(layout.IsScenePaneVisible);
        Assert.True(layout.IsInspectorPaneVisible);

        // Grow again: the sidebar must stay closed — resizing never forces panes open.
        layout.SetCompact(false);
        Assert.False(layout.ScenePaneOpen);
        Assert.False(layout.IsScenePaneVisible);
        Assert.True(layout.IsInspectorPaneVisible);
    }

    [Fact]
    public void BothPanesPreferred_HideInCompact_AndReturnWhenWideAgain()
    {
        var layout = new WorkspaceLayoutState();
        layout.SetCompact(true);
        Assert.False(layout.IsScenePaneVisible);
        Assert.False(layout.IsInspectorPaneVisible);
        // Preferences were not overwritten by entering compact.
        Assert.True(layout.ScenePaneOpen);
        Assert.True(layout.InspectorPaneOpen);

        layout.SetCompact(false);
        Assert.True(layout.IsScenePaneVisible);
        Assert.True(layout.IsInspectorPaneVisible);
    }

    [Fact]
    public void CompactToggle_OpensRequestedPane_AndSwapsOutTheOther()
    {
        var layout = new WorkspaceLayoutState();
        layout.SetCompact(true); // both preferred -> both hidden

        layout.ToggleScenePane();
        Assert.True(layout.IsScenePaneVisible);
        Assert.False(layout.IsInspectorPaneVisible);

        // Opening the inspector in compact closes the scene pane (only one fits).
        layout.ToggleInspectorPane();
        Assert.True(layout.IsInspectorPaneVisible);
        Assert.False(layout.IsScenePaneVisible);

        // Widening later keeps the compact choice (scene closed, inspector open).
        layout.SetCompact(false);
        Assert.False(layout.IsScenePaneVisible);
        Assert.True(layout.IsInspectorPaneVisible);
    }

    [Fact]
    public void Compact_ClosingTheOnlyVisiblePane_DoesNotPopTheOtherOpen()
    {
        var layout = new WorkspaceLayoutState();
        layout.SetCompact(true);
        layout.SetScenePaneOpen(true); // prefs: scene true, inspector false
        Assert.True(layout.IsScenePaneVisible);
        Assert.False(layout.IsInspectorPaneVisible);

        layout.SetScenePaneOpen(false);
        Assert.False(layout.IsScenePaneVisible);
        Assert.False(layout.IsInspectorPaneVisible);
    }

    [Fact]
    public void Compact_PreferredSinglePane_StaysOpenWhenShrinking()
    {
        var layout = new WorkspaceLayoutState();
        layout.SetInspectorPaneOpen(false); // wide: scene only
        layout.SetCompact(true);
        Assert.True(layout.IsScenePaneVisible);
        Assert.False(layout.IsInspectorPaneVisible);
        Assert.Equal(WorkspaceLayoutState.CompactSidebarWidth, layout.SidebarWidth);
        Assert.Equal(WorkspaceLayoutState.CompactInspectorWidth, layout.InspectorWidth);

        layout.SetCompact(false);
        Assert.Equal(WorkspaceLayoutState.WideSidebarWidth, layout.SidebarWidth);
        Assert.Equal(WorkspaceLayoutState.WideInspectorWidth, layout.InspectorWidth);
    }

    [Fact]
    public void SidebarRailColumn_IsShownOnlyWhileTheSidebarIsHidden()
    {
        var layout = new WorkspaceLayoutState();
        Assert.Equal(0, layout.SidebarRailColumnWidth);
        layout.ToggleScenePane();
        Assert.Equal(WorkspaceLayoutState.SidebarRailWidth, layout.SidebarRailColumnWidth);
        layout.ToggleScenePane();
        Assert.Equal(0, layout.SidebarRailColumnWidth);
    }

    [Fact]
    public void SecondarySurfaces_ToggleIndependently()
    {
        var layout = new WorkspaceLayoutState();
        layout.ToggleToolbar();
        layout.ToggleSceneSection();
        layout.ToggleSceneTools();
        layout.TogglePlantTreeSection();
        layout.TogglePlantLibrarySection();
        layout.SetMenuBarCollapsed(true);

        Assert.False(layout.ToolbarVisible);
        Assert.False(layout.SceneSectionOpen);
        Assert.False(layout.SceneToolsOpen);
        Assert.False(layout.PlantTreeSectionOpen);
        Assert.False(layout.PlantLibrarySectionOpen);
        Assert.True(layout.MenuBarCollapsed);

        layout.ToggleToolbar();
        layout.ToggleSceneSection();
        layout.ToggleSceneTools();
        layout.TogglePlantTreeSection();
        layout.TogglePlantLibrarySection();
        layout.SetMenuBarCollapsed(false);
        Assert.True(layout.ToolbarVisible);
        Assert.True(layout.SceneSectionOpen);
        Assert.True(layout.SceneToolsOpen);
        Assert.True(layout.PlantTreeSectionOpen);
        Assert.True(layout.PlantLibrarySectionOpen);
        Assert.False(layout.MenuBarCollapsed);
    }

    [Fact]
    public void Reset_RestoresEveryPreference_WithoutChangingCompactFlag()
    {
        var layout = new WorkspaceLayoutState();
        layout.SetCompact(true);
        layout.ToggleScenePane();
        layout.ToggleInspectorPane();
        layout.ToggleToolbar();
        layout.ToggleSceneSection();
        layout.ToggleSceneTools();
        layout.TogglePlantTreeSection();
        layout.TogglePlantLibrarySection();
        layout.SetMenuBarCollapsed(true);

        layout.Reset();

        Assert.True(layout.ScenePaneOpen);
        Assert.True(layout.InspectorPaneOpen);
        Assert.True(layout.ToolbarVisible);
        Assert.True(layout.SceneSectionOpen);
        Assert.True(layout.SceneToolsOpen);
        Assert.True(layout.PlantTreeSectionOpen);
        Assert.True(layout.PlantLibrarySectionOpen);
        Assert.False(layout.MenuBarCollapsed);
        Assert.True(layout.Compact);
    }

    [Fact]
    public void Load_RestoresPersistedPreferences()
    {
        var settings = new AppSettings
        {
            ScenePaneOpen = false,
            InspectorPaneOpen = true,
            ToolbarVisible = false,
            SceneSectionOpen = false,
            SceneToolsOpen = false,
            PlantTreeSectionOpen = false,
            PlantLibrarySectionOpen = false,
            MenuBarCollapsed = true
        };
        var layout = new WorkspaceLayoutState();
        layout.Load(settings);

        Assert.False(layout.ScenePaneOpen);
        Assert.True(layout.InspectorPaneOpen);
        Assert.False(layout.ToolbarVisible);
        Assert.False(layout.SceneSectionOpen);
        Assert.False(layout.SceneToolsOpen);
        Assert.False(layout.PlantTreeSectionOpen);
        Assert.False(layout.PlantLibrarySectionOpen);
        Assert.True(layout.MenuBarCollapsed);
    }

    // ---------- settings model defaults & backward compatibility ----------

    [Fact]
    public void AppSettings_WorkspaceDefaults_AreExpanded()
    {
        var settings = new AppSettings();
        Assert.True(settings.ToolbarVisible);
        Assert.True(settings.SceneSectionOpen);
        Assert.True(settings.SceneToolsOpen);
        Assert.True(settings.PlantTreeSectionOpen);
        Assert.True(settings.PlantLibrarySectionOpen);
        Assert.False(settings.MenuBarCollapsed);
        Assert.Equal(0, settings.ActiveSidebarTab);
    }

    [Fact]
    public void LegacySettingsJson_WithoutWorkspaceFields_KeepsDefaults()
    {
        // settings.json written before the workspace-collapse fields existed.
        const string legacy = """
        {
          "Language": "zh-CN",
          "Theme": "Dark",
          "HasWindowLayout": true,
          "WindowWidth": 1521.6,
          "WindowHeight": 800,
          "IsMaximized": true,
          "ScenePaneOpen": false,
          "InspectorPaneOpen": true
        }
        """;
        var settings = JsonSerializer.Deserialize<AppSettings>(legacy)!;
        Assert.False(settings.ScenePaneOpen);
        Assert.True(settings.InspectorPaneOpen);
        // New fields fall back to their defaults instead of false / 0 surprises.
        Assert.True(settings.ToolbarVisible);
        Assert.True(settings.SceneSectionOpen);
        Assert.True(settings.SceneToolsOpen);
        Assert.True(settings.PlantTreeSectionOpen);
        Assert.True(settings.PlantLibrarySectionOpen);
        Assert.False(settings.MenuBarCollapsed);
        Assert.Equal(0, settings.ActiveSidebarTab);
        Assert.Equal("zh-CN", settings.Language);
    }

    [Fact]
    public void SettingsService_RoundTripsWorkspaceLayout_AndResetRestoresDefaults()
    {
        string dir = Path.Combine(Path.GetTempPath(), "vp-settings-tests-" + Guid.NewGuid().ToString("N"));
        string file = Path.Combine(dir, "settings.json");
        try
        {
            var service = new SettingsService(file);
            var layout = new WorkspaceLayoutState();
            layout.ToggleScenePane();          // scene closed
            layout.SetCompact(true);           // transient flag must not be persisted
            layout.ToggleToolbar();            // toolbar collapsed
            layout.ToggleSceneSection();
            layout.ToggleSceneTools();
            layout.TogglePlantTreeSection();
            layout.TogglePlantLibrarySection();
            layout.SetMenuBarCollapsed(true);
            service.SaveWindowLayout(100, 120, 1300, 820, isMaximized: false, layout.ScenePaneOpen, layout.InspectorPaneOpen);
            service.SaveWorkspaceLayout(layout, activeSidebarTab: 1);

            // A fresh service (next app start) restores every preference.
            var reloaded = new SettingsService(file);
            var restored = new WorkspaceLayoutState();
            restored.Load(reloaded.Current);
            Assert.False(restored.ScenePaneOpen);
            Assert.True(restored.InspectorPaneOpen);
            Assert.False(restored.ToolbarVisible);
            Assert.False(restored.SceneSectionOpen);
            Assert.False(restored.SceneToolsOpen);
            Assert.False(restored.PlantTreeSectionOpen);
            Assert.False(restored.PlantLibrarySectionOpen);
            Assert.True(restored.MenuBarCollapsed);
            Assert.Equal(1, reloaded.Current.ActiveSidebarTab);
            Assert.Equal(100, reloaded.Current.WindowX);
            Assert.Equal(120, reloaded.Current.WindowY);
            Assert.Equal(1300, reloaded.Current.WindowWidth);
            Assert.Equal(820, reloaded.Current.WindowHeight);
            Assert.False(reloaded.Current.IsMaximized);
            Assert.True(reloaded.Current.HasWindowLayout);
            // Compact is derived at runtime, never persisted as a preference.
            Assert.False(restored.Compact);

            // Reset Window Layout restores the expanded defaults and clears the saved bounds.
            reloaded.ResetWindowLayout();
            var afterReset = new SettingsService(file);
            var resetLayout = new WorkspaceLayoutState();
            resetLayout.Load(afterReset.Current);
            Assert.True(resetLayout.ScenePaneOpen);
            Assert.True(resetLayout.InspectorPaneOpen);
            Assert.True(resetLayout.ToolbarVisible);
            Assert.True(resetLayout.SceneSectionOpen);
            Assert.True(resetLayout.SceneToolsOpen);
            Assert.True(resetLayout.PlantTreeSectionOpen);
            Assert.True(resetLayout.PlantLibrarySectionOpen);
            Assert.False(resetLayout.MenuBarCollapsed);
            Assert.Equal(0, afterReset.Current.ActiveSidebarTab);
            Assert.False(afterReset.Current.HasWindowLayout);
            Assert.Null(afterReset.Current.WindowX);
            Assert.True(afterReset.Current.IsMaximized);
        }
        finally
        {
            try { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); } catch { }
        }
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(0, 0)]
    [InlineData(7, 0)]
    [InlineData(-3, 0)]
    public void SettingsService_ActiveSidebarTab_OnlyThePlantTabValueSelectsPlant(int saved, int expected)
    {
        string dir = Path.Combine(Path.GetTempPath(), "vp-settings-tests-" + Guid.NewGuid().ToString("N"));
        string file = Path.Combine(dir, "settings.json");
        try
        {
            var service = new SettingsService(file);
            service.SaveWorkspaceLayout(new WorkspaceLayoutState(), activeSidebarTab: saved);
            Assert.Equal(expected, new SettingsService(file).Current.ActiveSidebarTab);
        }
        finally
        {
            try { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); } catch { }
        }
    }
}
