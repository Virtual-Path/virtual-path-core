using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using VirtualPathCore.ViewModels;

namespace VirtualPathCore.Views
{
    public partial class MainWindow : Window
    {
        private bool isSidebarOnLeft = true;
        private Action? _rendererReadyCallback;
        private SceneObjectViewModel? _dragCandidate;
        private Point _dragStart;
        private bool _dragging;

        public MainWindow()
        {
            InitializeComponent();

            KeyDown += OnKeyDown;

            MainViewControl.RendererReady += NotifyRendererReady;
            if (MainViewControl.IsRendererReady)
                NotifyRendererReady();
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

        private void SceneObjectTree_PointerPressed(object? sender, PointerPressedEventArgs e)
        {
            if (e.Source is TextBox or CheckBox or Button)
                return;

            if (e.Source is Control control && control.DataContext is SceneObjectViewModel vm)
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

        private void ToggleSidebar(object sender, RoutedEventArgs e)
        {
            SidebarBorder.IsVisible = !SidebarBorder.IsVisible;
            if (SidebarBorder.IsVisible)
            {
                Grid.SetColumnSpan(ContentBorder, 1);
                Grid.SetColumn(ContentBorder, 1);
            }
            else
            {
                Grid.SetColumnSpan(ContentBorder, 2);
                Grid.SetColumn(ContentBorder, 0);
            }
        }

        private void ToggleDock(object sender, RoutedEventArgs e)
        {
            if (isSidebarOnLeft)
            {
                Grid.SetColumn(SidebarBorder, 2);
                Grid.SetColumn(PropertiesBorder, 0);
            }
            else
            {
                Grid.SetColumn(SidebarBorder, 0);
                Grid.SetColumn(PropertiesBorder, 2);
            }
            isSidebarOnLeft = !isSidebarOnLeft;
        }
    }
}
