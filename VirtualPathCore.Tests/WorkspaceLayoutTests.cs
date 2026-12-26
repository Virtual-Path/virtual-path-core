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

    // ---------- width tiers (compact / regular / wide) ----------

    [Theory]
    [InlineData(0, WorkspaceWidthTier.Regular)]
    [InlineData(-100, WorkspaceWidthTier.Regular)]
    [InlineData(double.NaN, WorkspaceWidthTier.Regular)]
    [InlineData(820, WorkspaceWidthTier.Compact)]
    [InlineData(1079.9, WorkspaceWidthTier.Compact)]
    [InlineData(1080, WorkspaceWidthTier.Regular)]
    [InlineData(1439.9, WorkspaceWidthTier.Regular)]
    [InlineData(1440, WorkspaceWidthTier.Wide)]
    [InlineData(2560, WorkspaceWidthTier.Wide)]
    public void TierForWidth_ClassifiesCompactRegularAndWide(double width, WorkspaceWidthTier expected)
    {
        Assert.Equal(expected, WorkspaceLayoutState.TierForWidth(width));
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(819, false)]
    [InlineData(1079, false)]
    [InlineData(1080, false)]
    [InlineData(1279, false)]
    [InlineData(1280, true)]
    [InlineData(1440, true)]
    [InlineData(1920, true)]
    [InlineData(double.NaN, false)]
    public void ShowTagline_OnlyWhenThereIsComfortableWidth(double width, bool expected)
    {
        Assert.Equal(expected, WorkspaceLayoutState.ShowTagline(width));
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(double.NaN, true)]
    [InlineData(820, false)]
    [InlineData(959, false)]
    [InlineData(960, true)]
    [InlineData(1080, true)]
    public void ShowTitleText_HiddenInTheNarrowestCompactWindows(double width, bool expected)
    {
        Assert.Equal(expected, WorkspaceLayoutState.ShowTitleText(width));
    }

    [Fact]
    public void TierChrome_DockHeightAndViewportPadding_FollowTheTier()
    {
        var layout = new WorkspaceLayoutState();
        Assert.Equal(WorkspaceWidthTier.Regular, layout.WidthTier);
        Assert.False(layout.Compact);
        Assert.False(layout.IsWideTier);
        Assert.Equal(WorkspaceLayoutState.RegularDockHeight, layout.TimelineDockHeight);
        Assert.Equal(WorkspaceLayoutState.RegularViewportPadding, layout.ViewportPadding);

        layout.SetTier(WorkspaceWidthTier.Compact);
        Assert.True(layout.Compact);
        Assert.Equal(WorkspaceLayoutState.CompactDockHeight, layout.TimelineDockHeight);
        Assert.Equal(WorkspaceLayoutState.CompactViewportPadding, layout.ViewportPadding);

        layout.SetTier(WorkspaceWidthTier.Wide);
        Assert.False(layout.Compact);
        Assert.True(layout.IsWideTier);
        Assert.Equal(WorkspaceWidthTier.Wide, layout.WidthTier);
        Assert.Equal(WorkspaceLayoutState.WideDockHeight, layout.TimelineDockHeight);
        Assert.Equal(WorkspaceLayoutState.WideViewportPadding, layout.ViewportPadding);
        Assert.True(WorkspaceLayoutState.CompactDockHeight < WorkspaceLayoutState.RegularDockHeight);
        Assert.True(WorkspaceLayoutState.RegularDockHeight < WorkspaceLayoutState.WideDockHeight);
    }

    [Fact]
    public void SetCompact_KeepsWorkingForExistingCallers_AndUpdatesTheTier()
    {
        var layout = new WorkspaceLayoutState();
        layout.SetCompact(true);
        Assert.Equal(WorkspaceWidthTier.Compact, layout.WidthTier);
        Assert.True(layout.Compact);
        layout.SetCompact(false);
        Assert.Equal(WorkspaceWidthTier.Regular, layout.WidthTier);
        Assert.False(layout.Compact);
    }

    // ---------- user-resizable pane widths ----------

    [Theory]
    [InlineData(0, 264)]
    [InlineData(-20, 264)]
    [InlineData(double.NaN, 264)]
    [InlineData(double.PositiveInfinity, 264)]
    [InlineData(50, 200)]
    [InlineData(200, 200)]
    [InlineData(300, 300)]
    [InlineData(440, 440)]
    [InlineData(900, 440)]
    public void ClampSidebarWidth_AppliesRangeAndDefaults(double input, double expected)
    {
        Assert.Equal(expected, WorkspaceLayoutState.ClampSidebarWidth(input), 3);
    }

    [Theory]
    [InlineData(0, 328)]
    [InlineData(-20, 328)]
    [InlineData(double.NaN, 328)]
    [InlineData(100, 240)]
    [InlineData(240, 240)]
    [InlineData(400, 400)]
    [InlineData(520, 520)]
    [InlineData(900, 520)]
    public void ClampInspectorWidth_AppliesRangeAndDefaults(double input, double expected)
    {
        Assert.Equal(expected, WorkspaceLayoutState.ClampInspectorWidth(input), 3);
    }

    [Fact]
    public void WidthDefaults_MatchTheRequestedSizes()
    {
        var layout = new WorkspaceLayoutState();
        Assert.Equal(264, WorkspaceLayoutState.WideSidebarWidth);
        Assert.Equal(328, WorkspaceLayoutState.WideInspectorWidth);
        Assert.Equal(200, WorkspaceLayoutState.MinSidebarWidth);
        Assert.Equal(440, WorkspaceLayoutState.MaxSidebarWidth);
        Assert.Equal(240, WorkspaceLayoutState.MinInspectorWidth);
        Assert.Equal(520, WorkspaceLayoutState.MaxInspectorWidth);
        Assert.Equal(264, layout.SidebarWidthPreference);
        Assert.Equal(328, layout.InspectorWidthPreference);
        Assert.Equal(264, layout.SidebarWidth);
        Assert.Equal(328, layout.InspectorWidth);
    }

    [Fact]
    public void SetSidebarWidth_ClampsInNormalTiers_AndPersistsThePreference()
    {
        var layout = new WorkspaceLayoutState();

        layout.SetSidebarWidth(50); // below minimum
        Assert.Equal(WorkspaceLayoutState.MinSidebarWidth, layout.SidebarWidth, 3);
        Assert.Equal(WorkspaceLayoutState.MinSidebarWidth, layout.SidebarWidthPreference, 3);

        layout.SetSidebarWidth(999); // above maximum
        Assert.Equal(WorkspaceLayoutState.MaxSidebarWidth, layout.SidebarWidth, 3);
        Assert.Equal(WorkspaceLayoutState.MaxSidebarWidth, layout.SidebarWidthPreference, 3);

        layout.SetSidebarWidth(312.4);
        Assert.Equal(312.4, layout.SidebarWidth, 3);
        Assert.Equal(312.4, layout.SidebarWidthPreference, 3);

        layout.SetSidebarWidth(double.NaN); // ignored
        Assert.Equal(312.4, layout.SidebarWidth, 3);
    }

    [Fact]
    public void SetInspectorWidth_ClampsInNormalTiers_AndPersistsThePreference()
    {
        var layout = new WorkspaceLayoutState();

        layout.SetInspectorWidth(10);
        Assert.Equal(WorkspaceLayoutState.MinInspectorWidth, layout.InspectorWidth, 3);
        layout.SetInspectorWidth(1000);
        Assert.Equal(WorkspaceLayoutState.MaxInspectorWidth, layout.InspectorWidth, 3);
        layout.SetInspectorWidth(400);
        Assert.Equal(400, layout.InspectorWidth, 3);
        Assert.Equal(400, layout.InspectorWidthPreference, 3);
        layout.SetInspectorWidth(double.PositiveInfinity);
        Assert.Equal(400, layout.InspectorWidth, 3);
    }

    [Fact]
    public void CompactTier_ScalesThePreferredWidths_AndMapsDraggedWidthsBack()
    {
        var layout = new WorkspaceLayoutState();
        layout.SetTier(WorkspaceWidthTier.Compact);
        // Defaults keep the historical compact sizes.
        Assert.Equal(WorkspaceLayoutState.CompactSidebarWidth, layout.SidebarWidth, 3);
        Assert.Equal(WorkspaceLayoutState.CompactInspectorWidth, layout.InspectorWidth, 3);

        // A compact drag sets the effective compact width; the stored preference is unscaled for normal tiers.
        layout.SetSidebarWidth(300);
        Assert.Equal(300, layout.SidebarWidth, 3);
        Assert.Equal(300 * WorkspaceLayoutState.WideSidebarWidth / WorkspaceLayoutState.CompactSidebarWidth, layout.SidebarWidthPreference, 3);

        layout.SetTier(WorkspaceWidthTier.Regular);
        Assert.Equal(300 * WorkspaceLayoutState.WideSidebarWidth / WorkspaceLayoutState.CompactSidebarWidth, layout.SidebarWidth, 3);

        layout.SetTier(WorkspaceWidthTier.Compact);
        Assert.Equal(300, layout.SidebarWidth, 3);

        // Compact clamps: minimum stays 200, maximum is the compact cap (360 / 380).
        layout.SetSidebarWidth(50);
        Assert.Equal(WorkspaceLayoutState.MinSidebarWidth, layout.SidebarWidth, 3);
        layout.SetSidebarWidth(999);
        Assert.Equal(WorkspaceLayoutState.CompactMaxSidebarWidth, layout.SidebarWidth, 3);
        layout.SetInspectorWidth(999);
        Assert.Equal(WorkspaceLayoutState.CompactMaxInspectorWidth, layout.InspectorWidth, 3);
        layout.SetInspectorWidth(50);
        Assert.Equal(WorkspaceLayoutState.MinInspectorWidth, layout.InspectorWidth, 3);
    }

    [Fact]
    public void WidePreference_IsClampedWhenEnteringCompactTier()
    {
        var layout = new WorkspaceLayoutState();
        layout.SetSidebarWidth(WorkspaceLayoutState.MaxSidebarWidth); // 440
        layout.SetInspectorWidth(WorkspaceLayoutState.MaxInspectorWidth); // 520
        layout.SetTier(WorkspaceWidthTier.Compact);
        // 440 * 232 / 264 ≈ 386.7 → capped at 360; 520 * 300 / 328 ≈ 475.6 → capped at 380.
        Assert.Equal(WorkspaceLayoutState.CompactMaxSidebarWidth, layout.SidebarWidth, 3);
        Assert.Equal(WorkspaceLayoutState.CompactMaxInspectorWidth, layout.InspectorWidth, 3);
        // The stored preferences are untouched by entering compact.
        Assert.Equal(WorkspaceLayoutState.MaxSidebarWidth, layout.SidebarWidthPreference, 3);
        Assert.Equal(WorkspaceLayoutState.MaxInspectorWidth, layout.InspectorWidthPreference, 3);

        layout.SetTier(WorkspaceWidthTier.Wide);
        Assert.Equal(WorkspaceLayoutState.MaxSidebarWidth, layout.SidebarWidth, 3);
        Assert.Equal(WorkspaceLayoutState.MaxInspectorWidth, layout.InspectorWidth, 3);
    }

    [Fact]
    public void ResizeBy_AndResetWidths_WorkInEveryTier()
    {
        var layout = new WorkspaceLayoutState();
        layout.ResizeSidebarBy(WorkspaceLayoutState.ResizeKeyboardStep);
        Assert.Equal(264 + WorkspaceLayoutState.ResizeKeyboardStep, layout.SidebarWidth, 3);
        layout.ResizeSidebarBy(WorkspaceLayoutState.ResizeKeyboardStep);
        Assert.Equal(264 + 2 * WorkspaceLayoutState.ResizeKeyboardStep, layout.SidebarWidth, 3);
        layout.ResizeSidebarBy(-1000);
        Assert.Equal(WorkspaceLayoutState.MinSidebarWidth, layout.SidebarWidth, 3);

        layout.ResizeInspectorBy(-WorkspaceLayoutState.ResizeKeyboardStep);
        Assert.Equal(328 - WorkspaceLayoutState.ResizeKeyboardStep, layout.InspectorWidth, 3);
        layout.ResizeInspectorBy(1000);
        Assert.Equal(WorkspaceLayoutState.MaxInspectorWidth, layout.InspectorWidth, 3);

        layout.SetTier(WorkspaceWidthTier.Compact);
        layout.ResetSidebarWidth();
        layout.ResetInspectorWidth();
        Assert.Equal(WorkspaceLayoutState.CompactSidebarWidth, layout.SidebarWidth, 3);
        Assert.Equal(WorkspaceLayoutState.CompactInspectorWidth, layout.InspectorWidth, 3);
        layout.SetTier(WorkspaceWidthTier.Regular);
        Assert.Equal(WorkspaceLayoutState.WideSidebarWidth, layout.SidebarWidth, 3);
        Assert.Equal(WorkspaceLayoutState.WideInspectorWidth, layout.InspectorWidth, 3);
    }

    [Fact]
    public void TierChanges_NeverOverwritePanesOrResizedWidths()
    {
        var layout = new WorkspaceLayoutState();
        layout.SetSidebarWidth(340);
        layout.SetInspectorWidth(420);
        layout.ToggleScenePane(); // user closes the sidebar

        layout.SetTier(WorkspaceWidthTier.Compact);
        Assert.False(layout.IsScenePaneVisible);
        Assert.True(layout.IsInspectorPaneVisible);
        layout.SetTier(WorkspaceWidthTier.Wide);
        Assert.False(layout.ScenePaneOpen);
        Assert.False(layout.IsScenePaneVisible);
        Assert.True(layout.IsInspectorPaneVisible);
        Assert.Equal(340, layout.SidebarWidth, 3);
        Assert.Equal(420, layout.InspectorWidth, 3);
    }

    [Fact]
    public void Load_RestoresAndClampsResizedWidths()
    {
        var settings = new AppSettings { SidebarWidth = 310, InspectorWidth = 400 };
        var layout = new WorkspaceLayoutState();
        layout.Load(settings);
        Assert.Equal(310, layout.SidebarWidthPreference, 3);
        Assert.Equal(400, layout.InspectorWidthPreference, 3);
        Assert.Equal(310, layout.SidebarWidth, 3);
        Assert.Equal(400, layout.InspectorWidth, 3);

        // Corrupt / out-of-range persisted values are clamped, invalid ones fall back to the defaults.
        layout.Load(new AppSettings { SidebarWidth = 5000, InspectorWidth = 10 });
        Assert.Equal(WorkspaceLayoutState.MaxSidebarWidth, layout.SidebarWidthPreference, 3);
        Assert.Equal(WorkspaceLayoutState.MinInspectorWidth, layout.InspectorWidthPreference, 3);
        layout.Load(new AppSettings { SidebarWidth = double.NaN, InspectorWidth = 0 });
        Assert.Equal(WorkspaceLayoutState.WideSidebarWidth, layout.SidebarWidthPreference, 3);
        Assert.Equal(WorkspaceLayoutState.WideInspectorWidth, layout.InspectorWidthPreference, 3);
    }

    [Fact]
    public void Reset_RestoresDefaultPaneWidths()
    {
        var layout = new WorkspaceLayoutState();
        layout.SetSidebarWidth(380);
        layout.SetInspectorWidth(480);
        layout.Reset();
        Assert.Equal(WorkspaceLayoutState.WideSidebarWidth, layout.SidebarWidthPreference, 3);
        Assert.Equal(WorkspaceLayoutState.WideInspectorWidth, layout.InspectorWidthPreference, 3);
        Assert.Equal(WorkspaceLayoutState.WideSidebarWidth, layout.SidebarWidth, 3);
        Assert.Equal(WorkspaceLayoutState.WideInspectorWidth, layout.InspectorWidth, 3);
    }

    [Fact]
    public void AppSettings_PaneWidthDefaults_Are264And328()
    {
        var settings = new AppSettings();
        Assert.Equal(264, settings.SidebarWidth);
        Assert.Equal(328, settings.InspectorWidth);
    }

    [Fact]
    public void LegacySettingsJson_WithoutPaneWidths_KeepsDefaultWidths()
    {
        const string legacy = """
        {
          "Language": "en-US",
          "HasWindowLayout": true,
          "ScenePaneOpen": true,
          "InspectorPaneOpen": true
        }
        """;
        var settings = JsonSerializer.Deserialize<AppSettings>(legacy)!;
        Assert.Equal(264, settings.SidebarWidth);
        Assert.Equal(328, settings.InspectorWidth);
        var layout = new WorkspaceLayoutState();
        layout.Load(settings);
        Assert.Equal(264, layout.SidebarWidth, 3);
        Assert.Equal(328, layout.InspectorWidth, 3);
    }

    [Fact]
    public void SettingsService_RoundTripsResizedPaneWidths_AndResetRestoresDefaults()
    {
        string dir = Path.Combine(Path.GetTempPath(), "vp-settings-tests-" + Guid.NewGuid().ToString("N"));
        string file = Path.Combine(dir, "settings.json");
        try
        {
            var service = new SettingsService(file);
            var layout = new WorkspaceLayoutState();
            layout.SetSidebarWidth(352);
            layout.SetInspectorWidth(416);
            service.SaveWorkspaceLayout(layout, activeSidebarTab: 0);

            var reloaded = new SettingsService(file);
            var restored = new WorkspaceLayoutState();
            restored.Load(reloaded.Current);
            // Compact is transient and was not active while saving, so the exact widths round-trip.
            Assert.Equal(352, restored.SidebarWidthPreference, 3);
            Assert.Equal(416, restored.InspectorWidthPreference, 3);
            Assert.Equal(352, restored.SidebarWidth, 3);
            Assert.Equal(416, restored.InspectorWidth, 3);
            Assert.Equal(352, reloaded.Current.SidebarWidth, 3);
            Assert.Equal(416, reloaded.Current.InspectorWidth, 3);

            // Reset Window Layout puts both pane widths back to their defaults.
            reloaded.ResetWindowLayout();
            var afterReset = new SettingsService(file);
            var resetLayout = new WorkspaceLayoutState();
            resetLayout.Load(afterReset.Current);
            Assert.Equal(WorkspaceLayoutState.WideSidebarWidth, resetLayout.SidebarWidth, 3);
            Assert.Equal(WorkspaceLayoutState.WideInspectorWidth, resetLayout.InspectorWidth, 3);
            Assert.Equal(WorkspaceLayoutState.WideSidebarWidth, afterReset.Current.SidebarWidth, 3);
            Assert.Equal(WorkspaceLayoutState.WideInspectorWidth, afterReset.Current.InspectorWidth, 3);
        }
        finally
        {
            try { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void SettingsService_SaveWorkspaceLayout_ClampsOutOfRangeWidths()
    {
        string dir = Path.Combine(Path.GetTempPath(), "vp-settings-tests-" + Guid.NewGuid().ToString("N"));
        string file = Path.Combine(dir, "settings.json");
        try
        {
            var service = new SettingsService(file);
            var layout = new WorkspaceLayoutState();
            // Simulate a hand-edited / corrupt settings value and ensure saving re-clamps to the supported range.
            service.Current.SidebarWidth = 5000;
            service.Current.InspectorWidth = 1;
            layout.Load(service.Current);
            service.SaveWorkspaceLayout(layout, activeSidebarTab: 0);
            var reloaded = new SettingsService(file);
            Assert.Equal(WorkspaceLayoutState.MaxSidebarWidth, reloaded.Current.SidebarWidth, 3);
            Assert.Equal(WorkspaceLayoutState.MinInspectorWidth, reloaded.Current.InspectorWidth, 3);
        }
        finally
        {
            try { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); } catch { }
        }
    }
}
