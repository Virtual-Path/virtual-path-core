using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Media;
using VirtualPathCore.Models;
using VirtualPathCore.Services;
using VirtualPathCore.Services.Graph;

namespace VirtualPathCore.Controls;

/// <summary>
/// Interactive node-graph canvas: pan / zoom, node dragging, port-to-port wire dragging,
/// selection and cycle-safe connection validation. Purely custom-drawn (like
/// <see cref="TimelineControl"/>) so it stays dependency-free and theme-aware.
/// </summary>
public sealed class NodeGraphControl : Control
{
    public const double NodeWidth = 190;
    public const double HeaderHeight = 26;
    public const double PortRowHeight = 20;
    private const double GridStep = 32;
    private const double SnapStep = 8;

    public static readonly StyledProperty<GraphDocument?> DocumentProperty =
        AvaloniaProperty.Register<NodeGraphControl, GraphDocument?>(nameof(Document));

    public static readonly StyledProperty<NodeGraphKind> KindProperty =
        AvaloniaProperty.Register<NodeGraphControl, NodeGraphKind>(nameof(Kind));

    public static readonly StyledProperty<string?> SelectedNodeIdProperty =
        AvaloniaProperty.Register<NodeGraphControl, string?>(nameof(SelectedNodeId), defaultBindingMode: BindingMode.TwoWay);

    static NodeGraphControl()
    {
        AffectsRender<NodeGraphControl>(DocumentProperty, KindProperty, SelectedNodeIdProperty);
    }

    public NodeGraphControl()
    {
        ClipToBounds = true;
        Focusable = true;
        Loaded += (_, _) => ThemeService.Instance.ThemeChanged += OnThemeChanged;
        Unloaded += (_, _) => ThemeService.Instance.ThemeChanged -= OnThemeChanged;
    }

    public GraphDocument? Document
    {
        get => GetValue(DocumentProperty);
        set => SetValue(DocumentProperty, value);
    }

    public NodeGraphKind Kind
    {
        get => GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }

    public string? SelectedNodeId
    {
        get => GetValue(SelectedNodeIdProperty);
        set => SetValue(SelectedNodeIdProperty, value);
    }

    /// <summary>Raised when the user selects a node (or clears the selection with null).</summary>
    public event Action<string?>? SelectionChanged;

    /// <summary>Raised right before the canvas mutates the document (drag start, connect, disconnect).</summary>
    public event Action? EditStarting;

    /// <summary>Raised after the canvas mutated the document; argument is a short description.</summary>
    public event Action<string>? EditCompleted;

    // view transform
    private double _zoom = 1.0;
    private double _panX = 40;
    private double _panY = 30;

    // interaction state
    private enum DragMode { None, Node, Pan, Wire }
    private DragMode _dragMode;
    private GraphNodeData? _dragNode;
    private double _dragStartX, _dragStartY;
    private Point _pressOffset;
    private bool _dragMoved;
    private double _panStartX, _panStartY;
    private double _panOriginX, _panOriginY;

    // wire drag state: either from an output port or from an input port
    private GraphNodeData? _wireNode;
    private NodePort? _wirePort;
    private bool _wireFromOutput;
    private Point _wirePointer;
    private GraphConnectionData? _pendingDisconnect;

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
        if (doc == null || doc.Nodes.Count == 0)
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

    private Point InputPortWorld(GraphNodeData node, NodeDefinition def, int index)
    {
        var (_, _, _) = NodeMetrics(node);
        return new Point(node.X, node.Y + HeaderHeight + 10 + index * PortRowHeight + PortRowHeight / 2);
    }

    private Point OutputPortWorld(GraphNodeData node, NodeDefinition def, int index)
    {
        var (_, w, _) = NodeMetrics(node);
        return new Point(node.X + w, node.Y + HeaderHeight + 10 + index * PortRowHeight + PortRowHeight / 2);
    }

    private Point PortWorld(GraphNodeData node, NodeDefinition def, NodePort port, bool output)
    {
        int index = output ? Array.FindIndex(def.Outputs, p => p.Id == port.Id) : Array.FindIndex(def.Inputs, p => p.Id == port.Id);
        if (index < 0) index = 0;
        return output ? OutputPortWorld(node, def, index) : InputPortWorld(node, def, index);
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
                var s = WorldToScreen(OutputPortWorld(node, def, p).X, OutputPortWorld(node, def, p).Y);
                if (Distance(s, screen) <= radius)
                    return (node, def.Outputs[p], true);
            }
            for (int p = 0; p < def.Inputs.Length; p++)
            {
                var s = WorldToScreen(InputPortWorld(node, def, p).X, InputPortWorld(node, def, p).Y);
                if (Distance(s, screen) <= radius)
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
        // Adding from → to creates a cycle when `from` is already reachable from `to`.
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

    private void SelectNode(string? id, bool notify = true)
    {
        if (SelectedNodeId == id) return;
        SetCurrentValue(SelectedNodeIdProperty, id);
        InvalidateVisual();
        if (notify)
            SelectionChanged?.Invoke(id);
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
                // Dragging from a connected input detaches the existing wire (or creates a new one on drop).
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
            SelectNode(node.Id);
            _dragMode = DragMode.Node;
            _dragNode = node;
            _dragStartX = node.X;
            _dragStartY = node.Y;
            _pressOffset = new Point((pos.X - _panX) / _zoom - node.X, (pos.Y - _panY) / _zoom - node.Y);
            _dragMoved = false;
            e.Pointer.Capture(this);
            e.Handled = true;
            return;
        }

        SelectNode(null);
        _dragMode = DragMode.Pan;
        _panStartX = pos.X;
        _panStartY = pos.Y;
        _panOriginX = _panX;
        _panOriginY = _panY;
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var pos = e.GetPosition(this);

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
                if (!_dragMoved && (Math.Abs(worldX - _dragStartX) > 0.01 || Math.Abs(worldY - _dragStartY) > 0.01))
                {
                    _dragMoved = true;
                    EditStarting?.Invoke();
                }
                if (_dragMoved)
                {
                    _dragNode.X = worldX;
                    _dragNode.Y = worldY;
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
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        var pos = e.GetPosition(this);
        var mode = _dragMode;
        _dragMode = DragMode.None;
        e.Pointer.Capture(null);

        if (mode == DragMode.Node && _dragNode != null)
        {
            if (_dragMoved)
            {
                _dragMoved = false;
                EditCompleted?.Invoke("Move node");
            }
            _dragNode = null;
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

        // A valid drop must connect an output port to an input port of a different node.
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
        var surface = Resource("CardBgBrush", Brushes.Black);
        var borderBrush = Resource("BorderStrongBrush", Brushes.Gray);
        var accent = Resource("AccentBlueBrush", Brushes.DodgerBlue);
        var cardBg = surface;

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
            var a = WorldToScreen(PortWorld(from, fromDef, fromPort, true).X, PortWorld(from, fromDef, fromPort, true).Y);
            var b = WorldToScreen(PortWorld(to, toDef, toPort, false).X, PortWorld(to, toDef, toPort, false).Y);
            DrawWire(context, a, b, PortBrush(fromPort.Type), 2.0, 1.0);
        }

        // temporary wire
        if (_dragMode == DragMode.Wire && _wireNode != null && _wirePort != null)
        {
            var def = NodeRegistry.Find(_wireNode.Type);
            if (def != null)
            {
                var anchor = WorldToScreen(PortWorld(_wireNode, def, _wirePort, _wireFromOutput).X, PortWorld(_wireNode, def, _wirePort, _wireFromOutput).Y);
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
            bool selected = node.Id == SelectedNodeId;
            var accentColor = CategoryColor(def?.CategoryKey);

            // card body
            context.DrawRectangle(cardBg, null, new RoundedRect(rect, radius));
            // header band tinted with category colour
            double headerH = HeaderHeight * _zoom;
            var headerRect = new Rect(rect.X, rect.Y, rect.Width, headerH);
            var headerBrush = new SolidColorBrush(accentColor, 0.26);
            context.DrawRectangle(headerBrush, null, new RoundedRect(headerRect, radius));
            // accent strip on the left of the header
            var strip = new Rect(rect.X, rect.Y + 4 * _zoom, Math.Max(2, 3 * _zoom), Math.Max(2, headerH - 8 * _zoom));
            context.DrawRectangle(new SolidColorBrush(accentColor), null, new RoundedRect(strip, 1.5));
            // outline
            var outline = selected ? accent : borderBrush;
            context.DrawRectangle(null, new Pen(outline, selected ? 2 : 1), new RoundedRect(rect, radius));

            // title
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
            // inputs
            for (int p = 0; p < def.Inputs.Length; p++)
            {
                var port = def.Inputs[p];
                var world = InputPortWorld(node, def, p);
                var s = WorldToScreen(world.X, world.Y);
                DrawPort(context, s, port.Type, IsPortConnected(doc, node.Id, port.Id, output: false));
                var label = new FormattedText(LocalizationService.Instance[port.LabelKey], CultureInfo.InvariantCulture,
                    FlowDirection.LeftToRight, typeface, portSize, secondary);
                context.DrawText(label, new Point(s.X + 8 * _zoom, s.Y - label.Height / 2));
            }
            // outputs
            for (int p = 0; p < def.Outputs.Length; p++)
            {
                var port = def.Outputs[p];
                var world = OutputPortWorld(node, def, p);
                var s = WorldToScreen(world.X, world.Y);
                DrawPort(context, s, port.Type, IsPortConnected(doc, node.Id, port.Id, output: true));
                var label = new FormattedText(LocalizationService.Instance[port.LabelKey], CultureInfo.InvariantCulture,
                    FlowDirection.LeftToRight, typeface, portSize, secondary);
                context.DrawText(label, new Point(s.X - 8 * _zoom - label.Width, s.Y - label.Height / 2));
            }
        }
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
