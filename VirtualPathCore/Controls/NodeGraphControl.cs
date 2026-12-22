using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using VirtualPathCore.Models;
using VirtualPathCore.Services;
using VirtualPathCore.Services.Graph;

namespace VirtualPathCore.Controls;

/// <summary>
/// Interactive node-graph canvas: pan / zoom, multi-selection (click, Ctrl+click, marquee),
/// node dragging (moves the whole selection), port-to-port wire dragging with type and cycle
/// checks, group frames and a right-click context hook. Purely custom-drawn so it stays
/// dependency-free and theme-aware.
/// </summary>
public sealed class NodeGraphControl : Control
{
    public const double NodeWidth = 190;
    public const double HeaderHeight = 26;
    public const double PortRowHeight = 20;
    public const double GroupHeaderHeight = 26;
    private const double GridStep = 32;
    private const double SnapStep = 8;

    private static readonly Color[] GroupColors =
    {
        Color.FromRgb(64, 156, 255), Color.FromRgb(210, 146, 255), Color.FromRgb(255, 159, 10),
        Color.FromRgb(48, 209, 88), Color.FromRgb(100, 210, 255), Color.FromRgb(255, 105, 97)
    };

    private enum DragMode { None, Node, Group, Pan, Wire, Marquee }

    // view transform
    private double _zoom = 1.0;
    private double _panX = 40;
    private double _panY = 30;

    // selection
    private readonly HashSet<string> _selectedNodeIds = new(StringComparer.Ordinal);
    private string? _primaryNodeId;
    private string? _selectedGroupId;

    // interaction state
    private DragMode _dragMode;
    private readonly Dictionary<string, (double X, double Y)> _dragOrigins = new(StringComparer.Ordinal);
    private GraphNodeData? _dragNode;
    private double _dragStartX, _dragStartY;
    private Point _pressOffset;
    private bool _dragMoved;
    private double _panStartX, _panStartY;
    private double _panOriginX, _panOriginY;

    private GraphGroupData? _dragGroup;
    private double _groupStartX, _groupStartY;

    private Point _marqueeStart, _marqueeEnd;
    private bool _marqueeAdditive;

    private Point _rightPressPos;
    private bool _rightDragging;
    private bool _rightMoved;
    private string? _rightNodeId;
    private string? _rightGroupId;

    // wire drag state
    private GraphNodeData? _wireNode;
    private NodePort? _wirePort;
    private bool _wireFromOutput;
    private Point _wirePointer;
    private GraphConnectionData? _pendingDisconnect;

    public NodeGraphControl()
    {
        ClipToBounds = true;
        Focusable = true;
        Loaded += (_, _) => ThemeService.Instance.ThemeChanged += OnThemeChanged;
        Unloaded += (_, _) => ThemeService.Instance.ThemeChanged -= OnThemeChanged;
    }

    public GraphDocument? Document { get; private set; }
    public NodeGraphKind Kind { get; private set; }

    /// <summary>Primary selected node (shown in the inspector), or null.</summary>
    public string? SelectedNodeId => _primaryNodeId;

    public string? SelectedGroupId => _selectedGroupId;

    public IReadOnlyCollection<string> SelectedNodeIds => _selectedNodeIds;

    /// <summary>Raised when the user changes the selection (nodes or group).</summary>
    public event Action? SelectionChanged;

    /// <summary>Raised right before the canvas mutates the document (drag start, connect, disconnect).</summary>
    public event Action? EditStarting;

    /// <summary>Raised after the canvas mutated the document; argument is a short description.</summary>
    public event Action<string>? EditCompleted;

    /// <summary>Raised on right-click (without dragging): (node id, group id) under the pointer.</summary>
    public event Action<string?, string?>? ContextMenuRequested;

    public void SetDocument(GraphDocument? document, NodeGraphKind kind)
    {
        Document = document;
        Kind = kind;
        InvalidateVisual();
    }

    /// <summary>Set selection programmatically (no SelectionChanged event).</summary>
    public void SetSelection(IEnumerable<string>? nodeIds, string? primaryNodeId, string? groupId = null)
    {
        _selectedNodeIds.Clear();
        if (nodeIds != null)
        {
            foreach (var id in nodeIds)
                _selectedNodeIds.Add(id);
        }
        _primaryNodeId = primaryNodeId != null && _selectedNodeIds.Contains(primaryNodeId)
            ? primaryNodeId
            : _selectedNodeIds.LastOrDefault();
        _selectedGroupId = groupId;
        InvalidateVisual();
    }

    public void SelectAll()
    {
        if (Document == null) return;
        _selectedNodeIds.Clear();
        foreach (var node in Document.Nodes)
            _selectedNodeIds.Add(node.Id);
        _primaryNodeId = Document.Nodes.LastOrDefault()?.Id;
        _selectedGroupId = null;
        InvalidateVisual();
        SelectionChanged?.Invoke();
    }

    private void OnThemeChanged() => InvalidateVisual();

    private static IBrush Resource(string key, IBrush fallback)
        => Application.Current?.TryFindResource(key, out var value) == true && value is IBrush brush ? brush : fallback;

    private static Color ResourceColor(string key, Color fallback)
        => Application.Current?.TryFindResource(key, out var value) == true && value is ISolidColorBrush brush ? brush.Color : fallback;

    private Point WorldToScreen(double x, double y) => new(x * _zoom + _panX, y * _zoom + _panY);

    private Point ScreenToWorld(Point p) => new((p.X - _panX) / _zoom, (p.Y - _panY) / _zoom);

    public Point GetViewportCenterWorld()
    {
        var center = ScreenToWorld(new Point(Bounds.Width / 2, Bounds.Height / 2));
        return new Point(Math.Round(center.X / SnapStep) * SnapStep, Math.Round(center.Y / SnapStep) * SnapStep);
    }

    public void FitToContent()
    {
        var doc = Document;
        if (doc == null || (doc.Nodes.Count == 0 && doc.Groups.Count == 0))
        {
            _zoom = 1.0;
            _panX = 40;
            _panY = 30;
            InvalidateVisual();
            return;
        }
        double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
        foreach (var node in doc.Nodes)
        {
            var (_, w, h) = NodeMetrics(node);
            minX = Math.Min(minX, node.X);
            minY = Math.Min(minY, node.Y);
            maxX = Math.Max(maxX, node.X + w);
            maxY = Math.Max(maxY, node.Y + h);
        }
        foreach (var group in doc.Groups)
        {
            minX = Math.Min(minX, group.X);
            minY = Math.Min(minY, group.Y);
            maxX = Math.Max(maxX, group.X + group.Width);
            maxY = Math.Max(maxY, group.Y + group.Height);
        }
        double width = Math.Max(1, Bounds.Width);
        double height = Math.Max(1, Bounds.Height);
        double contentW = maxX - minX + 100;
        double contentH = maxY - minY + 100;
        _zoom = Math.Clamp(Math.Min(width / contentW, height / contentH), 0.35, 1.4);
        _panX = (width - (maxX - minX) * _zoom) / 2 - minX * _zoom;
        _panY = (height - (maxY - minY) * _zoom) / 2 - minY * _zoom;
        InvalidateVisual();
    }

    // ---------- geometry ----------

    private static (NodeDefinition? Def, double W, double H) NodeMetrics(GraphNodeData node)
    {
        var def = NodeRegistry.Find(node.Type);
        int rows = Math.Max(1, Math.Max(def?.Inputs.Length ?? 0, def?.Outputs.Length ?? 0));
        return (def, NodeWidth, HeaderHeight + rows * PortRowHeight + 12);
    }

    private Point InputPortWorld(GraphNodeData node, int index)
        => new(node.X, node.Y + HeaderHeight + 10 + index * PortRowHeight + PortRowHeight / 2);

    private Point OutputPortWorld(GraphNodeData node, int index)
        => new(node.X + NodeWidth, node.Y + HeaderHeight + 10 + index * PortRowHeight + PortRowHeight / 2);

    private Point PortWorld(GraphNodeData node, NodeDefinition def, NodePort port, bool output)
    {
        int index = output ? Array.FindIndex(def.Outputs, p => p.Id == port.Id) : Array.FindIndex(def.Inputs, p => p.Id == port.Id);
        if (index < 0) index = 0;
        return output ? OutputPortWorld(node, index) : InputPortWorld(node, index);
    }

    private (GraphNodeData Node, NodePort Port, bool Output)? HitPort(Point screen)
    {
        var doc = Document;
        if (doc == null) return null;
        double radius = Math.Max(9, 7 * _zoom);
        for (int i = doc.Nodes.Count - 1; i >= 0; i--)
        {
            var node = doc.Nodes[i];
            var def = NodeRegistry.Find(node.Type);
            if (def == null) continue;
            for (int p = 0; p < def.Outputs.Length; p++)
            {
                var w = OutputPortWorld(node, p);
                if (Distance(WorldToScreen(w.X, w.Y), screen) <= radius)
                    return (node, def.Outputs[p], true);
            }
            for (int p = 0; p < def.Inputs.Length; p++)
            {
                var w = InputPortWorld(node, p);
                if (Distance(WorldToScreen(w.X, w.Y), screen) <= radius)
                    return (node, def.Inputs[p], false);
            }
        }
        return null;
    }

    private GraphNodeData? HitNode(Point screen)
    {
        var doc = Document;
        if (doc == null) return null;
        var world = ScreenToWorld(screen);
        for (int i = doc.Nodes.Count - 1; i >= 0; i--)
        {
            var node = doc.Nodes[i];
            var (_, w, h) = NodeMetrics(node);
            if (world.X >= node.X && world.X <= node.X + w && world.Y >= node.Y && world.Y <= node.Y + h)
                return node;
        }
        return null;
    }

    private GraphGroupData? HitGroupHeader(Point screen)
    {
        var doc = Document;
        if (doc == null) return null;
        var world = ScreenToWorld(screen);
        for (int i = doc.Groups.Count - 1; i >= 0; i--)
        {
            var group = doc.Groups[i];
            if (world.X >= group.X && world.X <= group.X + group.Width &&
                world.Y >= group.Y && world.Y <= group.Y + GroupHeaderHeight)
                return group;
        }
        return null;
    }

    private static double Distance(Point a, Point b)
    {
        double dx = a.X - b.X, dy = a.Y - b.Y;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    private static bool TypesCompatible(NodePortType output, NodePortType input)
        => output == input || (output == NodePortType.Item && input == NodePortType.Items);

    private bool WouldCreateCycle(string fromNode, string toNode)
    {
        if (fromNode == toNode) return true;
        var doc = Document;
        if (doc == null) return false;
        var stack = new Stack<string>();
        var seen = new HashSet<string>();
        stack.Push(toNode);
        while (stack.Count > 0)
        {
            string current = stack.Pop();
            if (!seen.Add(current)) continue;
            if (current == fromNode) return true;
            foreach (var connection in doc.Connections)
            {
                if (connection.FromNode == current)
                    stack.Push(connection.ToNode);
            }
        }
        return false;
    }

    private void NotifySelectionChanged()
    {
        InvalidateVisual();
        SelectionChanged?.Invoke();
    }

    private void SelectSingleNode(GraphNodeData node)
    {
        _selectedNodeIds.Clear();
        _selectedNodeIds.Add(node.Id);
        _primaryNodeId = node.Id;
        _selectedGroupId = null;
    }

    private void SelectSingleGroup(GraphGroupData group)
    {
        _selectedNodeIds.Clear();
        _primaryNodeId = null;
        _selectedGroupId = group.Id;
    }

    // ---------- input ----------

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        var point = e.GetCurrentPoint(this);
        var pos = e.GetPosition(this);

        if (point.Properties.IsRightButtonPressed)
        {
            _rightPressPos = pos;
            _rightDragging = true;
            _rightMoved = false;
            var hitNode = HitNode(pos);
            var hitGroup = hitNode == null ? HitGroupHeader(pos) : null;
            _rightNodeId = hitNode?.Id;
            _rightGroupId = hitGroup?.Id;
            if (hitNode != null && !_selectedNodeIds.Contains(hitNode.Id))
            {
                SelectSingleNode(hitNode);
                NotifySelectionChanged();
            }
            else if (hitGroup != null && _selectedGroupId != hitGroup.Id)
            {
                SelectSingleGroup(hitGroup);
                NotifySelectionChanged();
            }
            _dragMode = DragMode.Pan;
            _panStartX = pos.X;
            _panStartY = pos.Y;
            _panOriginX = _panX;
            _panOriginY = _panY;
            e.Pointer.Capture(this);
            e.Handled = true;
            return;
        }

        if (point.Properties.IsMiddleButtonPressed)
        {
            _dragMode = DragMode.Pan;
            _panStartX = pos.X;
            _panStartY = pos.Y;
            _panOriginX = _panX;
            _panOriginY = _panY;
            e.Pointer.Capture(this);
            e.Handled = true;
            return;
        }

        if (!point.Properties.IsLeftButtonPressed)
            return;

        bool ctrl = (e.KeyModifiers & KeyModifiers.Control) != 0;

        var portHit = HitPort(pos);
        if (portHit != null)
        {
            _dragMode = DragMode.Wire;
            _wireNode = portHit.Value.Node;
            _wirePort = portHit.Value.Port;
            _wireFromOutput = portHit.Value.Output;
            _wirePointer = pos;
            _pendingDisconnect = null;
            if (!_wireFromOutput)
            {
                _pendingDisconnect = Document?.Connections.FirstOrDefault(c =>
                    c.ToNode == _wireNode.Id && c.ToPort == _wirePort.Id);
            }
            e.Pointer.Capture(this);
            e.Handled = true;
            InvalidateVisual();
            return;
        }

        var node = HitNode(pos);
        if (node != null)
        {
            if (ctrl)
            {
                if (_selectedNodeIds.Contains(node.Id))
                {
                    _selectedNodeIds.Remove(node.Id);
                    if (_primaryNodeId == node.Id)
                        _primaryNodeId = _selectedNodeIds.LastOrDefault();
                }
                else
                {
                    _selectedNodeIds.Add(node.Id);
                    _primaryNodeId = node.Id;
                }
                _selectedGroupId = null;
                NotifySelectionChanged();
                e.Handled = true;
                return;
            }

            if (!_selectedNodeIds.Contains(node.Id))
            {
                SelectSingleNode(node);
                NotifySelectionChanged();
            }
            else
            {
                _selectedGroupId = null;
                _primaryNodeId = node.Id;
            }

            _dragMode = DragMode.Node;
            _dragNode = node;
            _dragStartX = node.X;
            _dragStartY = node.Y;
            _pressOffset = new Point((pos.X - _panX) / _zoom - node.X, (pos.Y - _panY) / _zoom - node.Y);
            _dragOrigins.Clear();
            foreach (var id in _selectedNodeIds)
            {
                var selected = Document?.FindNode(id);
                if (selected != null)
                    _dragOrigins[id] = (selected.X, selected.Y);
            }
            _dragMoved = false;
            e.Pointer.Capture(this);
            e.Handled = true;
            return;
        }

        var groupHit = HitGroupHeader(pos);
        if (groupHit != null)
        {
            SelectSingleGroup(groupHit);
            NotifySelectionChanged();
            _dragMode = DragMode.Group;
            _dragGroup = groupHit;
            _groupStartX = groupHit.X;
            _groupStartY = groupHit.Y;
            _pressOffset = new Point((pos.X - _panX) / _zoom - groupHit.X, (pos.Y - _panY) / _zoom - groupHit.Y);
            _dragOrigins.Clear();
            if (Document != null)
            {
                foreach (var n in Document.Nodes)
                {
                    var (_, w, h) = NodeMetrics(n);
                    double cx = n.X + w / 2, cy = n.Y + h / 2;
                    if (cx >= groupHit.X && cx <= groupHit.X + groupHit.Width && cy >= groupHit.Y && cy <= groupHit.Y + groupHit.Height)
                        _dragOrigins[n.Id] = (n.X, n.Y);
                }
            }
            _dragMoved = false;
            e.Pointer.Capture(this);
            e.Handled = true;
            return;
        }

        // Empty canvas: start a marquee selection.
        _dragMode = DragMode.Marquee;
        _marqueeStart = pos;
        _marqueeEnd = pos;
        _marqueeAdditive = ctrl;
        if (!ctrl)
        {
            bool hadSelection = _selectedNodeIds.Count > 0 || _selectedGroupId != null;
            _selectedNodeIds.Clear();
            _primaryNodeId = null;
            _selectedGroupId = null;
            if (hadSelection)
                SelectionChanged?.Invoke();
            InvalidateVisual();
        }
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var pos = e.GetPosition(this);

        if (_rightDragging && !_rightMoved && Distance(pos, _rightPressPos) > 4)
            _rightMoved = true;

        switch (_dragMode)
        {
            case DragMode.Wire:
                _wirePointer = pos;
                InvalidateVisual();
                e.Handled = true;
                break;
            case DragMode.Node:
                if (_dragNode == null) return;
                double worldX = Math.Round(((pos.X - _panX) / _zoom - _pressOffset.X) / SnapStep) * SnapStep;
                double worldY = Math.Round(((pos.Y - _panY) / _zoom - _pressOffset.Y) / SnapStep) * SnapStep;
                double dx = worldX - _dragStartX;
                double dy = worldY - _dragStartY;
                if (!_dragMoved && (Math.Abs(dx) > 0.01 || Math.Abs(dy) > 0.01))
                {
                    _dragMoved = true;
                    EditStarting?.Invoke();
                }
                if (_dragMoved)
                {
                    foreach (var pair in _dragOrigins)
                    {
                        var n = Document?.FindNode(pair.Key);
                        if (n == null) continue;
                        n.X = pair.Value.X + dx;
                        n.Y = pair.Value.Y + dy;
                    }
                    InvalidateVisual();
                }
                e.Handled = true;
                break;
            case DragMode.Group:
                if (_dragGroup == null) return;
                double gx = Math.Round(((pos.X - _panX) / _zoom - _pressOffset.X) / SnapStep) * SnapStep;
                double gy = Math.Round(((pos.Y - _panY) / _zoom - _pressOffset.Y) / SnapStep) * SnapStep;
                double gdx = gx - _groupStartX;
                double gdy = gy - _groupStartY;
                if (!_dragMoved && (Math.Abs(gdx) > 0.01 || Math.Abs(gdy) > 0.01))
                {
                    _dragMoved = true;
                    EditStarting?.Invoke();
                }
                if (_dragMoved)
                {
                    _dragGroup.X = gx;
                    _dragGroup.Y = gy;
                    foreach (var pair in _dragOrigins)
                    {
                        var n = Document?.FindNode(pair.Key);
                        if (n == null) continue;
                        n.X = pair.Value.X + gdx;
                        n.Y = pair.Value.Y + gdy;
                    }
                    InvalidateVisual();
                }
                e.Handled = true;
                break;
            case DragMode.Pan:
                _panX = _panOriginX + (pos.X - _panStartX);
                _panY = _panOriginY + (pos.Y - _panStartY);
                InvalidateVisual();
                e.Handled = true;
                break;
            case DragMode.Marquee:
                _marqueeEnd = pos;
                InvalidateVisual();
                e.Handled = true;
                break;
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        var pos = e.GetPosition(this);
        var mode = _dragMode;
        _dragMode = DragMode.None;
        e.Pointer.Capture(null);

        if (_rightDragging)
        {
            _rightDragging = false;
            if (!_rightMoved)
            {
                ContextMenuRequested?.Invoke(_rightNodeId, _rightGroupId);
                e.Handled = true;
                return;
            }
        }

        if (mode == DragMode.Node && _dragNode != null)
        {
            if (_dragMoved)
            {
                _dragMoved = false;
                EditCompleted?.Invoke("Move node");
            }
            _dragNode = null;
            _dragOrigins.Clear();
            e.Handled = true;
            return;
        }

        if (mode == DragMode.Group && _dragGroup != null)
        {
            if (_dragMoved)
            {
                _dragMoved = false;
                EditCompleted?.Invoke("Move group");
            }
            _dragGroup = null;
            _dragOrigins.Clear();
            e.Handled = true;
            return;
        }

        if (mode == DragMode.Marquee)
        {
            ApplyMarquee();
            e.Handled = true;
            return;
        }

        if (mode == DragMode.Wire && _wireNode != null && _wirePort != null)
        {
            CompleteWire(pos);
            _wireNode = null;
            _wirePort = null;
            _pendingDisconnect = null;
            InvalidateVisual();
            e.Handled = true;
            return;
        }

        if (mode == DragMode.Pan)
            e.Handled = true;
    }

    private void ApplyMarquee()
    {
        var doc = Document;
        if (doc == null) return;
        double x1 = Math.Min(_marqueeStart.X, _marqueeEnd.X), x2 = Math.Max(_marqueeStart.X, _marqueeEnd.X);
        double y1 = Math.Min(_marqueeStart.Y, _marqueeEnd.Y), y2 = Math.Max(_marqueeStart.Y, _marqueeEnd.Y);
        bool isClick = (x2 - x1) < 3 && (y2 - y1) < 3;
        if (isClick)
            return;
        var a = ScreenToWorld(new Point(x1, y1));
        var b = ScreenToWorld(new Point(x2, y2));
        if (!_marqueeAdditive)
        {
            _selectedNodeIds.Clear();
            _primaryNodeId = null;
        }
        _selectedGroupId = null;
        foreach (var node in doc.Nodes)
        {
            var (_, w, h) = NodeMetrics(node);
            bool intersects = node.X <= b.X && node.X + w >= a.X && node.Y <= b.Y && node.Y + h >= a.Y;
            if (intersects)
            {
                _selectedNodeIds.Add(node.Id);
                _primaryNodeId = node.Id;
            }
        }
        NotifySelectionChanged();
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        var pos = e.GetPosition(this);
        var world = ScreenToWorld(pos);
        double factor = e.Delta.Y > 0 ? 1.12 : 1.0 / 1.12;
        double newZoom = Math.Clamp(_zoom * factor, 0.35, 2.2);
        if (Math.Abs(newZoom - _zoom) < 1e-6) return;
        _zoom = newZoom;
        _panX = pos.X - world.X * _zoom;
        _panY = pos.Y - world.Y * _zoom;
        InvalidateVisual();
        e.Handled = true;
    }

    private void CompleteWire(Point screen)
    {
        var doc = Document;
        if (doc == null || _wireNode == null || _wirePort == null) return;
        var target = HitPort(screen);

        bool valid = false;
        GraphNodeData? outNode = null, inNode = null;
        NodePort? outPort = null, inPort = null;
        if (target != null && target.Value.Output != _wireFromOutput)
        {
            var a = _wireFromOutput ? (_wireNode, _wirePort) : (target.Value.Node, target.Value.Port);
            var b = _wireFromOutput ? (target.Value.Node, target.Value.Port) : (_wireNode, _wirePort);
            if (!ReferenceEquals(a.Item1, b.Item1) && TypesCompatible(a.Item2.Type, b.Item2.Type) &&
                !WouldCreateCycle(a.Item1.Id, b.Item1.Id))
            {
                valid = true;
                outNode = a.Item1; outPort = a.Item2;
                inNode = b.Item1; inPort = b.Item2;
            }
        }

        if (valid && outNode != null && inNode != null && outPort != null && inPort != null)
        {
            EditStarting?.Invoke();
            if (_pendingDisconnect != null)
                doc.Connections.Remove(_pendingDisconnect);
            var existing = doc.Connections.FirstOrDefault(c => c.ToNode == inNode.Id && c.ToPort == inPort.Id);
            if (existing != null)
                doc.Connections.Remove(existing);
            doc.Connections.Add(new GraphConnectionData
            {
                FromNode = outNode.Id, FromPort = outPort.Id, ToNode = inNode.Id, ToPort = inPort.Id
            });
            EditCompleted?.Invoke("Connect nodes");
            return;
        }

        if (_pendingDisconnect != null)
        {
            EditStarting?.Invoke();
            doc.Connections.Remove(_pendingDisconnect);
            EditCompleted?.Invoke("Disconnect nodes");
        }
    }

    // ---------- rendering ----------

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        double w = Bounds.Width, h = Bounds.Height;
        if (w <= 4 || h <= 4) return;

        var typeface = new Typeface("Inter, Segoe UI");
        var titleTypeface = new Typeface("Inter, Segoe UI", FontStyle.Normal, FontWeight.SemiBold);
        var textBrush = Resource("TextPrimaryBrush", Brushes.White);
        var secondary = Resource("TextSecondaryBrush", Brushes.LightGray);
        var gridBrush = Resource("DividerBrush", Brushes.DimGray);
        var cardBg = Resource("CardBgBrush", Brushes.Black);
        var borderBrush = Resource("BorderStrongBrush", Brushes.Gray);
        var accent = Resource("AccentBlueBrush", Brushes.DodgerBlue);

        // background grid
        using (context.PushOpacity(0.45))
        {
            double step = GridStep * _zoom;
            if (step >= 12)
            {
                double startX = ((_panX % step) + step) % step;
                double startY = ((_panY % step) + step) % step;
                for (double x = startX; x < w; x += step)
                    context.DrawLine(new Pen(gridBrush, 0.6), new Point(x, 0), new Point(x, h));
                for (double y = startY; y < h; y += step)
                    context.DrawLine(new Pen(gridBrush, 0.6), new Point(0, y), new Point(w, y));
            }
        }

        var doc = Document;
        if (doc == null) return;

        // group frames (behind wires and nodes)
        foreach (var group in doc.Groups)
        {
            var topLeft = WorldToScreen(group.X, group.Y);
            var rect = new Rect(topLeft.X, topLeft.Y, Math.Max(20, group.Width * _zoom), Math.Max(20, group.Height * _zoom));
            double radius = Math.Max(4, 10 * _zoom);
            var color = GroupColor(group.Id);
            bool selected = group.Id == _selectedGroupId;
            var fill = new SolidColorBrush(color, 0.07);
            context.DrawRectangle(fill, null, new RoundedRect(rect, radius));
            context.DrawRectangle(null, new Pen(new SolidColorBrush(color, selected ? 0.95 : 0.45), selected ? 2.2 : 1.2), new RoundedRect(rect, radius));
            double headerH = Math.Max(16, GroupHeaderHeight * _zoom);
            var headerFill = new SolidColorBrush(color, selected ? 0.30 : 0.20);
            context.DrawRectangle(headerFill, null, new RoundedRect(new Rect(rect.X, rect.Y, rect.Width, headerH), radius));
            var title = new FormattedText(group.Title ?? "", CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                titleTypeface, Math.Clamp(11 * _zoom, 8, 15), textBrush);
            context.DrawText(title, new Point(rect.X + 10 * _zoom, rect.Y + (headerH - title.Height) / 2));
        }

        // connections
        foreach (var connection in doc.Connections)
        {
            var from = doc.FindNode(connection.FromNode);
            var to = doc.FindNode(connection.ToNode);
            if (from == null || to == null) continue;
            var fromDef = NodeRegistry.Find(from.Type);
            var toDef = NodeRegistry.Find(to.Type);
            if (fromDef == null || toDef == null) continue;
            var fromPort = fromDef.FindOutput(connection.FromPort);
            var toPort = toDef.FindInput(connection.ToPort);
            if (fromPort == null || toPort == null) continue;
            var pa = PortWorld(from, fromDef, fromPort, true);
            var pb = PortWorld(to, toDef, toPort, false);
            DrawWire(context, WorldToScreen(pa.X, pa.Y), WorldToScreen(pb.X, pb.Y), PortBrush(fromPort.Type), 2.0, 1.0);
        }

        // temporary wire
        if (_dragMode == DragMode.Wire && _wireNode != null && _wirePort != null)
        {
            var def = NodeRegistry.Find(_wireNode.Type);
            if (def != null)
            {
                var pw = PortWorld(_wireNode, def, _wirePort, _wireFromOutput);
                var anchor = WorldToScreen(pw.X, pw.Y);
                if (_wireFromOutput)
                    DrawWire(context, anchor, _wirePointer, PortBrush(_wirePort.Type), 2.0, 0.8);
                else
                    DrawWire(context, _wirePointer, anchor, PortBrush(_wirePort.Type), 2.0, 0.8);
            }
        }

        // nodes
        foreach (var node in doc.Nodes)
        {
            var (def, nw, nh) = NodeMetrics(node);
            var topLeft = WorldToScreen(node.X, node.Y);
            var rect = new Rect(topLeft.X, topLeft.Y, nw * _zoom, nh * _zoom);
            double radius = Math.Max(3, 8 * _zoom);
            bool selected = _selectedNodeIds.Contains(node.Id);
            var accentColor = CategoryColor(def?.CategoryKey);

            context.DrawRectangle(cardBg, null, new RoundedRect(rect, radius));
            double headerH = HeaderHeight * _zoom;
            var headerRect = new Rect(rect.X, rect.Y, rect.Width, headerH);
            context.DrawRectangle(new SolidColorBrush(accentColor, 0.26), null, new RoundedRect(headerRect, radius));
            var strip = new Rect(rect.X, rect.Y + 4 * _zoom, Math.Max(2, 3 * _zoom), Math.Max(2, headerH - 8 * _zoom));
            context.DrawRectangle(new SolidColorBrush(accentColor), null, new RoundedRect(strip, 1.5));
            var outline = selected ? accent : borderBrush;
            context.DrawRectangle(null, new Pen(outline, selected ? 2 : 1), new RoundedRect(rect, radius));

            string title = def != null ? LocalizationService.Instance[def.TitleKey] : node.Type;
            double titleSize = Math.Clamp(11.5 * _zoom, 8, 16);
            var titleText = new FormattedText(title, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                titleTypeface, titleSize, textBrush);
            context.DrawText(titleText, new Point(rect.X + 10 * _zoom, rect.Y + (headerH - titleText.Height) / 2));

            if (def == null)
            {
                var err = new FormattedText(node.Type, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, 9.5 * _zoom, secondary);
                context.DrawText(err, new Point(rect.X + 10 * _zoom, rect.Y + headerH + 6 * _zoom));
                continue;
            }

            double portSize = Math.Clamp(9.5 * _zoom, 7, 12);
            for (int p = 0; p < def.Inputs.Length; p++)
            {
                var port = def.Inputs[p];
                var portWorld = InputPortWorld(node, p);
                var s = WorldToScreen(portWorld.X, portWorld.Y);
                DrawPort(context, s, port.Type, IsPortConnected(doc, node.Id, port.Id, output: false));
                var label = new FormattedText(LocalizationService.Instance[port.LabelKey], CultureInfo.InvariantCulture,
                    FlowDirection.LeftToRight, typeface, portSize, secondary);
                context.DrawText(label, new Point(s.X + 8 * _zoom, s.Y - label.Height / 2));
            }
            for (int p = 0; p < def.Outputs.Length; p++)
            {
                var port = def.Outputs[p];
                var portWorld = OutputPortWorld(node, p);
                var s = WorldToScreen(portWorld.X, portWorld.Y);
                DrawPort(context, s, port.Type, IsPortConnected(doc, node.Id, port.Id, output: true));
                var label = new FormattedText(LocalizationService.Instance[port.LabelKey], CultureInfo.InvariantCulture,
                    FlowDirection.LeftToRight, typeface, portSize, secondary);
                context.DrawText(label, new Point(s.X - 8 * _zoom - label.Width, s.Y - label.Height / 2));
            }
        }

        // marquee rectangle
        if (_dragMode == DragMode.Marquee)
        {
            double x1 = Math.Min(_marqueeStart.X, _marqueeEnd.X), x2 = Math.Max(_marqueeStart.X, _marqueeEnd.X);
            double y1 = Math.Min(_marqueeStart.Y, _marqueeEnd.Y), y2 = Math.Max(_marqueeStart.Y, _marqueeEnd.Y);
            if (x2 - x1 > 2 || y2 - y1 > 2)
            {
                var rect = new Rect(x1, y1, x2 - x1, y2 - y1);
                var accentColor = ResourceColor("AccentBlueBrush", Color.FromRgb(64, 156, 255));
                context.DrawRectangle(new SolidColorBrush(accentColor, 0.12), new Pen(accent, 1.2), rect);
            }
        }
    }

    private Color GroupColor(string id)
    {
        int hash = 17;
        foreach (char ch in id) hash = unchecked(hash * 31 + ch);
        return GroupColors[Math.Abs(hash) % GroupColors.Length];
    }

    private static bool IsPortConnected(GraphDocument doc, string nodeId, string portId, bool output)
        => output
            ? doc.Connections.Any(c => c.FromNode == nodeId && c.FromPort == portId)
            : doc.Connections.Any(c => c.ToNode == nodeId && c.ToPort == portId);

    private void DrawPort(DrawingContext context, Point center, NodePortType type, bool connected)
    {
        double r = Math.Clamp(4.6 * _zoom, 3, 7);
        var brush = PortBrush(type);
        var fill = connected ? brush : new SolidColorBrush(((ISolidColorBrush)brush).Color, 0.55);
        context.DrawEllipse(fill, new Pen(Resource("CardBgBrush", Brushes.Black), 1.5), center, r, r);
    }

    private void DrawWire(DrawingContext context, Point from, Point to, IBrush brush, double thickness, double opacity)
    {
        double dx = Math.Max(40, Math.Abs(to.X - from.X) * 0.5);
        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            g.BeginFigure(from, false);
            g.CubicBezierTo(new Point(from.X + dx, from.Y), new Point(to.X - dx, to.Y), to);
            g.EndFigure(false);
        }
        using (context.PushOpacity(opacity))
            context.DrawGeometry(null, new Pen(brush, thickness), geometry);
    }

    private IBrush PortBrush(NodePortType type) => type switch
    {
        NodePortType.Exec => Resource("TextPrimaryBrush", Brushes.White),
        NodePortType.Number => Resource("AccentBlueBrush", Brushes.DodgerBlue),
        NodePortType.Bool => Resource("AccentGreenBrush", Brushes.LimeGreen),
        NodePortType.Color => Resource("AccentOrangeBrush", Brushes.Orange),
        NodePortType.Vector3 => Resource("AccentPurpleBrush", Brushes.MediumPurple),
        NodePortType.Item => Resource("AccentCyanBrush", Brushes.Cyan),
        NodePortType.Items => Resource("AccentYellowBrush", Brushes.Gold),
        _ => Resource("TextSecondaryBrush", Brushes.Gray)
    };

    private static Color CategoryColor(string? categoryKey) => categoryKey switch
    {
        "NgCatGeometry" => ResourceColor("AccentBlueBrush", Color.FromRgb(64, 156, 255)),
        "NgCatTransform" => ResourceColor("AccentPurpleBrush", Color.FromRgb(210, 146, 255)),
        "NgCatAppearance" => ResourceColor("AccentOrangeBrush", Color.FromRgb(255, 159, 10)),
        "NgCatOutput" => ResourceColor("AccentGreenBrush", Color.FromRgb(48, 209, 88)),
        "NgCatEvents" => ResourceColor("AccentCyanBrush", Color.FromRgb(100, 210, 255)),
        "NgCatActions" => ResourceColor("AccentRedBrush", Color.FromRgb(255, 105, 97)),
        "NgCatFlow" => ResourceColor("AccentYellowBrush", Color.FromRgb(255, 214, 10)),
        _ => ResourceColor("TextSecondaryBrush", Color.FromRgb(152, 152, 158))
    };
}
