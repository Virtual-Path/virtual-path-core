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
/// <see cref="NodeGraphControl"/>, a searchable node palette, built-in presets and a
/// schema-driven parameter inspector.
/// </summary>
public partial class NodeGraphWindow : Window
{
    private MainViewModel? _vm;
    private NodeGraphKind _kind = NodeGraphKind.Scene;
    private readonly HashSet<string> _selectedNodeIds = new(StringComparer.Ordinal);
    private string? _primaryNodeId;
    private string? _selectedGroupId;
    private GraphDocument? _beforeSnapshot;
    private bool _suppressGraphChanged;
    private bool _refreshing;
    private readonly DispatcherTimer _statusTimer;

    // internal node clipboard (nodes + connections between them)
    private readonly List<GraphNodeData> _clipboardNodes = new();
    private readonly List<GraphConnectionData> _clipboardConnections = new();
    private int _pasteCount;

    public NodeGraphWindow()
    {
        InitializeComponent();
        UiMotion.AttachDialogEntrance(this);

        Canvas.SelectionChanged += OnCanvasSelectionChanged;
        Canvas.EditStarting += OnCanvasEditStarting;
        Canvas.EditCompleted += OnCanvasEditCompleted;
        Canvas.ContextMenuRequested += OnCanvasContextRequested;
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

    private bool HasSelection => _selectedNodeIds.Count > 0 || _selectedGroupId != null;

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
        BuildPresetsMenu();
        RebuildInspector();
        UpdateStatus();
    }

    private void OnVmGraphChanged()
    {
        if (_suppressGraphChanged) return;
        var graph = CurrentGraph;
        if (graph != null)
        {
            _selectedNodeIds.RemoveWhere(id => graph.FindNode(id) == null);
            if (_primaryNodeId != null && graph.FindNode(_primaryNodeId) == null)
                _primaryNodeId = _selectedNodeIds.LastOrDefault();
            if (_selectedGroupId != null && graph.FindGroup(_selectedGroupId) == null)
                _selectedGroupId = null;
        }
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

            Canvas.SetDocument(CurrentGraph, _kind);
            Canvas.SetSelection(_selectedNodeIds, _primaryNodeId, _selectedGroupId);

            BuildPalette();
            BuildAddMenu();
            BuildPresetsMenu();
            RebuildInspector();
            UpdateDeleteButton();
            UpdateStatus();
        }
        finally
        {
            _refreshing = false;
        }
    }

    // ---------- palette, add menu, presets ----------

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
            PalettePanel.Children.Add(new TextBlock
            {
                Text = L[group.Key], FontSize = 10, FontWeight = FontWeight.SemiBold,
                Foreground = Brush("TextTertiaryBrush"), Margin = new Thickness(6, 8, 0, 2)
            });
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

    private void BuildPresetsMenu()
    {
        var flyout = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
        foreach (var preset in GraphPresets.ForKind(_kind))
        {
            string id = preset.Id;
            var item = new MenuItem { Header = L[preset.TitleKey] };
            ToolTip.SetTip(item, L[preset.DescriptionKey]);
            item.Click += (_, _) => LoadPreset(id);
            flyout.Items.Add(item);
        }
        PresetsButton.Flyout = flyout;
    }

    private void LoadPreset(string id)
    {
        var graph = CurrentGraph;
        var preset = GraphPresets.Find(id);
        if (_vm == null || graph == null || preset == null) return;
        var before = graph.Clone();
        var document = preset.Build();
        _selectedNodeIds.Clear();
        _primaryNodeId = null;
        _selectedGroupId = null;
        CommitLocal(before, document, "Load preset " + preset.Id);
        RefreshAll();
        Canvas.FitToContent();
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
        _selectedNodeIds.Clear();
        _selectedNodeIds.Add(node.Id);
        _primaryNodeId = node.Id;
        _selectedGroupId = null;
        CommitLocal(before, graph.Clone(), "Add " + type);
        Canvas.SetSelection(_selectedNodeIds, _primaryNodeId, null);
        Canvas.InvalidateVisual();
        RebuildInspector();
        UpdateDeleteButton();
        UpdateStatus();
    }

    // ---------- selection, copy / paste, grouping ----------

    private void OnCanvasSelectionChanged()
    {
        _selectedNodeIds.Clear();
        foreach (var id in Canvas.SelectedNodeIds)
            _selectedNodeIds.Add(id);
        _primaryNodeId = Canvas.SelectedNodeId;
        _selectedGroupId = Canvas.SelectedGroupId;
        UpdateDeleteButton();
        RebuildInspector();
    }

    private void DeleteSelection()
    {
        var graph = CurrentGraph;
        if (_vm == null || graph == null) return;
        if (_selectedGroupId != null)
        {
            UngroupSelected();
            return;
        }
        if (_selectedNodeIds.Count == 0) return;

        var before = graph.Clone();
        var ids = _selectedNodeIds.ToList();
        graph.Connections.RemoveAll(c => _selectedNodeIds.Contains(c.FromNode) || _selectedNodeIds.Contains(c.ToNode));
        graph.Nodes.RemoveAll(n => _selectedNodeIds.Contains(n.Id));
        _selectedNodeIds.Clear();
        _primaryNodeId = null;
        CommitLocal(before, graph.Clone(), "Delete nodes");
        Canvas.SetSelection(null, null, null);
        Canvas.InvalidateVisual();
        RefreshAll();
    }

    private void CopySelected()
    {
        var graph = CurrentGraph;
        if (graph == null || _selectedNodeIds.Count == 0) return;
        _clipboardNodes.Clear();
        _clipboardConnections.Clear();
        foreach (var node in graph.Nodes)
        {
            if (_selectedNodeIds.Contains(node.Id))
                _clipboardNodes.Add(node.Clone());
        }
        foreach (var connection in graph.Connections)
        {
            if (_selectedNodeIds.Contains(connection.FromNode) && _selectedNodeIds.Contains(connection.ToNode))
                _clipboardConnections.Add(connection.Clone());
        }
        _pasteCount = 0;
    }

    private void PasteClipboard()
    {
        var graph = CurrentGraph;
        if (_vm == null || graph == null || _clipboardNodes.Count == 0) return;
        var before = graph.Clone();
        _pasteCount++;
        double offset = 40.0 * _pasteCount;
        var idMap = new Dictionary<string, string>(StringComparer.Ordinal);
        var pastedIds = new List<string>();
        foreach (var template in _clipboardNodes)
        {
            var node = template.Clone();
            string oldId = node.Id;
            node.Id = Guid.NewGuid().ToString("N");
            node.X += offset;
            node.Y += offset;
            idMap[oldId] = node.Id;
            graph.Nodes.Add(node);
            pastedIds.Add(node.Id);
        }
        foreach (var template in _clipboardConnections)
        {
            if (!idMap.TryGetValue(template.FromNode, out var from) || !idMap.TryGetValue(template.ToNode, out var to))
                continue;
            graph.Connections.Add(new GraphConnectionData
            {
                FromNode = from, FromPort = template.FromPort, ToNode = to, ToPort = template.ToPort
            });
        }
        _selectedNodeIds.Clear();
        foreach (var id in pastedIds)
            _selectedNodeIds.Add(id);
        _primaryNodeId = pastedIds.LastOrDefault();
        _selectedGroupId = null;
        CommitLocal(before, graph.Clone(), "Paste nodes");
        Canvas.SetSelection(_selectedNodeIds, _primaryNodeId, null);
        Canvas.InvalidateVisual();
        RebuildInspector();
        UpdateDeleteButton();
        UpdateStatus();
    }

    private void DuplicateSelected()
    {
        if (_selectedNodeIds.Count == 0) return;
        CopySelected();
        PasteClipboard();
    }

    private static (double W, double H) NodeSize(GraphNodeData node)
    {
        var def = NodeRegistry.Find(node.Type);
        int rows = Math.Max(1, Math.Max(def?.Inputs.Length ?? 0, def?.Outputs.Length ?? 0));
        return (NodeGraphControl.NodeWidth, NodeGraphControl.HeaderHeight + rows * NodeGraphControl.PortRowHeight + 12);
    }

    private void GroupSelected()
    {
        var graph = CurrentGraph;
        if (_vm == null || graph == null || _selectedNodeIds.Count == 0) return;
        double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
        foreach (var id in _selectedNodeIds)
        {
            var node = graph.FindNode(id);
            if (node == null) continue;
            var (w, h) = NodeSize(node);
            minX = Math.Min(minX, node.X);
            minY = Math.Min(minY, node.Y);
            maxX = Math.Max(maxX, node.X + w);
            maxY = Math.Max(maxY, node.Y + h);
        }
        if (minX > maxX) return;

        var before = graph.Clone();
        var group = new GraphGroupData
        {
            Title = string.Format(L["NgGroupDefaultTitle"], graph.Groups.Count + 1),
            X = Math.Round((minX - 20) / 8) * 8,
            Y = Math.Round((minY - 44) / 8) * 8,
            Width = Math.Ceiling((maxX - minX + 40) / 8) * 8,
            Height = Math.Ceiling((maxY - minY + 64) / 8) * 8
        };
        graph.Groups.Add(group);
        _selectedNodeIds.Clear();
        _primaryNodeId = null;
        _selectedGroupId = group.Id;
        CommitLocal(before, graph.Clone(), "Group nodes");
        Canvas.SetSelection(null, null, _selectedGroupId);
        Canvas.InvalidateVisual();
        RebuildInspector();
        UpdateDeleteButton();
        UpdateStatus();
    }

    private void UngroupSelected()
    {
        var graph = CurrentGraph;
        if (_vm == null || graph == null || _selectedGroupId == null) return;
        var group = graph.FindGroup(_selectedGroupId);
        if (group == null) return;
        var before = graph.Clone();
        graph.Groups.Remove(group);
        _selectedGroupId = null;
        CommitLocal(before, graph.Clone(), "Ungroup");
        Canvas.SetSelection(null, null, null);
        Canvas.InvalidateVisual();
        RefreshAll();
    }

    private void EditGroupTitle(string groupId, string title)
    {
        var graph = CurrentGraph;
        if (_vm == null || graph == null) return;
        var group = graph.FindGroup(groupId);
        if (group == null || group.Title == title) return;
        var before = graph.Clone();
        group.Title = title;
        CommitLocal(before, graph.Clone(), "Rename group", $"Group:{groupId}:Title");
        Canvas.InvalidateVisual();
    }

    private void SelectAllNodes() => Canvas.SelectAll();

    private void ClearSelection()
    {
        _selectedNodeIds.Clear();
        _primaryNodeId = null;
        _selectedGroupId = null;
        Canvas.SetSelection(null, null, null);
        UpdateDeleteButton();
        RebuildInspector();
    }

    // ---------- canvas edit plumbing ----------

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
        Canvas.SetDocument(CurrentGraph, _kind);
    }

    private void UpdateDeleteButton() => DeleteNodeButton.IsEnabled = HasSelection;

    // ---------- context menu ----------

    private void OnCanvasContextRequested(string? nodeId, string? groupId)
    {
        var menu = new ContextMenu { Placement = PlacementMode.Pointer };
        void Add(string header, Action action, bool enabled = true)
        {
            var item = new MenuItem { Header = header, IsEnabled = enabled };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }

        bool hasNodes = _selectedNodeIds.Count > 0;
        Add(L["NgCopy"], CopySelected, hasNodes);
        Add(L["NgPaste"], PasteClipboard, _clipboardNodes.Count > 0);
        Add(L["NgDuplicate"], DuplicateSelected, hasNodes);
        Add(L["NgDeleteNode"], DeleteSelection, HasSelection);
        menu.Items.Add(new Separator());
        Add(L["NgSelectAll"], SelectAllNodes, (CurrentGraph?.Nodes.Count ?? 0) > 0);
        Add(L["NgGroupSelected"], GroupSelected, hasNodes);
        Add(L["NgUngroup"], UngroupSelected, _selectedGroupId != null);
        menu.Items.Add(new Separator());
        Add(L["NgFitView"], () => Canvas.FitToContent());
        menu.Open(Canvas);
    }

    // ---------- inspector ----------

    private void RebuildInspector()
    {
        InspectorPanel.Children.Clear();
        var graph = CurrentGraph;

        // Group frame inspector
        if (_selectedGroupId != null && graph?.FindGroup(_selectedGroupId) is { } group)
        {
            InspectorPanel.Children.Add(new TextBlock
            {
                Text = L["NgGroupFrameTitle"], FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = Brush("TextPrimaryBrush")
            });
            InspectorPanel.Children.Add(new TextBlock
            {
                Text = L["NgGroupHelp"], FontSize = 11.5, Foreground = Brush("TextTertiaryBrush"),
                TextWrapping = TextWrapping.Wrap, LineHeight = 17
            });
            var titleBox = new TextBox { Text = group.Title, FontSize = 12.5, Margin = new Thickness(0, 4, 0, 0) };
            void CommitTitle()
            {
                string value = (titleBox.Text ?? "").Trim();
                if (value.Length == 0) value = group.Title;
                EditGroupTitle(group.Id, value);
            }
            titleBox.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    CommitTitle();
                    e.Handled = true;
                }
            };
            titleBox.LostFocus += (_, _) => CommitTitle();
            InspectorPanel.Children.Add(titleBox);
            var ungroup = new Button
            {
                Content = L["NgUngroup"], HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 0)
            };
            ungroup.Classes.Add("secondary");
            ungroup.Click += (_, _) => UngroupSelected();
            InspectorPanel.Children.Add(ungroup);
            return;
        }

        // Multi-selection summary
        if (_selectedNodeIds.Count > 1)
        {
            InspectorPanel.Children.Add(new TextBlock
            {
                Text = string.Format(L["NgMultiSelection"], _selectedNodeIds.Count), FontSize = 14,
                FontWeight = FontWeight.SemiBold, Foreground = Brush("TextPrimaryBrush")
            });
            InspectorPanel.Children.Add(new TextBlock
            {
                Text = L["NgMultiHint"], FontSize = 11.5, Foreground = Brush("TextTertiaryBrush"),
                TextWrapping = TextWrapping.Wrap, LineHeight = 17
            });
            var duplicate = new Button
            {
                Content = L["NgDuplicate"], HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0)
            };
            duplicate.Classes.Add("secondary");
            duplicate.Click += (_, _) => DuplicateSelected();
            InspectorPanel.Children.Add(duplicate);
            var groupButton = new Button
            {
                Content = L["NgGroupSelected"], HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0)
            };
            groupButton.Classes.Add("secondary");
            groupButton.Click += (_, _) => GroupSelected();
            InspectorPanel.Children.Add(groupButton);
            var delete = new Button
            {
                Content = L["NgDeleteNode"], HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0)
            };
            delete.Classes.Add("danger");
            delete.Click += (_, _) => DeleteSelection();
            InspectorPanel.Children.Add(delete);
            return;
        }

        var node = graph?.FindNode(_primaryNodeId);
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

        var deleteNode = new Button
        {
            Content = L["NgDeleteNode"], HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 0)
        };
        deleteNode.Classes.Add("danger");
        deleteNode.Click += (_, _) => DeleteSelection();
        InspectorPanel.Children.Add(deleteNode);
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
        _selectedNodeIds.Clear();
        _primaryNodeId = null;
        _selectedGroupId = null;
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

    private void OnDeleteNodeClick(object? sender, RoutedEventArgs e) => DeleteSelection();

    private void OnFitViewClick(object? sender, RoutedEventArgs e) => Canvas.FitToContent();

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Source is TextBox)
            return;

        if (e.KeyModifiers == KeyModifiers.None)
        {
            switch (e.Key)
            {
                case Key.Delete:
                case Key.Back:
                    DeleteSelection();
                    e.Handled = true;
                    return;
                case Key.Escape:
                    ClearSelection();
                    e.Handled = true;
                    return;
            }
        }

        if (e.KeyModifiers == KeyModifiers.Control)
        {
            switch (e.Key)
            {
                case Key.Z: _vm?.UndoCommand.Execute(null); e.Handled = true; return;
                case Key.Y: _vm?.RedoCommand.Execute(null); e.Handled = true; return;
                case Key.C: CopySelected(); e.Handled = true; return;
                case Key.V: PasteClipboard(); e.Handled = true; return;
                case Key.D: DuplicateSelected(); e.Handled = true; return;
                case Key.A: SelectAllNodes(); e.Handled = true; return;
                case Key.G: GroupSelected(); e.Handled = true; return;
            }
        }
        else if (e.KeyModifiers == (KeyModifiers.Control | KeyModifiers.Shift))
        {
            switch (e.Key)
            {
                case Key.Z: _vm?.RedoCommand.Execute(null); e.Handled = true; return;
                case Key.G: UngroupSelected(); e.Handled = true; return;
            }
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
