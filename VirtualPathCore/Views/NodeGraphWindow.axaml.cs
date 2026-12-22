using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using VirtualPathCore.Controls;
using VirtualPathCore.Models;
using VirtualPathCore.Services;
using VirtualPathCore.Services.Graph;
using VirtualPathCore.ViewModels;

namespace VirtualPathCore.Views;

/// <summary>
/// Node graph editor window: scene-building graph (procedural geometry → arrays → scene output)
/// and logic graph (event/action visual scripting with a runtime). Hosts the custom-drawn
/// <see cref="NodeGraphControl"/>, a searchable node palette and a schema-driven parameter inspector.
/// </summary>
public partial class NodeGraphWindow : Window
{
    private MainViewModel? _vm;
    private NodeGraphKind _kind = NodeGraphKind.Scene;
    private string? _selectedNodeId;
    private GraphDocument? _beforeSnapshot;
    private bool _suppressGraphChanged;
    private bool _refreshing;
    private readonly DispatcherTimer _statusTimer;

    public NodeGraphWindow()
    {
        InitializeComponent();
        UiMotion.AttachDialogEntrance(this);

        Canvas.SelectionChanged += OnCanvasSelectionChanged;
        Canvas.EditStarting += OnCanvasEditStarting;
        Canvas.EditCompleted += OnCanvasEditCompleted;
        AutoBakeCheck.PropertyChanged += (_, e) =>
        {
            if (e.Property == CheckBox.IsCheckedProperty && _vm != null)
                _vm.AutoBakeGraph = AutoBakeCheck.IsChecked == true;
        };

        KeyDown += OnWindowKeyDown;
        Opened += (_, _) =>
        {
            RefreshAll();
            Canvas.FitToContent();
        };
        Closed += OnWindowClosed;
        DataContextChanged += OnDataContextChanged;
        LocalizationService.Instance.LanguageChanged += OnLanguageChanged;

        _statusTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
        _statusTimer.Tick += (_, _) =>
        {
            if (_kind == NodeGraphKind.Logic)
                UpdateStatus();
        };
        _statusTimer.Start();
    }

    private static LocalizationService L => LocalizationService.Instance;

    private GraphDocument? CurrentGraph => _vm?.GetGraph(_kind);

    private static IBrush Brush(string key)
        => Application.Current?.TryFindResource(key, out var value) == true && value is IBrush brush ? brush : Brushes.Gray;

    private static float ParseFloat(string text)
        => float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : 0f;

    // ---------- lifecycle ----------

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (_vm != null)
            _vm.GraphChanged -= OnVmGraphChanged;
        _vm = DataContext as MainViewModel;
        if (_vm != null)
        {
            _vm.GraphChanged += OnVmGraphChanged;
            AutoBakeCheck.IsChecked = _vm.AutoBakeGraph;
            if (IsVisible)
                RefreshAll();
        }
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        _statusTimer.Stop();
        LocalizationService.Instance.LanguageChanged -= OnLanguageChanged;
        if (_vm != null)
            _vm.GraphChanged -= OnVmGraphChanged;
    }

    private void OnLanguageChanged()
    {
        if (!IsVisible) return;
        BuildPalette();
        BuildAddMenu();
        RebuildInspector();
        UpdateStatus();
    }

    private void OnVmGraphChanged()
    {
        if (_suppressGraphChanged) return;
        if (_selectedNodeId != null && CurrentGraph?.FindNode(_selectedNodeId) == null)
            _selectedNodeId = null;
        RefreshAll();
    }

    private void RefreshAll()
    {
        if (_vm == null || _refreshing) return;
        _refreshing = true;
        try
        {
            SceneGraphTab.IsChecked = _kind == NodeGraphKind.Scene;
            LogicGraphTab.IsChecked = _kind == NodeGraphKind.Logic;
            SceneActions.IsVisible = _kind == NodeGraphKind.Scene;
            LogicActions.IsVisible = _kind == NodeGraphKind.Logic;
            AutoBakeCheck.IsChecked = _vm.AutoBakeGraph;

            Canvas.Kind = _kind;
            Canvas.Document = CurrentGraph;
            Canvas.SelectedNodeId = _selectedNodeId;
            Canvas.InvalidateVisual();

            BuildPalette();
            BuildAddMenu();
            RebuildInspector();
            UpdateDeleteButton();
            UpdateStatus();
        }
        finally
        {
            _refreshing = false;
        }
    }

    // ---------- palette & add menu ----------

    private void BuildPalette()
    {
        PalettePanel.Children.Clear();
        string query = (PaletteSearch.Text ?? "").Trim();
        var defs = NodeRegistry.ForKind(_kind)
            .Where(d => query.Length == 0
                        || L[d.TitleKey].Contains(query, StringComparison.OrdinalIgnoreCase)
                        || d.Type.Contains(query, StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (defs.Count == 0)
        {
            PalettePanel.Children.Add(new TextBlock
            {
                Text = L["NgSearchNoResults"], FontSize = 11.5, Foreground = Brush("TextTertiaryBrush"),
                Margin = new Thickness(6, 8, 0, 0)
            });
            return;
        }

        foreach (var group in defs.GroupBy(d => d.CategoryKey))
        {
            var header = new TextBlock
            {
                Text = L[group.Key], FontSize = 10, FontWeight = FontWeight.SemiBold,
                Foreground = Brush("TextTertiaryBrush"), Margin = new Thickness(6, 8, 0, 2)
            };
            PalettePanel.Children.Add(header);
            foreach (var def in group)
            {
                string type = def.Type;
                var button = new Button
                {
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Left,
                    Padding = new Thickness(8, 5),
                    MinHeight = 28,
                    Content = new TextBlock { Text = L[def.TitleKey], FontSize = 12, TextWrapping = TextWrapping.Wrap }
                };
                button.Classes.Add("ghost");
                button.Click += (_, _) => AddNode(type);
                PalettePanel.Children.Add(button);
            }
        }
    }

    private void BuildAddMenu()
    {
        var flyout = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
        foreach (var group in NodeRegistry.ForKind(_kind).GroupBy(d => d.CategoryKey))
        {
            var category = new MenuItem { Header = L[group.Key] };
            foreach (var def in group)
            {
                string type = def.Type;
                var item = new MenuItem { Header = L[def.TitleKey] };
                item.Click += (_, _) => AddNode(type);
                category.Items.Add(item);
            }
            flyout.Items.Add(category);
        }
        AddNodeButton.Flyout = flyout;
    }

    private void OnPaletteSearchChanged(object? sender, TextChangedEventArgs e) => BuildPalette();

    private void AddNode(string type)
    {
        var graph = CurrentGraph;
        if (_vm == null || graph == null) return;
        var before = graph.Clone();
        var center = Canvas.GetViewportCenterWorld();
        int offset = graph.Nodes.Count % 5;
        double x = Math.Round((center.X - NodeGraphControl.NodeWidth / 2 + offset * 56) / 8) * 8;
        double y = Math.Round((center.Y - 44 + offset * 56) / 8) * 8;
        var node = NodeRegistry.CreateNode(type, x, y);
        graph.Nodes.Add(node);
        _selectedNodeId = node.Id;
        CommitLocal(before, graph.Clone(), "Add " + type);
        Canvas.SelectedNodeId = node.Id;
        Canvas.InvalidateVisual();
        RebuildInspector();
        UpdateDeleteButton();
        UpdateStatus();
    }

    private void DeleteSelectedNode()
    {
        var graph = CurrentGraph;
        string? id = _selectedNodeId;
        if (_vm == null || graph == null || id == null) return;
        var node = graph.FindNode(id);
        if (node == null) return;
        var before = graph.Clone();
        graph.Connections.RemoveAll(c => c.FromNode == id || c.ToNode == id);
        graph.Nodes.Remove(node);
        _selectedNodeId = null;
        CommitLocal(before, graph.Clone(), "Delete " + node.Type);
        Canvas.SelectedNodeId = null;
        Canvas.InvalidateVisual();
        RefreshAll();
    }

    // ---------- canvas edit plumbing ----------

    private void OnCanvasSelectionChanged(string? id)
    {
        _selectedNodeId = id;
        UpdateDeleteButton();
        RebuildInspector();
    }

    private void OnCanvasEditStarting()
    {
        _beforeSnapshot = CurrentGraph?.Clone();
    }

    private void OnCanvasEditCompleted(string description)
    {
        if (_vm == null || _beforeSnapshot == null || CurrentGraph == null)
        {
            _beforeSnapshot = null;
            return;
        }
        var before = _beforeSnapshot;
        _beforeSnapshot = null;
        CommitLocal(before, CurrentGraph.Clone(), description);
        UpdateStatus();
    }

    private void CommitLocal(GraphDocument before, GraphDocument after, string description, string? mergeKey = null)
    {
        if (_vm == null) return;
        _suppressGraphChanged = true;
        try
        {
            _vm.CommitGraphEdit(_kind, before, after, description, mergeKey);
        }
        finally
        {
            _suppressGraphChanged = false;
        }
        Canvas.Document = CurrentGraph;
    }

    private void UpdateDeleteButton()
        => DeleteNodeButton.IsEnabled = _selectedNodeId != null && CurrentGraph?.FindNode(_selectedNodeId) != null;

    // ---------- inspector ----------

    private void RebuildInspector()
    {
        InspectorPanel.Children.Clear();
        var graph = CurrentGraph;
        var node = graph?.FindNode(_selectedNodeId);
        var def = node != null ? NodeRegistry.Find(node.Type) : null;

        if (node == null || def == null)
        {
            InspectorPanel.Children.Add(new TextBlock
            {
                Text = L["NgNoSelection"], FontSize = 12, Foreground = Brush("TextSecondaryBrush"),
                TextWrapping = TextWrapping.Wrap
            });
            InspectorPanel.Children.Add(new TextBlock
            {
                Text = L[_kind == NodeGraphKind.Scene ? "NgHelpScene" : "NgHelpLogic"],
                FontSize = 11.5, Foreground = Brush("TextTertiaryBrush"), TextWrapping = TextWrapping.Wrap, LineHeight = 17
            });
            return;
        }

        InspectorPanel.Children.Add(new TextBlock
        {
            Text = L[def.TitleKey], FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = Brush("TextPrimaryBrush")
        });
        InspectorPanel.Children.Add(new TextBlock
        {
            Text = L[def.DescriptionKey], FontSize = 11.5, Foreground = Brush("TextTertiaryBrush"),
            TextWrapping = TextWrapping.Wrap, LineHeight = 17
        });

        if (def.Params.Length > 0)
        {
            InspectorPanel.Children.Add(new Border { Height = 1, Background = Brush("DividerBrush"), Margin = new Thickness(0, 2) });
            foreach (var param in def.Params)
                InspectorPanel.Children.Add(BuildParamEditor(node, param));
        }

        var delete = new Button
        {
            Content = L["NgDeleteNode"], HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 0)
        };
        delete.Classes.Add("danger");
        delete.Click += (_, _) => DeleteSelectedNode();
        InspectorPanel.Children.Add(delete);
    }

    private Control BuildParamEditor(GraphNodeData node, NodeParamDef param)
    {
        string label = L[param.LabelKey];
        switch (param.Kind)
        {
            case NodeParamKind.Float:
            case NodeParamKind.Int:
            {
                bool isInt = param.Kind == NodeParamKind.Int;
                float current = isInt
                    ? node.GetInt(param.Id, (int)MathF.Round(ParseFloat(param.DefaultValue)))
                    : node.GetFloat(param.Id, ParseFloat(param.DefaultValue));
                var field = new SliderField
                {
                    Label = label, ShowSlider = false, StretchLabel = true, FieldWidth = 88,
                    Format = isInt ? "0" : param.Format,
                    Increment = isInt ? 1f : (param.Step > 0f ? param.Step : 0.1f),
                    Minimum = float.IsNegativeInfinity(param.Min) ? -100000f : param.Min,
                    Maximum = float.IsPositiveInfinity(param.Max) ? 100000f : param.Max,
                    Value = current
                };
                field.PropertyChanged += (_, e) =>
                {
                    if (e.Property != SliderField.ValueProperty) return;
                    string value = isInt
                        ? ((int)MathF.Round(field.Value)).ToString(CultureInfo.InvariantCulture)
                        : field.Value.ToString("R", CultureInfo.InvariantCulture);
                    EditParam(node.Id, param, value);
                };
                return field;
            }
            case NodeParamKind.Bool:
            {
                var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
                grid.Children.Add(new TextBlock
                {
                    Text = label, FontSize = 11.5, Foreground = Brush("TextSecondaryBrush"), VerticalAlignment = VerticalAlignment.Center
                });
                var check = new CheckBox
                {
                    IsChecked = node.GetBool(param.Id, param.DefaultValue == "true"),
                    HorizontalAlignment = HorizontalAlignment.Right
                };
                Grid.SetColumn(check, 1);
                check.PropertyChanged += (_, e) =>
                {
                    if (e.Property != CheckBox.IsCheckedProperty) return;
                    EditParam(node.Id, param, check.IsChecked == true ? "true" : "false");
                };
                grid.Children.Add(check);
                return grid;
            }
            case NodeParamKind.Enum:
            {
                var options = param.Options ?? Array.Empty<string>();
                var labels = options.Select((o, i) =>
                    param.OptionLabelKeys != null && i < param.OptionLabelKeys.Length ? L[param.OptionLabelKeys[i]] : o).ToArray();
                var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,116"), ColumnSpacing = 8 };
                grid.Children.Add(new TextBlock
                {
                    Text = label, FontSize = 11.5, Foreground = Brush("TextSecondaryBrush"), VerticalAlignment = VerticalAlignment.Center
                });
                var combo = new ComboBox
                {
                    ItemsSource = labels,
                    SelectedIndex = Math.Max(0, Array.IndexOf(options, node.GetString(param.Id, param.DefaultValue))),
                    HorizontalAlignment = HorizontalAlignment.Stretch, FontSize = 11, Height = 28, MinHeight = 28,
                    Padding = new Thickness(8, 0)
                };
                Grid.SetColumn(combo, 1);
                combo.SelectionChanged += (_, _) =>
                {
                    int index = combo.SelectedIndex;
                    if (index >= 0 && index < options.Length)
                        EditParam(node.Id, param, options[index]);
                };
                grid.Children.Add(combo);
                return grid;
            }
            case NodeParamKind.SceneObjectRef:
            {
                var names = CollectSceneObjectNames();
                string current = node.GetString(param.Id, "");
                var display = new List<string> { L["NgTargetNone"] };
                display.AddRange(names);
                if (current.Length > 0 && !names.Contains(current))
                    display.Add(current);
                int selected = current.Length == 0 ? 0 : display.IndexOf(current);
                if (selected < 0) selected = 0;

                var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,116"), ColumnSpacing = 8 };
                grid.Children.Add(new TextBlock
                {
                    Text = label, FontSize = 11.5, Foreground = Brush("TextSecondaryBrush"), VerticalAlignment = VerticalAlignment.Center
                });
                var combo = new ComboBox
                {
                    ItemsSource = display, SelectedIndex = selected,
                    HorizontalAlignment = HorizontalAlignment.Stretch, FontSize = 11, Height = 28, MinHeight = 28,
                    Padding = new Thickness(8, 0)
                };
                Grid.SetColumn(combo, 1);
                combo.SelectionChanged += (_, _) =>
                {
                    int index = combo.SelectedIndex;
                    if (index < 0) return;
                    string value = index == 0 ? "" : display[index];
                    EditParam(node.Id, param, value);
                };
                grid.Children.Add(combo);
                return grid;
            }
            default:
                return new TextBlock { Text = label, FontSize = 11.5 };
        }
    }

    private List<string> CollectSceneObjectNames()
    {
        var names = new List<string>();
        if (_vm == null) return names;
        void Walk(SceneObjectViewModel vm)
        {
            names.Add(vm.Name);
            foreach (var child in vm.Children)
                Walk(child);
        }
        foreach (var root in _vm.SceneObjects)
            Walk(root);
        return names;
    }

    private void EditParam(string nodeId, NodeParamDef param, string value)
    {
        var graph = CurrentGraph;
        if (_vm == null || graph == null) return;
        var node = graph.FindNode(nodeId);
        if (node == null || node.GetString(param.Id) == value) return;
        var before = graph.Clone();
        node.Parameters[param.Id] = value;
        var after = graph.Clone();
        CommitLocal(before, after, "Edit " + param.Id, $"{_kind}:{nodeId}:{param.Id}");
        UpdateStatus();
    }

    // ---------- toolbar actions ----------

    private void OnSceneGraphTabClick(object? sender, RoutedEventArgs e) => SwitchKind(NodeGraphKind.Scene);

    private void OnLogicGraphTabClick(object? sender, RoutedEventArgs e) => SwitchKind(NodeGraphKind.Logic);

    private void SwitchKind(NodeGraphKind kind)
    {
        if (_kind == kind)
        {
            RefreshAll();
            return;
        }
        _kind = kind;
        _selectedNodeId = null;
        RefreshAll();
        Canvas.FitToContent();
    }

    private void OnBakeClick(object? sender, RoutedEventArgs e)
    {
        _vm?.BakeSceneGraphCommand.Execute(null);
        UpdateStatus();
    }

    private void OnRunClick(object? sender, RoutedEventArgs e)
    {
        _vm?.PlayAnimationCommand.Execute(null);
        UpdateStatus();
    }

    private void OnPauseClick(object? sender, RoutedEventArgs e)
    {
        _vm?.PauseAnimationCommand.Execute(null);
        UpdateStatus();
    }

    private void OnResetClick(object? sender, RoutedEventArgs e)
    {
        _vm?.StopAnimationCommand.Execute(null);
        UpdateStatus();
    }

    private void OnDeleteNodeClick(object? sender, RoutedEventArgs e) => DeleteSelectedNode();

    private void OnFitViewClick(object? sender, RoutedEventArgs e) => Canvas.FitToContent();

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Source is TextBox)
            return;
        if (e.Key is Key.Delete or Key.Back)
        {
            DeleteSelectedNode();
            e.Handled = true;
            return;
        }
        if (e.KeyModifiers == KeyModifiers.Control && e.Key == Key.Z)
        {
            _vm?.UndoCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.KeyModifiers == KeyModifiers.Control && e.Key == Key.Y)
        {
            _vm?.RedoCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.KeyModifiers == (KeyModifiers.Control | KeyModifiers.Shift) && e.Key == Key.Z)
        {
            _vm?.RedoCommand.Execute(null);
            e.Handled = true;
        }
    }

    // ---------- status ----------

    private void UpdateStatus()
    {
        var graph = CurrentGraph;
        if (graph == null)
        {
            StatusText.Text = "";
            return;
        }
        int nodes = graph.Nodes.Count;
        int links = graph.Connections.Count;
        if (_kind == NodeGraphKind.Scene)
        {
            var result = SceneGraphEvaluator.Evaluate(graph);
            StatusText.Text = result.Errors.Count > 0
                ? string.Format(L["NgStatusErrors"], nodes, links, result.Errors.Count)
                : string.Format(L["NgSceneStatus"], nodes, links, result.Items.Count);
        }
        else
        {
            if (nodes == 0)
                StatusText.Text = L["NgLogicNoNodes"];
            else if (_vm != null && _vm.IsScriptActive)
                StatusText.Text = string.Format(L["NgLogicStatus"], nodes, links, _vm.ScriptTime, _vm.ScriptTicks);
            else
                StatusText.Text = string.Format(L["NgStatusFormat"], nodes, links);
        }
    }
}
