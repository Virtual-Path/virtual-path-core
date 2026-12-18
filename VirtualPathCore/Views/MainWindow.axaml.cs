using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using VirtualPathCore.Services;
using VirtualPathCore.ViewModels;

namespace VirtualPathCore.Views
{
    public partial class MainWindow : Window
    {
        private Action? _rendererReadyCallback;
        private SceneObjectViewModel? _dragCandidate;
        private Point _dragStart;
        private bool _dragging;
        private bool _scenePaneOpen = true;
        private bool _inspectorPaneOpen = true;
        private bool _compactLayout;

        public MainWindow()
        {
            InitializeComponent();
            UpdateMaximizeButton();
            UpdateTitleBarInsets();

            KeyDown += OnKeyDown;
            SizeChanged += MainWindow_SizeChanged;
            Opened += (_, _) => ApplyResponsiveLayout(initial: true);
            LocalizationService.Instance.LanguageChanged += UpdateMaximizeButton;
            Closed += (_, _) => LocalizationService.Instance.LanguageChanged -= UpdateMaximizeButton;

            MainViewControl.RendererReady += NotifyRendererReady;
            if (MainViewControl.IsRendererReady)
                NotifyRendererReady();
        }

        protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
        {
            base.OnPropertyChanged(change);
            if (change.Property == WindowStateProperty)
            {
                UpdateMaximizeButton();
                UpdateTitleBarInsets();
            }
        }

        /// <summary>
        /// A maximized borderless window extends a few pixels beyond the screen
        /// edges (Windows adds an invisible resize border), so keep the title bar
        /// content inset to stop the logo and buttons being clipped when maximized.
        /// </summary>
        private void UpdateTitleBarInsets()
        {
            if (TitleBarContent == null) return;
            bool maximized = WindowState == WindowState.Maximized;
            TitleBarContent.Margin = maximized ? new Thickness(8, 10, 8, 0) : new Thickness(0);
        }

        private void UpdateMaximizeButton()
        {
            if (MaximizeButton == null) return;
            bool maximized = WindowState == WindowState.Maximized;
            if (MaximizeIcon != null &&
                Application.Current?.TryFindResource(maximized ? "IconRestore" : "IconMaximize", out var iconResource) == true &&
                iconResource is Geometry geometry)
            {
                MaximizeIcon.Data = geometry;
            }
            ToolTip.SetTip(MaximizeButton, LocalizationService.Instance[maximized ? "WindowRestore" : "WindowMaximize"]);
            ToolTip.SetTip(MinimizeButton, LocalizationService.Instance["WindowMinimize"]);
            ToolTip.SetTip(CloseButton, LocalizationService.Instance["WindowClose"]);
        }

        private void TitleBar_PointerPressed(object? sender, PointerPressedEventArgs e)
        {
            var point = e.GetCurrentPoint(this);
            if (!point.Properties.IsLeftButtonPressed) return;
            if (e.ClickCount == 2)
            {
                ToggleMaximize();
                e.Handled = true;
                return;
            }
            if (e.Source is Control source)
            {
                Control? current = source;
                while (current != null)
                {
                    if (current is Button || current is MenuItem || current is Menu || current is TextBox || current is ComboBox)
                        return;
                    current = current.Parent as Control;
                }
            }
            BeginMoveDrag(e);
        }

        private void ToggleMaximize()
        {
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        }

        private void MinimizeButton_Click(object? sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

        private void MaximizeButton_Click(object? sender, RoutedEventArgs e) => ToggleMaximize();

        private void CloseButton_Click(object? sender, RoutedEventArgs e) => Close();

        private void MainWindow_SizeChanged(object? sender, SizeChangedEventArgs e)
        {
            if (e.WidthChanged) ApplyResponsiveLayout(initial: false);
        }

        private void ApplyResponsiveLayout(bool initial)
        {
            double width = Bounds.Width > 0 ? Bounds.Width : 1280;
            bool compact = width < 1080;
            if (compact != _compactLayout || initial)
            {
                _compactLayout = compact;
                if (compact)
                {
                    _scenePaneOpen = false;
                    _inspectorPaneOpen = false;
                }
                else
                {
                    _scenePaneOpen = true;
                    _inspectorPaneOpen = true;
                }
            }
            ApplyPaneLayout();
        }

        private void ApplyPaneLayout()
        {
            double width = Bounds.Width > 0 ? Bounds.Width : 1280;
            bool compact = width < 1080;
            _compactLayout = compact;
            if (compact && _scenePaneOpen && _inspectorPaneOpen)
                _inspectorPaneOpen = false;

            if (RootGrid != null)
            {
                RootGrid.ColumnDefinitions[0].Width = new GridLength(_scenePaneOpen ? (compact ? 232 : 264) : 0);
                RootGrid.ColumnDefinitions[2].Width = new GridLength(_inspectorPaneOpen ? (compact ? 300 : 328) : 0);
            }
            if (SidebarBorder != null) SidebarBorder.IsVisible = _scenePaneOpen;
            if (PropertiesBorder != null) PropertiesBorder.IsVisible = _inspectorPaneOpen;
            if (ScenePaneToggle != null) ScenePaneToggle.IsChecked = _scenePaneOpen;
            if (InspectorPaneToggle != null) InspectorPaneToggle.IsChecked = _inspectorPaneOpen;
            if (TitleBarTagline != null) TitleBarTagline.IsVisible = !compact;
        }

        public void SetRendererReadyCallback(Action callback)
        {
            _rendererReadyCallback = callback;
        }

        public void NotifyRendererReady()
        {
            LoadingOverlay.IsVisible = false;
            _rendererReadyCallback?.Invoke();
        }

        public bool IsRendererReady() => MainViewControl.IsRendererReady;

        public void ShowLoadingOverlay()
        {
            LoadingOverlay.IsVisible = true;
        }

        private static bool IsInteractiveSource(object? source)
        {
            var current = source as Control;
            while (current != null)
            {
                if (current is TextBox or CheckBox or ToggleButton or Button)
                    return true;
                if (current is TreeViewItem)
                    return false;
                current = current.Parent as Control;
            }
            return false;
        }

        private void SceneObjectTree_PointerPressed(object? sender, PointerPressedEventArgs e)
        {
            SceneObjectViewModel? clicked = null;
            if (e.Source is Control control)
            {
                Control? current = control;
                while (current != null && clicked == null)
                {
                    if (current.DataContext is SceneObjectViewModel rowVm)
                        clicked = rowVm;
                    current = current.Parent as Control;
                }
            }

            if (clicked != null)
            {
                if (SceneObjectTree.SelectedItem != clicked)
                    SceneObjectTree.SelectedItem = clicked;
                if (DataContext is MainViewModel mainVm && mainVm.SelectedObject != clicked)
                    mainVm.SelectedObject = clicked;
            }

            if (IsInteractiveSource(e.Source))
                return;

            if (e.Source is Control source && source.DataContext is SceneObjectViewModel vm)
            {
                var point = e.GetCurrentPoint(SceneObjectTree);
                if (point.Properties.IsLeftButtonPressed)
                {
                    _dragCandidate = vm;
                    _dragStart = e.GetPosition(SceneObjectTree);
                    _dragging = false;
                }
            }
        }

        private async void SceneObjectTree_PointerMoved(object? sender, PointerEventArgs e)
        {
            if (_dragCandidate == null || _dragging)
                return;

            var point = e.GetCurrentPoint(SceneObjectTree);
            if (!point.Properties.IsLeftButtonPressed)
            {
                _dragCandidate = null;
                return;
            }

            var position = e.GetPosition(SceneObjectTree);
            if (Math.Abs(position.X - _dragStart.X) < 4 && Math.Abs(position.Y - _dragStart.Y) < 4)
                return;

            var vm = _dragCandidate;
            _dragCandidate = null;
            _dragging = true;
            try
            {
                var data = new DataObject();
                data.Set("SceneObjectViewModel", vm);
                await DragDrop.DoDragDrop(e, data, DragDropEffects.Move);
            }
            finally
            {
                _dragging = false;
            }
        }

        private void SceneObjectTree_DragOver(object? sender, DragEventArgs e)
        {
            e.DragEffects = e.Data.Contains("SceneObjectViewModel")
                ? DragDropEffects.Move
                : DragDropEffects.None;
            e.Handled = true;
        }

        private void SceneObjectTree_Drop(object? sender, DragEventArgs e)
        {
            var droppedVm = e.Data.Get("SceneObjectViewModel") as SceneObjectViewModel;
            if (droppedVm == null || DataContext is not MainViewModel mainVm)
            {
                e.Handled = true;
                return;
            }

            var target = (e.Source as Control)?.DataContext as SceneObjectViewModel
                         ?? SceneObjectTree.SelectedItem as SceneObjectViewModel;

            if (ReferenceEquals(target, droppedVm))
            {
                e.Handled = true;
                return;
            }

            // Dropping into empty space detaches an object back to the scene root.
            mainVm.SceneService.ReparentObject(droppedVm, target);
            e.Handled = true;
        }

        private void OnObjectNameKeyDown(object? sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter && sender is TextBox tb && tb.DataContext is SceneObjectViewModel vm)
            {
                vm.Name = tb.Text ?? string.Empty;
                e.Handled = true;
            }
        }

        private void OnObjectNameLostFocus(object? sender, RoutedEventArgs e)
        {
            if (sender is TextBox tb && tb.DataContext is SceneObjectViewModel vm)
            {
                vm.Name = tb.Text ?? string.Empty;
            }
        }

        private void OnKeyDown(object? sender, KeyEventArgs e)
        {
            if (DataContext is not MainViewModel vm) return;
            if (e.Source is TextBox && e.KeyModifiers == KeyModifiers.None)
                return;

            if (e.KeyModifiers == KeyModifiers.Control)
            {
                switch (e.Key)
                {
                    case Key.Z: vm.UndoCommand.Execute(null); e.Handled = true; break;
                    case Key.Y: vm.RedoCommand.Execute(null); e.Handled = true; break;
                    case Key.N: vm.NewProjectCommand.Execute(null); e.Handled = true; break;
                    case Key.O: vm.OpenProjectCommand.Execute(null); e.Handled = true; break;
                    case Key.S: vm.SaveProjectCommand.Execute(null); e.Handled = true; break;
                }
            }
            else if (e.KeyModifiers == KeyModifiers.None)
            {
                var drawingService = MainViewControl.DrawingService;
                switch (e.Key)
                {
                    case Key.F: vm.FrameSelectedCommand.Execute(null); e.Handled = true; break;
                    case Key.Delete: vm.DeleteSelectedCommand.Execute(null); e.Handled = true; break;
                    case Key.W:
                        drawingService?.Orbit(0, -2); e.Handled = true; break;
                    case Key.S:
                        drawingService?.Orbit(0, 2); e.Handled = true; break;
                    case Key.A:
                        drawingService?.Orbit(-2, 0); e.Handled = true; break;
                    case Key.D:
                        drawingService?.Orbit(2, 0); e.Handled = true; break;
                    case Key.Q:
                        drawingService?.Pan(-2, 0); e.Handled = true; break;
                    case Key.E:
                        drawingService?.Pan(2, 0); e.Handled = true; break;
                    case Key.Add:
                    case Key.OemPlus:
                        drawingService?.Zoom(10); e.Handled = true; break;
                    case Key.Subtract:
                    case Key.OemMinus:
                        drawingService?.Zoom(-10); e.Handled = true; break;
                }
            }
            else if (e.KeyModifiers == (KeyModifiers.Control | KeyModifiers.Shift))
            {
                switch (e.Key)
                {
                    case Key.S: vm.SaveProjectAsCommand.Execute(null); e.Handled = true; break;
                }
            }
        }

        private void OpenVirtualCamera(object? sender, RoutedEventArgs e)
        {
            var window = new VirtualCameraWindow { DataContext = DataContext };
            window.Show(this);
        }

        private void OpenIndustrialScene(object? sender, RoutedEventArgs e)
        {
            var window = new IndustrialSceneWindow { DataContext = DataContext };
            window.Show(this);
        }

        private void OpenSettings(object? sender, RoutedEventArgs e)
        {
            var window = new SettingsWindow { DataContext = DataContext };
            window.Show(this);
        }

        private void ToggleSidebar(object? sender, RoutedEventArgs e)
        {
            _scenePaneOpen = !_scenePaneOpen;
            if (_scenePaneOpen && _compactLayout) _inspectorPaneOpen = false;
            ApplyPaneLayout();
        }

        private void ToggleDock(object? sender, RoutedEventArgs e)
        {
            _inspectorPaneOpen = !_inspectorPaneOpen;
            if (_inspectorPaneOpen && _compactLayout) _scenePaneOpen = false;
            ApplyPaneLayout();
        }
    }
}
