using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using System;
using VirtualPathCore.Helpers;
using VirtualPathCore.Services;

namespace VirtualPathCore.Views.Components
{
    public partial class AppMenu : UserControl
    {
        private readonly MenuFlyout _collapsedFlyout;
        private bool _menuCollapsed;
        private bool _languageSubscribed;

        public event EventHandler<RoutedEventArgs>? ToggleSidebarClicked;
        public event EventHandler<RoutedEventArgs>? ToggleDockClicked;
        public event EventHandler<RoutedEventArgs>? ToggleToolbarClicked;
        public event EventHandler<RoutedEventArgs>? VirtualCameraClicked;
        public event EventHandler<RoutedEventArgs>? IndustrialSceneClicked;
        public event EventHandler<RoutedEventArgs>? PlcSimulationClicked;
        public event EventHandler<RoutedEventArgs>? NodeGraphClicked;
        public event EventHandler<RoutedEventArgs>? SettingsClicked;
        public event EventHandler<RoutedEventArgs>? AboutClicked;
        public event EventHandler<RoutedEventArgs>? ResetLayoutClicked;
        public event EventHandler<RoutedEventArgs>? PlantPanelClicked;

        /// <summary>Raised when the menu bar is collapsed or expanded by the user (not for the initial state).</summary>
        public event EventHandler? MenuCollapsedChanged;

        /// <summary>True while the full text menu is collapsed into the compact hamburger button.</summary>
        public bool IsMenuCollapsed => _menuCollapsed;

        public AppMenu()
        {
            InitializeComponent();
            _collapsedFlyout = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
            AttachedToVisualTree += (_, _) =>
            {
                if (_languageSubscribed) return;
                LocalizationService.Instance.LanguageChanged += OnLanguageChanged;
                _languageSubscribed = true;
            };
            DetachedFromVisualTree += (_, _) =>
            {
                if (!_languageSubscribed) return;
                LocalizationService.Instance.LanguageChanged -= OnLanguageChanged;
                _languageSubscribed = false;
            };
            UpdateMenuChrome();
        }

        /// <summary>Collapse the text menu bar into a hamburger button, or expand it again.</summary>
        public void SetMenuCollapsed(bool collapsed)
        {
            if (_menuCollapsed == collapsed)
            {
                UpdateMenuChrome();
                return;
            }
            _menuCollapsed = collapsed;
            UpdateMenuChrome();
            MenuCollapsedChanged?.Invoke(this, EventArgs.Empty);
        }

        private void OnLanguageChanged() => UpdateMenuChrome();

        private void UpdateMenuChrome()
        {
            if (TopMenu == null) return;
            TopMenu.IsVisible = !_menuCollapsed;
            MenuCollapseButton.IsVisible = !_menuCollapsed;
            MenuHamburgerButton.IsVisible = _menuCollapsed;
            MenuExpandButton.IsVisible = _menuCollapsed;

            var L = LocalizationService.Instance;
            string toggleKey = _menuCollapsed ? "MenuExpandMenuBar" : "MenuCollapseMenuBar";
            ViewMenuCollapseItem.Header = L[toggleKey];
            WindowMenuCollapseItem.Header = L[toggleKey];
            SetLabel(MenuCollapseButton, L["TipMenuCollapse"]);
            SetLabel(MenuHamburgerButton, L["TipMenuOpen"]);
            SetLabel(MenuExpandButton, L["TipMenuExpand"]);
        }

        private static void SetLabel(Control control, string text)
        {
            ToolTip.SetTip(control, text);
            AutomationProperties.SetName(control, text);
        }

        private void CollapseMenuClick(object? sender, RoutedEventArgs e) => SetMenuCollapsed(true);

        private void ExpandMenuClick(object? sender, RoutedEventArgs e) => SetMenuCollapsed(false);

        private void ToggleMenuCollapsed(object? sender, RoutedEventArgs e) => SetMenuCollapsed(!_menuCollapsed);

        private void OpenHamburgerMenu(object? sender, RoutedEventArgs e)
        {
            // Rebuild from the live expanded menu right before opening so headers (language), commands,
            // enabled states and the collapse/expand label always match the current state.
            MenuCloner.Populate(_collapsedFlyout.Items, TopMenu.Items);
            _collapsedFlyout.ShowAt(MenuHamburgerButton);
        }

        private void ToggleSidebar(object? sender, RoutedEventArgs e) => ToggleSidebarClicked?.Invoke(this, e);

        private void ToggleDock(object? sender, RoutedEventArgs e) => ToggleDockClicked?.Invoke(this, e);

        private void ToggleToolbar(object? sender, RoutedEventArgs e) => ToggleToolbarClicked?.Invoke(this, e);

        private void OpenVirtualCamera(object? sender, RoutedEventArgs e) => VirtualCameraClicked?.Invoke(this, e);

        private void OpenIndustrialScene(object? sender, RoutedEventArgs e) => IndustrialSceneClicked?.Invoke(this, e);

        private void OpenPlcSimulation(object? sender, RoutedEventArgs e) => PlcSimulationClicked?.Invoke(this, e);

        private void OpenNodeGraph(object? sender, RoutedEventArgs e) => NodeGraphClicked?.Invoke(this, e);

        private void OpenSettings(object? sender, RoutedEventArgs e) => SettingsClicked?.Invoke(this, e);

        private void OpenAbout(object? sender, RoutedEventArgs e) => AboutClicked?.Invoke(this, e);

        private void ResetLayout(object? sender, RoutedEventArgs e) => ResetLayoutClicked?.Invoke(this, e);

        private void OpenPlantPanel(object? sender, RoutedEventArgs e) => PlantPanelClicked?.Invoke(this, e);
    }
}
