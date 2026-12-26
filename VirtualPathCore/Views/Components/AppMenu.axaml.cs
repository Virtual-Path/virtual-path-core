using Avalonia.Controls;
using Avalonia.Interactivity;
using System;

namespace VirtualPathCore.Views.Components
{
    public partial class AppMenu : UserControl
    {
        public event EventHandler<RoutedEventArgs>? ToggleSidebarClicked;
        public event EventHandler<RoutedEventArgs>? ToggleDockClicked;
        public event EventHandler<RoutedEventArgs>? ToggleToolbarClicked;
        public event EventHandler<RoutedEventArgs>? VirtualCameraClicked;
        public event EventHandler<RoutedEventArgs>? IndustrialSceneClicked;
        public event EventHandler<RoutedEventArgs>? NodeGraphClicked;
        public event EventHandler<RoutedEventArgs>? SettingsClicked;
        public event EventHandler<RoutedEventArgs>? AboutClicked;
        public event EventHandler<RoutedEventArgs>? ResetLayoutClicked;
        public event EventHandler<RoutedEventArgs>? PlantPanelClicked;

        public AppMenu()
        {
            InitializeComponent();
        }

        private void ToggleSidebar(object? sender, RoutedEventArgs e) => ToggleSidebarClicked?.Invoke(this, e);

        private void ToggleDock(object? sender, RoutedEventArgs e) => ToggleDockClicked?.Invoke(this, e);

        private void ToggleToolbar(object? sender, RoutedEventArgs e) => ToggleToolbarClicked?.Invoke(this, e);

        private void OpenVirtualCamera(object? sender, RoutedEventArgs e) => VirtualCameraClicked?.Invoke(this, e);

        private void OpenIndustrialScene(object? sender, RoutedEventArgs e) => IndustrialSceneClicked?.Invoke(this, e);

        private void OpenNodeGraph(object? sender, RoutedEventArgs e) => NodeGraphClicked?.Invoke(this, e);

        private void OpenSettings(object? sender, RoutedEventArgs e) => SettingsClicked?.Invoke(this, e);

        private void OpenAbout(object? sender, RoutedEventArgs e) => AboutClicked?.Invoke(this, e);

        private void ResetLayout(object? sender, RoutedEventArgs e) => ResetLayoutClicked?.Invoke(this, e);

        private void OpenPlantPanel(object? sender, RoutedEventArgs e) => PlantPanelClicked?.Invoke(this, e);
    }
}
