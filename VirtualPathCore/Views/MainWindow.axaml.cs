using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using VirtualPathCore.Helpers;
using VirtualPathCore.Services;
using VirtualPathCore.ViewModels;

namespace VirtualPathCore.Views
{
    public partial class MainWindow : Window
    {
        // Application-private format used to identify scene-tree drags without
        // touching platform formats or the OS clipboard.
        private static readonly DataFormat<string> SceneObjectDragFormat =
            DataFormat.CreateStringApplicationFormat("SceneObjectViewModel");

        private Action? _rendererReadyCallback;
        private SceneObjectViewModel? _dragCandidate;
        private SceneObjectViewModel? _draggedObject;
        private PointerPressedEventArgs? _dragPressArgs;
        private Point _dragStart;
        private bool _dragging;
        private readonly WorkspaceLayoutState _layout = new();
        private bool _sidebarTabRestored;
        private bool _closeApproved;
        private bool _confirmCloseInProgress;
        private TextBox? _objectNameEditBox;
        private string? _objectNameEditOriginal;
        private bool _syncingSelection;
        private bool _syncingPlantSelection;
        private MainViewModel? _subscribedVm;
        private NodeGraphWindow? _nodeGraphWindow;

        private double _lastNormalX = double.NaN;
        private double _lastNormalY = double.NaN;
        private double _lastNormalWidth = 1280;
        private double _lastNormalHeight = 800;

        public MainWindow()
        {
            InitializeComponent();
            RestoreWindowLayout();
            AppMenuControl.SetMenuCollapsed(_layout.MenuBarCollapsed);
            AppMenuControl.MenuCollapsedChanged += OnMenuCollapsedChanged;
            UpdateMaximizeButton();
            ApplyToolbarVisibility();
            ApplySidebarSections();
            ApplyPaneLayout();
            UpdateTitleBarInsets();

            KeyDown += OnKeyDown;
            SizeChanged += MainWindow_SizeChanged;
            SceneObjectTree.AddHandler(PointerPressedEvent, SceneObjectTree_PointerPressed, RoutingStrategies.Bubble, handledEventsToo: true);
            PlantTree.AddHandler(PointerPressedEvent, PlantTree_PointerPressed, RoutingStrategies.Bubble, handledEventsToo: true);
            PositionChanged += (_, _) =>
            {
                if (WindowState == WindowState.Normal)
                {
                    _lastNormalX = Position.X;
                    _lastNormalY = Position.Y;
                }
            };
            Opened += (_, _) =>
            {
                ApplyResponsiveLayout();
                UpdateTitleBarInsets();
            };
            DataContextChanged += OnDataContextChanged;
            LocalizationService.Instance.LanguageChanged += OnLanguageChanged;
            Closed += OnWindowClosed;

            MainViewControl.RendererReady += NotifyRendererReady;
            if (MainViewControl.IsRendererReady)
                NotifyRendererReady();
        }

        private void OnLanguageChanged()
        {
            UpdateMaximizeButton();
            UpdateToolbarToggle();
            UpdatePaneChrome();
        }

        private void OnMenuCollapsedChanged(object? sender, EventArgs e)
            => _layout.SetMenuBarCollapsed(AppMenuControl.IsMenuCollapsed);

        private void OnDataContextChanged(object? sender, EventArgs e)
        {
            if (_subscribedVm != null)
            {
                _subscribedVm.PropertyChanged -= OnViewModelPropertyChanged;
                _subscribedVm.Plant.SelectionChanged -= SyncPlantTreeSelectionFromViewModel;
            }
            _subscribedVm = DataContext as MainViewModel;
            if (_subscribedVm != null)
            {
                _subscribedVm.PropertyChanged += OnViewModelPropertyChanged;
                _subscribedVm.Plant.SelectionChanged += SyncPlantTreeSelectionFromViewModel;
                if (!_sidebarTabRestored)
                {
                    _sidebarTabRestored = true;
                    _subscribedVm.SetSidebarTab(App.SettingsService?.Current.ActiveSidebarTab ?? 0);
                }
            }
            SyncInspectorTabs();
            SyncSidebarTabs();
            SyncPlantTreeSelectionFromViewModel();
        }

        private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName is nameof(MainViewModel.SelectedObject) or nameof(MainViewModel.SelectedObjects))
                SyncTreeSelectionFromViewModel();
            if (e.PropertyName == nameof(MainViewModel.InspectorTab))
                SyncInspectorTabs();
            if (e.PropertyName == nameof(MainViewModel.IsPlantSidebarTab))
                SyncSidebarTabs();
        }

        private void OnSidebarTabClick(object? sender, RoutedEventArgs e)
        {
            if (DataContext is MainViewModel vm && sender is Control { Tag: string tag } && int.TryParse(tag, out int tab))
                vm.SetSidebarTab(tab);
            SyncSidebarTabs();
        }

        private void SyncSidebarTabs()
        {
            if (DataContext is not MainViewModel vm) return;
            if (SidebarSceneTab != null) SidebarSceneTab.IsChecked = !vm.IsPlantSidebarTab;
            if (SidebarPlantTab != null) SidebarPlantTab.IsChecked = vm.IsPlantSidebarTab;
        }

        private void OnInspectorTabClick(object? sender, RoutedEventArgs e)
        {
            if (DataContext is MainViewModel vm && sender is Control { Tag: string tag } && int.TryParse(tag, out int tab))
                vm.SetInspectorTab(tab);
            SyncInspectorTabs();
        }

        private void SyncInspectorTabs()
        {
            if (DataContext is not MainViewModel vm) return;
            if (InspectorObjectTab != null) InspectorObjectTab.IsChecked = vm.InspectorTab == 0;
            if (InspectorAppearanceTab != null) InspectorAppearanceTab.IsChecked = vm.InspectorTab == 1;
            if (InspectorArrangeTab != null) InspectorArrangeTab.IsChecked = vm.InspectorTab == 2;
        }

        /// <summary>
        /// ToggleButtons whose IsChecked is a one-way binding to the view model flip their local value before
        /// Click fires. When the command keeps the same state (clicking the already-active gizmo mode, dock tab
        /// or play toggle) the source value does not change, so the button would stay visually unchecked.
        /// Click is raised before the bound Command executes, so resync from the view model right after it.
        /// </summary>
        private void OnSyncToggleClick(object? sender, RoutedEventArgs e)
        {
            if (sender is not ToggleButton toggle || DataContext is not MainViewModel vm) return;
            Dispatcher.UIThread.Post(() =>
            {
                if (ReferenceEquals(toggle, GizmoMoveToggle)) toggle.IsChecked = vm.IsMoveMode;
                else if (ReferenceEquals(toggle, GizmoRotateToggle)) toggle.IsChecked = vm.IsRotateMode;
                else if (ReferenceEquals(toggle, GizmoScaleToggle)) toggle.IsChecked = vm.IsScaleMode;
                else if (ReferenceEquals(toggle, AnimationPlayToggle)) toggle.IsChecked = vm.IsAnimating;
                else if (ReferenceEquals(toggle, PlaybackModeToggle)) toggle.IsChecked = vm.IsPlaybackMode;
                else if (ReferenceEquals(toggle, DockTimelineTab)) toggle.IsChecked = vm.IsKeyframeDockMode;
                else if (ReferenceEquals(toggle, DockPlaybackTab)) toggle.IsChecked = vm.IsPlaybackMode;
            }, DispatcherPriority.Input);
        }

        private void RestoreWindowLayout()
        {
            var settings = App.SettingsService;
            if (settings == null)
            {
                WindowState = WindowState.Maximized;
                return;
            }

            // Workspace preferences are restored independently of the saved window bounds.
            _layout.Load(settings.Current);
            if (!settings.Current.HasWindowLayout)
            {
                WindowState = WindowState.Maximized;
                return;
            }

            var s = settings.Current;
            WindowStartupLocation = WindowStartupLocation.Manual;
            if (s.WindowWidth is > 320) { Width = s.WindowWidth.Value; _lastNormalWidth = s.WindowWidth.Value; }
            if (s.WindowHeight is > 240) { Height = s.WindowHeight.Value; _lastNormalHeight = s.WindowHeight.Value; }
            if (s.WindowX.HasValue && s.WindowY.HasValue)
            {
                Position = new PixelPoint((int)s.WindowX.Value, (int)s.WindowY.Value);
                _lastNormalX = s.WindowX.Value;
                _lastNormalY = s.WindowY.Value;
            }
            WindowState = s.IsMaximized ? WindowState.Maximized : WindowState.Normal;
        }

        /// <summary>Resets the saved layout and re-maximizes with every secondary surface expanded.</summary>
        public void ResetWindowLayout()
        {
            App.SettingsService?.ResetWindowLayout();
            _layout.Reset();
            AppMenuControl.SetMenuCollapsed(false);
            if (DataContext is MainViewModel vm)
            {
                vm.SetSidebarTab(0);
                SyncSidebarTabs();
            }
            WindowState = WindowState.Normal;
            Width = 1280;
            Height = 800;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            WindowState = WindowState.Maximized;
            ApplyToolbarVisibility();
            ApplySidebarSections();
            ApplyResponsiveLayout();
            UpdateTitleBarInsets();
        }

        private void OnWindowClosed(object? sender, EventArgs e)
        {
            LocalizationService.Instance.LanguageChanged -= OnLanguageChanged;
            AppMenuControl.MenuCollapsedChanged -= OnMenuCollapsedChanged;
            MainViewControl.RendererReady -= NotifyRendererReady;
            if (_subscribedVm != null)
            {
                _subscribedVm.PropertyChanged -= OnViewModelPropertyChanged;
                _subscribedVm.Plant.SelectionChanged -= SyncPlantTreeSelectionFromViewModel;
            }

            if (WindowState == WindowState.Normal)
            {
                _lastNormalWidth = Bounds.Width;
                _lastNormalHeight = Bounds.Height;
                _lastNormalX = Position.X;
                _lastNormalY = Position.Y;
            }
            double x = double.IsNaN(_lastNormalX) ? Position.X : _lastNormalX;
            double y = double.IsNaN(_lastNormalY) ? Position.Y : _lastNormalY;
            if (_lastNormalWidth > 320 && _lastNormalHeight > 240)
            {
                App.SettingsService?.SaveWindowLayout(x, y, _lastNormalWidth, _lastNormalHeight,
                    WindowState == WindowState.Maximized, _layout.ScenePaneOpen, _layout.InspectorPaneOpen);
            }
            int activeSidebarTab = DataContext is MainViewModel activeVm && activeVm.IsPlantSidebarTab ? 1 : 0;
            // SaveWorkspaceLayout also persists the user-resized sidebar / inspector widths.
            App.SettingsService?.SaveWorkspaceLayout(_layout, activeSidebarTab);

            // Release the editor last: stops animation / autosave / playback timers and unsubscribes from the
            // singleton services so nothing keeps ticking or mutating the closed window's view model.
            var vm = _subscribedVm;
            _subscribedVm = null;
            vm?.Dispose();
        }

        protected override void OnClosing(WindowClosingEventArgs e)
        {
            base.OnClosing(e);
            if (e.Cancel || _closeApproved) return;
            if (DataContext is not MainViewModel vm || !vm.IsModified || vm.IsCloseConfirmed) return;
            // Closing via the title-bar button, Alt+F4 or the OS must not silently discard unsaved work.
            e.Cancel = true;
            SafeUiAction.Run(() => ConfirmCloseAndCloseAsync(vm), OnUiActionError);
        }

        /// <summary>Surface an unexpected failure from a fire-and-forget UI action (drop, close confirmation) instead of crashing.</summary>
        private void OnUiActionError(Exception ex)
        {
            if (DataContext is MainViewModel vm)
                SafeUiAction.Run(() => vm.ShowUnexpectedErrorAsync(ex.Message));
            else
                System.Diagnostics.Debug.WriteLine($"[MainWindow] Unhandled async UI action error: {ex}");
        }

        private async Task ConfirmCloseAndCloseAsync(MainViewModel vm)
        {
            if (_confirmCloseInProgress) return;
            _confirmCloseInProgress = true;
            try
            {
                if (await vm.ConfirmCloseAsync())
                {
                    _closeApproved = true;
                    Close();
                }
            }
            finally
            {
                _confirmCloseInProgress = false;
            }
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
            if (WindowState == WindowState.Normal && Bounds.Width > 320 && Bounds.Height > 240)
            {
                _lastNormalWidth = Bounds.Width;
                _lastNormalHeight = Bounds.Height;
            }
            if (e.WidthChanged) ApplyResponsiveLayout();
        }

        private void ApplyResponsiveLayout()
        {
            double width = Bounds.Width > 0 ? Bounds.Width : 1280;
            ApplyPaneLayout();
            ApplyResponsiveChrome(width);
        }

        /// <summary>
        /// Width-tier chrome that does not depend on pane visibility: title-bar items that would otherwise collide
        /// in narrow windows, the timeline dock height and the viewport gutter. The tier is transient and never
        /// overwrites the user's pane preferences or resized widths.
        /// </summary>
        private void ApplyResponsiveChrome(double width)
        {
            if (TitleBarTagline != null) TitleBarTagline.IsVisible = WorkspaceLayoutState.ShowTagline(width);
            if (TitleBarAppTitle != null) TitleBarAppTitle.IsVisible = WorkspaceLayoutState.ShowTitleText(width);
            if (TimelineDockBody != null) TimelineDockBody.Height = _layout.TimelineDockHeight;
            if (ContentBorder != null) ContentBorder.Padding = new Thickness(_layout.ViewportPadding);
        }

        private void ApplyPaneLayout()
        {
            double width = Bounds.Width > 0 ? Bounds.Width : 1280;
            // Tier is transient: it never overwrites the user's pane preferences or chosen widths.
            _layout.SetTier(WorkspaceLayoutState.TierForWidth(width));
            bool sceneVisible = _layout.IsScenePaneVisible;
            bool inspectorVisible = _layout.IsInspectorPaneVisible;

            if (RootGrid != null && RootGrid.ColumnDefinitions.Count >= 4)
            {
                // Columns: [0] sidebar | [1] expand rail | [2] * viewport | [3] inspector. The viewport column
                // stays star-sized; the resize grips are overlays in the gutter, not extra columns.
                RootGrid.ColumnDefinitions[0].Width = new GridLength(sceneVisible ? _layout.SidebarWidth : 0);
                RootGrid.ColumnDefinitions[1].Width = new GridLength(_layout.SidebarRailColumnWidth);
                RootGrid.ColumnDefinitions[3].Width = new GridLength(inspectorVisible ? _layout.InspectorWidth : 0);
            }
            if (SidebarBorder != null) SidebarBorder.IsVisible = sceneVisible;
            if (SidebarResizeGrip != null) SidebarResizeGrip.IsVisible = sceneVisible;
            if (SidebarRail != null) SidebarRail.IsVisible = !sceneVisible;
            if (PropertiesBorder != null) PropertiesBorder.IsVisible = inspectorVisible;
            if (InspectorResizeGrip != null) InspectorResizeGrip.IsVisible = inspectorVisible;
            if (ScenePaneToggle != null) ScenePaneToggle.IsChecked = sceneVisible;
            if (InspectorPaneToggle != null) InspectorPaneToggle.IsChecked = inspectorVisible;
            UpdatePaneChrome();
        }

        private void UpdatePaneChrome()
        {
            var L = LocalizationService.Instance;
            if (ScenePaneToggle != null)
            {
                ToolTip.SetTip(ScenePaneToggle, L["TipScenePane"]);
                AutomationProperties.SetName(ScenePaneToggle, L["ToolScene"]);
            }
            if (InspectorPaneToggle != null)
            {
                ToolTip.SetTip(InspectorPaneToggle, L["TipInspectorPane"]);
                AutomationProperties.SetName(InspectorPaneToggle, L["ToolInspector"]);
            }
            SetAccessibleLabel(SidebarCollapseButton, L["TipSidebarCollapse"]);
            SetAccessibleLabel(SidebarExpandButton, L["TipSidebarExpand"]);
            if (SidebarResizeGrip != null)
            {
                ToolTip.SetTip(SidebarResizeGrip, L["TipSidebarResize"]);
                AutomationProperties.SetName(SidebarResizeGrip, L["ResizeSidebarName"]);
            }
            if (InspectorResizeGrip != null)
            {
                ToolTip.SetTip(InspectorResizeGrip, L["TipInspectorResize"]);
                AutomationProperties.SetName(InspectorResizeGrip, L["ResizeInspectorName"]);
            }
        }

        private static void SetAccessibleLabel(Control? control, string text)
        {
            if (control == null) return;
            ToolTip.SetTip(control, text);
            AutomationProperties.SetName(control, text);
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

        // ======================= Scene tree selection, context menu, drag & drop =======================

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

        private SceneObjectViewModel? FindRowViewModel(object? source)
        {
            var current = source as Control;
            while (current != null)
            {
                if (current is TreeViewItem)
                    return current.DataContext as SceneObjectViewModel;
                if (current.DataContext is SceneObjectViewModel vm && current is not TextBox)
                    return vm;
                if (current.DataContext is SceneObjectViewModel textVm && current is TextBox)
                    return textVm;
                current = current.Parent as Control;
            }
            return null;
        }

        private void SceneObjectTree_SelectionChanged(object? sender, SelectionChangedEventArgs e)
        {
            if (_syncingSelection) return;
            if (DataContext is MainViewModel vm)
            {
                var items = SceneObjectTree.SelectedItems.OfType<SceneObjectViewModel>().ToList();
                // Layout changes (e.g. opening the timeline dock) can make TreeView drop its
                // selection; keep the view-model selection and restore the highlight instead.
                if (items.Count == 0 && vm.SelectedObject != null)
                {
                    SyncTreeSelectionFromViewModel();
                    return;
                }
                vm.SetSelection(items);
            }
        }

        private void SyncTreeSelectionFromViewModel()
        {
            if (_syncingSelection || SceneObjectTree == null || DataContext is not MainViewModel vm) return;
            _syncingSelection = true;
            try
            {
                SceneObjectTree.SelectedItems.Clear();
                foreach (var item in vm.SelectedObjects)
                    SceneObjectTree.SelectedItems.Add(item);
                if (vm.SelectedObject != null && !SceneObjectTree.SelectedItems.Contains(vm.SelectedObject))
                    SceneObjectTree.SelectedItems.Add(vm.SelectedObject);
            }
            finally
            {
                _syncingSelection = false;
            }
        }

        private void SceneObjectTree_PointerPressed(object? sender, PointerPressedEventArgs e)
        {
            var point = e.GetCurrentPoint(SceneObjectTree);
            var clicked = FindRowViewModel(e.Source);

            if (clicked != null && point.Properties.IsRightButtonPressed)
            {
                if (!SceneObjectTree.SelectedItems.Contains(clicked))
                    SelectSingleRow(clicked);
                OpenTreeContextMenu(clicked);
                e.Handled = true;
                return;
            }

            if (clicked != null && point.Properties.IsLeftButtonPressed)
            {
                bool ctrl = (e.KeyModifiers & KeyModifiers.Control) != 0;
                if (ctrl)
                {
                    // Let TreeView's built-in multi-selection toggle handle Ctrl+click;
                    // SelectionChanged then pushes the resulting set to the view model.
                    return;
                }

                _syncingSelection = true;
                try
                {
                    if (!SceneObjectTree.SelectedItems.Contains(clicked) || SceneObjectTree.SelectedItems.Count != 1 ||
                        !ReferenceEquals(SceneObjectTree.SelectedItems[0], clicked))
                    {
                        SceneObjectTree.SelectedItems.Clear();
                        SceneObjectTree.SelectedItems.Add(clicked);
                    }
                }
                finally
                {
                    _syncingSelection = false;
                }
                if (DataContext is MainViewModel vm)
                    vm.SetSelection(SceneObjectTree.SelectedItems.OfType<SceneObjectViewModel>().ToList());
            }

            if (IsInteractiveSource(e.Source))
                return;

            if (clicked != null && point.Properties.IsLeftButtonPressed)
            {
                _dragCandidate = clicked;
                _dragPressArgs = e;
                _dragStart = e.GetPosition(SceneObjectTree);
                _dragging = false;
            }
        }

        private void SelectSingleRow(SceneObjectViewModel vm)
        {
            _syncingSelection = true;
            try
            {
                SceneObjectTree.SelectedItems.Clear();
                SceneObjectTree.SelectedItems.Add(vm);
            }
            finally
            {
                _syncingSelection = false;
            }
            if (DataContext is MainViewModel mainVm)
                mainVm.SetSelection(new[] { vm });
        }

        private void OpenTreeContextMenu(SceneObjectViewModel target)
        {
            if (DataContext is not MainViewModel vm) return;
            var L = LocalizationService.Instance;
            var menu = new ContextMenu { Placement = PlacementMode.Pointer };
            menu.Items.Add(new MenuItem { Header = L["CtxRename"], Command = new CommunityToolkit.Mvvm.Input.RelayCommand(() => StartRenameRow(target)) });
            menu.Items.Add(new MenuItem { Header = L["CtxFocus"], Command = vm.FrameSelectedCommand });
            menu.Items.Add(new MenuItem { Header = L["BtnDuplicate"], Command = vm.DuplicateSelectedCommand });
            menu.Items.Add(new MenuItem { Header = L["CtxToggleVisible"], Command = vm.ToggleSelectedVisibilityCommand });
            var detach = new MenuItem { Header = L["CtxDetach"], Command = vm.DetachSelectedCommand, IsEnabled = target.Parent != null };
            menu.Items.Add(detach);
            menu.Items.Add(new Separator());
            menu.Items.Add(new MenuItem { Header = L["BtnDelete"], Command = vm.DeleteSelectedCommand });
            menu.Open(SceneObjectTree);
        }

        private void StartRenameRow(SceneObjectViewModel target)
        {
            var container = SceneObjectTree.GetVisualDescendants().OfType<TreeViewItem>()
                .FirstOrDefault(t => ReferenceEquals(t.DataContext, target));
            var box = container?.GetVisualDescendants().OfType<TextBox>().FirstOrDefault();
            if (box != null)
            {
                box.Focus();
                box.SelectAll();
            }
        }

        private void SceneObjectTree_PointerMoved(object? sender, PointerEventArgs e)
        {
            if (_dragCandidate == null || _dragging)
                return;

            var point = e.GetCurrentPoint(SceneObjectTree);
            if (!point.Properties.IsLeftButtonPressed)
            {
                _dragCandidate = null;
                _dragPressArgs = null;
                return;
            }

            var position = e.GetPosition(SceneObjectTree);
            if (Math.Abs(position.X - _dragStart.X) < 4 && Math.Abs(position.Y - _dragStart.Y) < 4)
                return;

            var vm = _dragCandidate;
            _dragCandidate = null;
            var pressArgs = _dragPressArgs;
            _dragPressArgs = null;
            if (pressArgs == null)
                return;
            _dragging = true;
            // Routed through SafeUiAction: DoDragDropAsync can fail (pointer state lost, drag cancelled by the
            // OS) and an exception escaping a former async void handler would terminate the process.
            SafeUiAction.Run(async () =>
            {
                try
                {
                    var transfer = new DataTransfer();
                    transfer.Add(DataTransferItem.Create(SceneObjectDragFormat, "SceneObjectViewModel"));
                    _draggedObject = vm;
                    // Avalonia 12 requires the originating PointerPressedEventArgs for drag start.
                    await DragDrop.DoDragDropAsync(pressArgs, transfer, DragDropEffects.Move);
                }
                finally
                {
                    _draggedObject = null;
                    _dragging = false;
                }
            }, OnUiActionError);
        }

        private void SceneObjectTree_DragOver(object? sender, DragEventArgs e)
        {
            e.DragEffects = e.DataTransfer.Contains(SceneObjectDragFormat)
                ? DragDropEffects.Move
                : e.DataTransfer.Contains(DataFormat.File) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }

        private void SceneObjectTree_Drop(object? sender, DragEventArgs e)
        {
            if (e.DataTransfer.Contains(DataFormat.File))
            {
                // Mark handled before awaiting so the drop does not bubble to Window_Drop (double import), and
                // observe failures inside SafeUiAction instead of letting them escape an async void handler.
                e.Handled = true;
                SafeUiAction.Run(() => HandleDroppedFilesAsync(e), OnUiActionError);
                return;
            }

            // The view model reference travels in a field for the duration of the
            // drag; the data transfer only carries the private format marker.
            var droppedVm = e.DataTransfer.Contains(SceneObjectDragFormat) ? _draggedObject : null;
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

        private void Window_DragOver(object? sender, DragEventArgs e)
        {
            e.DragEffects = e.DataTransfer.Contains(DataFormat.File) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }

        private void Window_Drop(object? sender, DragEventArgs e)
        {
            if (!e.DataTransfer.Contains(DataFormat.File)) return;
            e.Handled = true;
            SafeUiAction.Run(() => HandleDroppedFilesAsync(e), OnUiActionError);
        }

        private async Task HandleDroppedFilesAsync(DragEventArgs e)
        {
            if (DataContext is not MainViewModel vm) return;
            var files = e.DataTransfer.TryGetFiles();
            if (files == null) return;
            var paths = files.Select(f => f.TryGetLocalPath())
                .Where(p => !string.IsNullOrWhiteSpace(p))
                .Select(p => p!)
                .ToList();
            if (paths.Count > 0)
                await vm.HandleDroppedFilesAsync(paths);
        }

        private void OnObjectNameGotFocus(object? sender, FocusChangedEventArgs e)
        {
            if (sender is TextBox tb && tb.DataContext is SceneObjectViewModel vm)
            {
                _objectNameEditBox = tb;
                _objectNameEditOriginal = vm.Name;
            }
        }

        private void OnObjectNameKeyDown(object? sender, KeyEventArgs e)
        {
            if (sender is not TextBox tb || tb.DataContext is not SceneObjectViewModel vm) return;
            if (e.Key == Key.Enter)
            {
                CommitObjectName(tb, vm);
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                // Esc reverts the inline rename to the name the object had when editing started.
                string original = ReferenceEquals(_objectNameEditBox, tb) && _objectNameEditOriginal != null
                    ? _objectNameEditOriginal
                    : vm.Name;
                vm.Name = original;
                tb.Text = original;
                _objectNameEditOriginal = null;
                e.Handled = true;
            }
        }

        private void OnObjectNameLostFocus(object? sender, RoutedEventArgs e)
        {
            if (sender is TextBox tb && tb.DataContext is SceneObjectViewModel vm)
            {
                CommitObjectName(tb, vm);
                if (ReferenceEquals(_objectNameEditBox, tb))
                {
                    _objectNameEditBox = null;
                    _objectNameEditOriginal = null;
                }
            }
        }

        private void CommitObjectName(TextBox tb, SceneObjectViewModel vm)
        {
            string name = tb.Text ?? string.Empty;
            if (!string.Equals(vm.Name, name, StringComparison.Ordinal))
            {
                vm.Name = name;
                if (DataContext is MainViewModel main)
                    main.IsModified = true;
            }
            _objectNameEditOriginal = null;
        }

        private void OnClearSearch(object? sender, RoutedEventArgs e)
        {
            if (DataContext is MainViewModel vm)
                vm.SearchFilter = "";
            SceneSearchBox.Focus();
        }

        private void OnSearchKeyDown(object? sender, KeyEventArgs e)
        {
            if (e.Key != Key.Escape) return;
            if (DataContext is MainViewModel vm)
                vm.SearchFilter = "";
            SceneSearchBox.Focus();
            e.Handled = true;
        }

        private void OnRecentProjectClick(object? sender, RoutedEventArgs e)
        {
            if (sender is Button { DataContext: RecentProjectEntry entry } && DataContext is MainViewModel vm)
                vm.OpenRecentCommand.Execute(entry);
        }

        private void KeyframeList_SelectionChanged(object? sender, SelectionChangedEventArgs e)
        {
            if (KeyframeList.SelectedItem is KeyframeEntry entry && DataContext is MainViewModel vm)
                vm.JumpToKeyframeCommand.Execute(entry);
        }

        private void OnDeleteKeyframeClick(object? sender, RoutedEventArgs e)
        {
            if (sender is Button { DataContext: KeyframeEntry entry } && DataContext is MainViewModel vm)
                vm.DeleteKeyframeCommand.Execute(entry);
            e.Handled = true;
        }

        private void OnKeyframeEasingChanged(object? sender, SelectionChangedEventArgs e)
        {
            if (sender is ComboBox { DataContext: KeyframeEntry entry, SelectedItem: EasingOption option } && DataContext is MainViewModel vm)
                vm.SetKeyframeEasing(entry, option.Mode);
        }

        private void OnTimelineKeyframeMoved(double oldTime, double newTime)
        {
            if (DataContext is MainViewModel vm)
                vm.MoveKeyframe(oldTime, newTime);
        }

        private void OnKeyDown(object? sender, KeyEventArgs e)
        {
            if (DataContext is not MainViewModel vm) return;
            // Route by the actually focused element (covers inner text boxes of composite controls) and fall
            // back to the event source. Typing and text-editing shortcuts inside editable controls are never
            // hijacked; only safe save shortcuts pass through while a text box has focus.
            var focused = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement();
            bool textEditing = KeyboardShortcutPolicy.IsTextEditingTarget(focused) || KeyboardShortcutPolicy.IsTextEditingTarget(e.Source);
            if (!KeyboardShortcutPolicy.ShouldWindowHandle(e.Key, e.KeyModifiers, textEditing, vm.IsPlaybackMode))
                return;

            if (vm.IsPlaybackMode)
            {
                // Simulation playback mode: editing shortcuts are paused; Space plays / pauses, Esc clears the
                // station selection, camera keys keep working and Ctrl+S still saves the project.
                if (e.KeyModifiers == KeyModifiers.Control)
                {
                    if (e.Key == Key.S) { vm.SaveProjectCommand.Execute(null); e.Handled = true; }
                    return;
                }
                if (e.KeyModifiers == KeyModifiers.None)
                {
                    var playbackDrawing = MainViewControl.DrawingService;
                    switch (e.Key)
                    {
                        case Key.Space: vm.Playback.TogglePlayCommand.Execute(null); e.Handled = true; return;
                        case Key.Escape: vm.Playback.SelectStation(null); e.Handled = true; return;
                        case Key.F: vm.FrameSelectedCommand.Execute(null); e.Handled = true; return;
                        case Key.W: playbackDrawing?.Orbit(0, -2); e.Handled = true; return;
                        case Key.S: playbackDrawing?.Orbit(0, 2); e.Handled = true; return;
                        case Key.A: playbackDrawing?.Orbit(-2, 0); e.Handled = true; return;
                        case Key.D: playbackDrawing?.Orbit(2, 0); e.Handled = true; return;
                        case Key.Q: playbackDrawing?.Pan(-2, 0); e.Handled = true; return;
                        case Key.E: playbackDrawing?.Pan(2, 0); e.Handled = true; return;
                        case Key.Add:
                        case Key.OemPlus: playbackDrawing?.Zoom(10); e.Handled = true; return;
                        case Key.Subtract:
                        case Key.OemMinus: playbackDrawing?.Zoom(-10); e.Handled = true; return;
                        case Key.Delete:
                        case Key.D1:
                        case Key.D2:
                        case Key.D3:
                        case Key.X:
                        case Key.M:
                            e.Handled = true;
                            return;
                    }
                }
                return;
            }

            if (e.KeyModifiers == KeyModifiers.Control)
            {
                switch (e.Key)
                {
                    case Key.Z: vm.UndoCommand.Execute(null); e.Handled = true; break;
                    case Key.Y: vm.RedoCommand.Execute(null); e.Handled = true; break;
                    case Key.N: vm.NewProjectCommand.Execute(null); e.Handled = true; break;
                    case Key.O: vm.OpenProjectCommand.Execute(null); e.Handled = true; break;
                    case Key.S: vm.SaveProjectCommand.Execute(null); e.Handled = true; break;
                    case Key.OemComma: OpenSettings(sender, e); e.Handled = true; break;
                }
            }
            else if (e.KeyModifiers == KeyModifiers.None)
            {
                var drawingService = MainViewControl.DrawingService;
                switch (e.Key)
                {
                    case Key.F: vm.FrameSelectedCommand.Execute(null); e.Handled = true; break;
                    case Key.Delete:
                        HandleDeleteKey(vm, focused, e.Source);
                        e.Handled = true;
                        break;
                    case Key.D1: vm.SetGizmoTranslateCommand.Execute(null); e.Handled = true; break;
                    case Key.D2: vm.SetGizmoRotateCommand.Execute(null); e.Handled = true; break;
                    case Key.D3: vm.SetGizmoScaleCommand.Execute(null); e.Handled = true; break;
                    case Key.X: vm.ToggleGizmoSpaceCommand.Execute(null); e.Handled = true; break;
                    case Key.M: vm.ToggleMeasureModeCommand.Execute(null); e.Handled = true; break;
                    case Key.Escape:
                        if (vm.IsMeasureMode)
                            vm.CancelMeasureCommand.Execute(null);
                        else if (vm.HasSelectedStation)
                            vm.Plant.ClearSelection();
                        else
                            vm.SetSelectedObject(null);
                        e.Handled = true;
                        break;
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
                    case Key.Z: vm.RedoCommand.Execute(null); e.Handled = true; break;
                }
            }
        }

        /// <summary>
        /// Delete key routing: a selected plant node wins while focus is inside the plant tree or the Plant tab
        /// is active; otherwise the scene selection is deleted. Uses the same rule as Edit → Delete.
        /// </summary>
        private void HandleDeleteKey(MainViewModel vm, IInputElement? focused, object? source)
        {
            bool plantTreeFocused = IsWithinPlantTree(focused) || IsWithinPlantTree(source);
            var target = KeyboardShortcutPolicy.ResolveDeleteTarget(
                vm.IsPlaybackMode,
                plantTreeFocused || vm.IsPlantSidebarTab,
                vm.Plant.CanDeleteSelected,
                vm.SelectedObject != null || vm.SelectedObjects.Count > 0);
            switch (target)
            {
                case DeleteTarget.PlantNode:
                    vm.Plant.DeleteSelectedNodeCommand.Execute(null);
                    break;
                case DeleteTarget.SceneSelection:
                    vm.DeleteSelectedCommand.Execute(null);
                    break;
            }
        }

        private void OpenVirtualCamera(object? sender, RoutedEventArgs e)
        {
            var window = new VirtualCameraWindow { DataContext = DataContext };
            window.Show(this);
        }

        private void OpenNodeGraph(object? sender, RoutedEventArgs e)
        {
            if (_nodeGraphWindow != null)
            {
                _nodeGraphWindow.Activate();
                return;
            }
            _nodeGraphWindow = new NodeGraphWindow { DataContext = DataContext };
            _nodeGraphWindow.Closed += (_, _) => _nodeGraphWindow = null;
            _nodeGraphWindow.Show(this);
        }

        private void OpenIndustrialScene(object? sender, RoutedEventArgs e)
        {
            var window = new IndustrialSceneWindow { DataContext = DataContext };
            window.Show(this);
        }

        private void OpenPlcSimulation(object? sender, RoutedEventArgs e)
        {
            var window = new PlcSimulationWindow();
            window.Show(this);
        }

        private void OpenSettings(object? sender, RoutedEventArgs e)
        {
            var window = new SettingsWindow { DataContext = DataContext };
            window.Show(this);
        }

        private void OpenAbout(object? sender, RoutedEventArgs e)
        {
            var window = new AboutWindow();
            window.ShowDialog(this);
        }

        private void ResetWindowLayoutMenu(object? sender, RoutedEventArgs e) => ResetWindowLayout();

        private void OpenPlantPanel(object? sender, RoutedEventArgs e)
        {
            _layout.SetScenePaneOpen(true);
            ApplyPaneLayout();
            if (DataContext is MainViewModel vm)
                vm.ShowPlantTab();
            SyncSidebarTabs();
        }

        // ======================= Plant explorer tree =======================

        private bool IsWithinPlantTree(object? source)
        {
            if (source is not Control control || PlantTree == null) return false;
            if (ReferenceEquals(control, PlantTree)) return true;
            return PlantTree.GetVisualDescendants().Contains(control);
        }

        private void PlantTree_SelectionChanged(object? sender, SelectionChangedEventArgs e)
        {
            if (_syncingPlantSelection) return;
            if (DataContext is MainViewModel vm)
                vm.Plant.SelectedNode = PlantTree.SelectedItem as PlantTreeNode;
        }

        private void SyncPlantTreeSelectionFromViewModel()
        {
            if (PlantTree == null || DataContext is not MainViewModel vm) return;
            _syncingPlantSelection = true;
            try
            {
                var selected = vm.Plant.SelectedNode;
                if (!ReferenceEquals(PlantTree.SelectedItem, selected))
                    PlantTree.SelectedItem = selected;
            }
            finally
            {
                _syncingPlantSelection = false;
            }
        }

        private static PlantTreeNode? FindPlantRowViewModel(object? source)
        {
            var current = source as Control;
            while (current != null)
            {
                if (current is TreeViewItem)
                    return current.DataContext as PlantTreeNode;
                if (current.DataContext is PlantTreeNode node)
                    return node;
                current = current.Parent as Control;
            }
            return null;
        }

        private void PlantTree_PointerPressed(object? sender, PointerPressedEventArgs e)
        {
            if (DataContext is not MainViewModel vm) return;
            var point = e.GetCurrentPoint(PlantTree);
            var rowClicked = FindPlantRowViewModel(e.Source);

            if (rowClicked != null && point.Properties.IsRightButtonPressed)
            {
                if (!ReferenceEquals(vm.Plant.SelectedNode, rowClicked))
                    vm.Plant.SelectedNode = rowClicked;
                OpenPlantContextMenu(rowClicked);
                e.Handled = true;
                return;
            }

            // Clicking the inline name editor of an unselected row selects that node first, so typing a new
            // name never edits a different node than the highlighted one.
            if (rowClicked != null && point.Properties.IsLeftButtonPressed && !ReferenceEquals(vm.Plant.SelectedNode, rowClicked))
            {
                vm.Plant.SelectedNode = rowClicked;
                _syncingPlantSelection = true;
                try
                {
                    PlantTree.SelectedItem = rowClicked;
                }
                finally
                {
                    _syncingPlantSelection = false;
                }
            }
        }

        private void OpenPlantContextMenu(PlantTreeNode target)
        {
            if (DataContext is not MainViewModel vm) return;
            var L = LocalizationService.Instance;
            var plant = vm.Plant;
            var menu = new ContextMenu { Placement = PlacementMode.Pointer };
            menu.Items.Add(new MenuItem { Header = L["PlantAddZone"], Command = plant.AddZoneCommand });
            menu.Items.Add(new MenuItem { Header = L["PlantAddLine"], Command = plant.AddLineCommand, IsEnabled = plant.CanAddLine });
            menu.Items.Add(new MenuItem { Header = L["PlantAddStation"], Command = plant.AddStationCommand, IsEnabled = plant.CanAddStation });
            menu.Items.Add(new MenuItem { Header = L["PlantAddEquipment"], Command = plant.AddEquipmentCommand, IsEnabled = plant.CanAddEquipment });
            menu.Items.Add(new Separator());
            menu.Items.Add(new MenuItem
            {
                Header = L["CtxRename"],
                Command = new CommunityToolkit.Mvvm.Input.RelayCommand(() => StartPlantRenameRow(target)),
                IsEnabled = true
            });
            menu.Items.Add(new MenuItem { Header = L["BtnDelete"], Command = plant.DeleteSelectedNodeCommand, IsEnabled = plant.CanDeleteSelected });
            menu.Open(PlantTree);
        }

        private void OnPlantRenameClick(object? sender, RoutedEventArgs e)
        {
            if (DataContext is MainViewModel vm && vm.Plant.SelectedNode is { } node)
                StartPlantRenameRow(node);
        }

        private void StartPlantRenameRow(PlantTreeNode target)
        {
            var container = PlantTree.GetVisualDescendants().OfType<TreeViewItem>()
                .FirstOrDefault(t => ReferenceEquals(t.DataContext, target));
            var box = container?.GetVisualDescendants().OfType<TextBox>().FirstOrDefault();
            if (box != null)
            {
                box.Focus();
                box.SelectAll();
            }
        }

        private void OnPlantNodeNameKeyDown(object? sender, KeyEventArgs e)
        {
            if (sender is not TextBox box || box.DataContext is not PlantTreeNode node) return;
            if (e.Key == Key.Enter && DataContext is MainViewModel vm)
            {
                vm.Plant.RenameNode(node, box.Text ?? "");
                box.Text = node.Name;
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                box.Text = node.Name;
                e.Handled = true;
            }
        }

        private void OnPlantNodeNameLostFocus(object? sender, RoutedEventArgs e)
        {
            if (sender is TextBox box && box.DataContext is PlantTreeNode node && DataContext is MainViewModel vm)
            {
                vm.Plant.RenameNode(node, box.Text ?? "");
                box.Text = node.Name;
            }
        }

        private void OnStationNameKeyDown(object? sender, KeyEventArgs e)
        {
            if (sender is not TextBox box) return;
            if (box.DataContext is not StationInspectorViewModel inspector) return;
            if (e.Key == Key.Enter)
            {
                inspector.Name = box.Text ?? "";
                box.Text = inspector.Name;
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                // Esc reverts the uncommitted text (the binding commits on LostFocus).
                box.Text = inspector.Name;
                e.Handled = true;
            }
        }

        /// <summary>Enter commits the optional process / buffer text fields (LostFocus commits them otherwise).</summary>
        private void OnStationFieldKeyDown(object? sender, KeyEventArgs e)
        {
            if (sender is not TextBox box) return;
            if (box.DataContext is not StationInspectorViewModel inspector) return;
            if (e.Key == Key.Escape)
            {
                // Esc reverts the uncommitted text to the inspector's current value.
                box.Text = box.Name switch
                {
                    "StationCycleSamplesBox" => inspector.CycleSamples,
                    "StationSetupBox" => inspector.SetupText,
                    "StationMtbfBox" => inspector.MtbfText,
                    "StationMttrBox" => inspector.MttrText,
                    "StationBufferInBox" => inspector.BufferInText,
                    "StationBufferOutBox" => inspector.BufferOutText,
                    _ => box.Text
                };
                e.Handled = true;
                return;
            }
            if (e.Key != Key.Enter) return;
            string text = box.Text ?? "";
            switch (box.Name)
            {
                case "StationCycleSamplesBox":
                    inspector.CycleSamples = text;
                    box.Text = inspector.CycleSamples;
                    break;
                case "StationSetupBox":
                    inspector.SetupText = text;
                    box.Text = inspector.SetupText;
                    break;
                case "StationMtbfBox":
                    inspector.MtbfText = text;
                    box.Text = inspector.MtbfText;
                    break;
                case "StationMttrBox":
                    inspector.MttrText = text;
                    box.Text = inspector.MttrText;
                    break;
                case "StationBufferInBox":
                    inspector.BufferInText = text;
                    box.Text = inspector.BufferInText;
                    break;
                case "StationBufferOutBox":
                    inspector.BufferOutText = text;
                    box.Text = inspector.BufferOutText;
                    break;
                default:
                    return;
            }
            e.Handled = true;
        }

        // ======================= Workspace layout: panes, toolbar, sidebar sections =======================

        private void ToggleSidebar(object? sender, RoutedEventArgs e)
        {
            _layout.ToggleScenePane();
            ApplyPaneLayout();
        }

        private void ToggleDock(object? sender, RoutedEventArgs e)
        {
            _layout.ToggleInspectorPane();
            ApplyPaneLayout();
        }

        private void CollapseSidebar(object? sender, RoutedEventArgs e)
        {
            _layout.SetScenePaneOpen(false);
            ApplyPaneLayout();
        }

        private void ExpandSidebarFromRail(object? sender, RoutedEventArgs e)
        {
            _layout.SetScenePaneOpen(true);
            ApplyPaneLayout();
        }

        private void ToggleToolbar(object? sender, RoutedEventArgs e)
        {
            _layout.ToggleToolbar();
            ApplyToolbarVisibility();
        }

        private void ApplyToolbarVisibility()
        {
            bool visible = _layout.ToolbarVisible;
            // Hide the whole toolbar border so its Auto grid row collapses to zero height; a small expand
            // button in the title bar takes over while the toolbar is hidden (no empty band below the title bar).
            if (ToolbarBorder != null)
                ToolbarBorder.IsVisible = visible;
            if (ToolbarContent != null)
                ToolbarContent.IsVisible = visible;
            if (ToolbarChevronUp != null)
                ToolbarChevronUp.IsVisible = visible;
            if (ToolbarChevronDown != null)
                ToolbarChevronDown.IsVisible = !visible;
            if (ToolbarExpandButton != null)
                ToolbarExpandButton.IsVisible = !visible;
            UpdateToolbarToggle();
        }

        private void UpdateToolbarToggle()
        {
            var L = LocalizationService.Instance;
            string key = _layout.ToolbarVisible ? "TipToolbarCollapse" : "TipToolbarExpand";
            if (ToolbarCollapseButton != null)
            {
                ToolTip.SetTip(ToolbarCollapseButton, L[key]);
                AutomationProperties.SetName(ToolbarCollapseButton, L[key]);
            }
            if (ToolbarExpandButton != null)
            {
                ToolTip.SetTip(ToolbarExpandButton, L["TipToolbarExpand"]);
                AutomationProperties.SetName(ToolbarExpandButton, L["TipToolbarExpand"]);
            }
        }

        private void ToggleSceneSection(object? sender, RoutedEventArgs e)
        {
            _layout.ToggleSceneSection();
            ApplySidebarSections();
        }

        private void ToggleSceneToolsSection(object? sender, RoutedEventArgs e)
        {
            _layout.ToggleSceneTools();
            ApplySidebarSections();
        }

        private void TogglePlantSection(object? sender, RoutedEventArgs e)
        {
            _layout.TogglePlantTreeSection();
            ApplySidebarSections();
        }

        private void TogglePlantLibrarySection(object? sender, RoutedEventArgs e)
        {
            _layout.TogglePlantLibrarySection();
            ApplySidebarSections();
        }

        private void ApplySidebarSections()
        {
            bool sceneOpen = _layout.SceneSectionOpen;
            if (SceneTreeSection != null)
                SceneTreeSection.IsVisible = sceneOpen;
            if (SceneSectionToggle != null)
                SceneSectionToggle.IsChecked = sceneOpen;
            if (SceneChevronDown != null)
                SceneChevronDown.IsVisible = sceneOpen;
            if (SceneChevronRight != null)
                SceneChevronRight.IsVisible = !sceneOpen;

            bool toolsOpen = _layout.SceneToolsOpen;
            if (SceneToolsSection != null)
                SceneToolsSection.IsVisible = toolsOpen;
            if (ToolsSectionToggle != null)
                ToolsSectionToggle.IsChecked = toolsOpen;
            if (ToolsChevronDown != null)
                ToolsChevronDown.IsVisible = toolsOpen;
            if (ToolsChevronRight != null)
                ToolsChevronRight.IsVisible = !toolsOpen;

            bool plantOpen = _layout.PlantTreeSectionOpen;
            bool libraryOpen = _layout.PlantLibrarySectionOpen;
            if (PlantTreeSection != null)
                PlantTreeSection.IsVisible = plantOpen;
            if (PlantLibrarySection != null)
                PlantLibrarySection.IsVisible = libraryOpen;
            if (PlantTabGrid != null && PlantTabGrid.RowDefinitions.Count >= 4)
            {
                // Both sections share the remaining height (3:2 so the hierarchy keeps the larger share); a
                // collapsed section releases its row so the other one takes all the space, and a very short
                // sidebar shrinks the library list instead of letting the hierarchy overlay it.
                PlantTabGrid.RowDefinitions[1].Height = !plantOpen ? new GridLength(0)
                    : libraryOpen ? new GridLength(3, GridUnitType.Star) : new GridLength(1, GridUnitType.Star);
                PlantTabGrid.RowDefinitions[3].Height = !libraryOpen ? new GridLength(0)
                    : plantOpen ? new GridLength(2, GridUnitType.Star) : new GridLength(1, GridUnitType.Star);
            }
            if (PlantSectionToggle != null)
                PlantSectionToggle.IsChecked = plantOpen;
            if (PlantChevronDown != null)
                PlantChevronDown.IsVisible = plantOpen;
            if (PlantChevronRight != null)
                PlantChevronRight.IsVisible = !plantOpen;
            if (PlantLibrarySectionToggle != null)
                PlantLibrarySectionToggle.IsChecked = libraryOpen;
            if (PlantLibraryChevronDown != null)
                PlantLibraryChevronDown.IsVisible = libraryOpen;
            if (PlantLibraryChevronRight != null)
                PlantLibraryChevronRight.IsVisible = !libraryOpen;
        }

        // ======================= Drag-resizable side panels (sidebar / inspector widths) =======================

        private Border? _activeGrip;
        private bool _activeGripResizesSidebar;
        private double _gripStartX;
        private double _gripStartWidth;

        private void OnSidebarGripPointerPressed(object? sender, PointerPressedEventArgs e)
            => BeginGripDrag(sender as Border, e, resizesSidebar: true);

        private void OnInspectorGripPointerPressed(object? sender, PointerPressedEventArgs e)
            => BeginGripDrag(sender as Border, e, resizesSidebar: false);

        /// <summary>
        /// Start dragging a pane edge. The grip captures the pointer so the drag keeps tracking outside the
        /// thin strip; a double-click restores the default width instead. Widths are clamped by the layout state.
        /// </summary>
        private void BeginGripDrag(Border? grip, PointerPressedEventArgs e, bool resizesSidebar)
        {
            if (grip == null || RootGrid == null) return;
            var point = e.GetCurrentPoint(RootGrid);
            if (!point.Properties.IsLeftButtonPressed) return;
            e.Handled = true;
            grip.Focus();
            if (e.ClickCount == 2)
            {
                if (resizesSidebar) _layout.ResetSidebarWidth();
                else _layout.ResetInspectorWidth();
                ApplyPaneLayout();
                return;
            }
            _activeGrip = grip;
            _activeGripResizesSidebar = resizesSidebar;
            _gripStartX = point.Position.X;
            _gripStartWidth = resizesSidebar ? _layout.SidebarWidth : _layout.InspectorWidth;
            grip.Classes.Add("dragging");
            e.Pointer.Capture(grip);
        }

        private void OnSidebarGripPointerMoved(object? sender, PointerEventArgs e) => ContinueGripDrag(sender as Border, e);

        private void OnInspectorGripPointerMoved(object? sender, PointerEventArgs e) => ContinueGripDrag(sender as Border, e);

        private void ContinueGripDrag(Border? grip, PointerEventArgs e)
        {
            if (_activeGrip == null || !ReferenceEquals(grip, _activeGrip) || RootGrid == null) return;
            var point = e.GetCurrentPoint(RootGrid);
            if (!point.Properties.IsLeftButtonPressed)
            {
                EndGripDrag();
                return;
            }
            // The boundary follows the pointer: dragging the sidebar's right edge to the right widens the
            // sidebar, while dragging the inspector's left edge to the left widens the inspector.
            double dx = point.Position.X - _gripStartX;
            double target = _gripStartWidth + (_activeGripResizesSidebar ? dx : -dx);
            if (_activeGripResizesSidebar) _layout.SetSidebarWidth(Math.Round(target));
            else _layout.SetInspectorWidth(Math.Round(target));
            ApplyPaneLayout();
            e.Handled = true;
        }

        private void OnSidebarGripPointerReleased(object? sender, PointerReleasedEventArgs e) => EndGripDrag(sender as Border, e);

        private void OnInspectorGripPointerReleased(object? sender, PointerReleasedEventArgs e) => EndGripDrag(sender as Border, e);

        private void EndGripDrag(Border? grip, PointerReleasedEventArgs e)
        {
            if (_activeGrip == null || !ReferenceEquals(grip, _activeGrip)) return;
            EndGripDrag();
            e.Handled = true;
        }

        private void OnSidebarGripPointerCaptureLost(object? sender, PointerCaptureLostEventArgs e) => EndGripDrag(sender as Border);

        private void OnInspectorGripPointerCaptureLost(object? sender, PointerCaptureLostEventArgs e) => EndGripDrag(sender as Border);

        private void EndGripDrag(Border? grip = null)
        {
            if (_activeGrip == null) return;
            if (grip != null && !ReferenceEquals(grip, _activeGrip)) return;
            var active = _activeGrip;
            _activeGrip = null;
            active.Classes.Remove("dragging");
        }

        private void OnSidebarGripKeyDown(object? sender, KeyEventArgs e) => HandleGripKey(e, resizesSidebar: true);

        private void OnInspectorGripKeyDown(object? sender, KeyEventArgs e) => HandleGripKey(e, resizesSidebar: false);

        /// <summary>
        /// Keyboard resizing for a focused grip: Left / Right move the pane edge in the arrow's direction
        /// (Left narrows the sidebar, widens the inspector), Shift takes a coarser step and Home resets the
        /// default width (like a double-click).
        /// </summary>
        private void HandleGripKey(KeyEventArgs e, bool resizesSidebar)
        {
            double step = (e.KeyModifiers & KeyModifiers.Shift) != 0
                ? WorkspaceLayoutState.ResizeKeyboardStep * 3
                : WorkspaceLayoutState.ResizeKeyboardStep;
            switch (e.Key)
            {
                case Key.Left:
                case Key.Right:
                    double direction = e.Key == Key.Right ? 1 : -1;
                    double delta = resizesSidebar ? direction * step : -direction * step;
                    if (resizesSidebar) _layout.ResizeSidebarBy(delta);
                    else _layout.ResizeInspectorBy(delta);
                    ApplyPaneLayout();
                    e.Handled = true;
                    break;
                case Key.Home:
                    if (resizesSidebar) _layout.ResetSidebarWidth();
                    else _layout.ResetInspectorWidth();
                    ApplyPaneLayout();
                    e.Handled = true;
                    break;
            }
        }
    }
}
