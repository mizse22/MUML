using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using ModelioClone.Core.Commands;
using ModelioClone.Core.Diagrams;
using ModelioClone.Core.Model;
using ModelioClone.Core.Modules;
using ModelioClone.Core.Project;

namespace ModelioClone.Desktop.Controls;

public sealed class DiagramCanvas : Control
{
    public static readonly string[] ValidFragmentOperators =
    [
        "alt", "opt", "loop", "par", "break", "strict",
        "seq", "neg", "critical", "ignore", "consider", "assert"
    ];

    public static string NormalizeFragmentOperator(string? rawName)
    {
        var candidate = (rawName ?? string.Empty).Trim().ToLowerInvariant();
        var match = ValidFragmentOperators.FirstOrDefault(op => op == candidate);
        return match ?? "alt";
    }

    private enum ResizeHandle
    {
        None,
        TopLeft,
        Top,
        TopRight,
        Left,
        Right,
        BottomLeft,
        Bottom,
        BottomRight
    }

    private enum EdgeEndpointKind
    {
        None,
        Source,
        Target
    }

    private readonly record struct GuideLine(bool IsVertical, double Position, double From, double To);

    private static readonly Cursor DefaultCursor = new(StandardCursorType.Arrow);
    private static readonly Cursor PanCursor = new(StandardCursorType.SizeAll);
    private static readonly Cursor ResizeNsCursor = new(StandardCursorType.SizeNorthSouth);
    private static readonly Cursor ResizeWeCursor = new(StandardCursorType.SizeWestEast);
    private static readonly Cursor ResizeNwseCursor = new(StandardCursorType.TopLeftCorner);
    private static readonly Cursor ResizeNeswCursor = new(StandardCursorType.TopRightCorner);
    private static readonly Cursor ReconnectCursor = new(StandardCursorType.Hand);

    private readonly HashSet<DiagramNode> _selectedNodes = [];
    private readonly Dictionary<DiagramNode, Point> _dragOrigPositions = [];
    private readonly Dictionary<DiagramPoint, Point> _dragOrigWaypoints = [];
    private readonly Dictionary<Guid, (double SrcRatio, double DstRatio)> _edgeAnchorRatios = [];
    private readonly List<GuideLine> _activeGuides = [];
    private PaletteItem? _activeTool;
    private bool _isDraggingSelection;
    private DiagramNode? _resizingNode;
    private ResizeHandle _activeResizeHandle = ResizeHandle.None;
    private Rect _origNodeRect;
    private DiagramNode? _linkSourceNode;
    private DiagramEdge? _draggingBendpointEdge;
    private int _draggingBendpointIndex = -1;
    private List<DiagramPoint>? _origWaypoints;
    private DiagramEdge? _reconnectingEdge;
    private EdgeEndpointKind _reconnectingEndpoint = EdgeEndpointKind.None;
    private DiagramNode? _reconnectHoverNode;
    private double _origAnchorRatio;
    private Point _dragStartWorld;
    private Point _lastPanScreen;
    private bool _isPanning;
    private bool _isMarqueeSelecting;
    private Point _marqueeStartWorld;
    private Point _hoverWorld;

    public ProjectModel? Project { get; set; }
    public Diagram? Diagram { get; set; }
    public CommandManager? CommandManager { get; set; }
    public ModuleRegistry? Registry { get; set; }
    public bool ShowGrid { get; set; } = true;
    public bool SnapToGrid { get; set; } = true;
    public double GridSize { get; set; } = 10;

    public PaletteItem? ActiveTool
    {
        get => _activeTool;
        set
        {
            if (_activeTool == value) return;
            _activeTool = value;
            _linkSourceNode = null;
            ActiveToolChanged?.Invoke(_activeTool);
            InvalidateVisual();
        }
    }

    public DiagramNode? SelectedNode { get; private set; }
    public DiagramEdge? SelectedEdge { get; private set; }
    public IReadOnlyCollection<DiagramNode> SelectedNodes => _selectedNodes;

    public event Action<DiagramNode?, IReadOnlyCollection<DiagramNode>>? SelectionChanged;
    public event Action<DiagramEdge?>? EdgeSelectionChanged;
    public event Action<DiagramNode, ModelElement?, Rect?>? NodeRenameRequested;
    public event Action<DiagramEdge>? EdgeEditRequested;
    public event Action<string>? InvalidRelationAttempted;
    public event Action<PaletteItem?>? ActiveToolChanged;
    public event Action? ModelMutated;
    public event Action? ViewportChanged;
    public event Action<string>? StatusChanged;

    public DiagramCanvas()
    {
        ClipToBounds = true;
        Focusable = true;
    }

    public bool RotateSelectedForkJoin()
    {
        if (Project is null || Diagram is null || CommandManager is null || SelectedNode is null)
            return false;

        var elem = Project.FindElement(SelectedNode.ElementId);
        if (elem?.ElementType != "uml:ForkJoin")
            return false;

        var node = SelectedNode;
        var oldW = node.Width;
        var oldH = node.Height;
        var oldX = node.X;
        var oldY = node.Y;
        var cx = oldX + oldW / 2.0;
        var cy = oldY + oldH / 2.0;

        var newW = Math.Max(12.0, Snap(oldH));
        var newH = Math.Max(12.0, Snap(oldW));
        var newX = Snap(cx - newW / 2.0);
        var newY = Snap(cy - newH / 2.0);

        CommandManager.Execute(new RelayCommand("Rotate Fork/Join",
            () =>
            {
                node.X = newX;
                node.Y = newY;
                node.Width = newW;
                node.Height = newH;
            },
            () =>
            {
                node.X = oldX;
                node.Y = oldY;
                node.Width = oldW;
                node.Height = oldH;
            }));

        ModelMutated?.Invoke();
        StatusChanged?.Invoke("Rotated Fork/Join");
        InvalidateVisual();
        return true;
    }

    public void ClearSelection(bool raiseEvent = true)
    {
        _selectedNodes.Clear();
        SelectedNode = null;
        SelectedEdge = null;
        if (raiseEvent)
        {
            SelectionChanged?.Invoke(null, _selectedNodes);
            EdgeSelectionChanged?.Invoke(null);
        }
        InvalidateVisual();
    }

    public void SetSelection(IEnumerable<DiagramNode> nodes, bool raiseEvent = true)
    {
        _selectedNodes.Clear();
        SelectedEdge = null;
        foreach (var n in nodes)
            _selectedNodes.Add(n);
        SelectedNode = _selectedNodes.LastOrDefault();
        if (raiseEvent)
        {
            EdgeSelectionChanged?.Invoke(null);
            SelectionChanged?.Invoke(SelectedNode, _selectedNodes);
        }
        InvalidateVisual();
    }

    public void SelectEdge(DiagramEdge? edge, bool raiseEvent = true)
    {
        _selectedNodes.Clear();
        SelectedNode = null;
        SelectedEdge = edge;
        if (raiseEvent)
            EdgeSelectionChanged?.Invoke(SelectedEdge);
        InvalidateVisual();
    }

    public void SelectByElementId(Guid elementId, bool raiseEvent = false)
    {
        var hit = Diagram?.Nodes.FirstOrDefault(n => n.ElementId == elementId);
        _selectedNodes.Clear();
        SelectedEdge = null;
        if (hit is not null)
            _selectedNodes.Add(hit);
        SelectedNode = hit;
        if (raiseEvent)
            SelectionChanged?.Invoke(SelectedNode, _selectedNodes);
        InvalidateVisual();
    }

    public void CenterOnElement(Guid elementId)
    {
        if (Diagram is null || Bounds.Width < 20 || Bounds.Height < 20)
            return;

        var hit = Diagram.Nodes.FirstOrDefault(n => n.ElementId == elementId);
        if (hit is null) return;

        var center = GetCenter(hit);
        Diagram.PanX = Bounds.Width / 2 - center.X * Diagram.Zoom;
        Diagram.PanY = Bounds.Height / 2 - center.Y * Diagram.Zoom;
        InvalidateVisual();
        ViewportChanged?.Invoke();
    }

    public Rect GetNodeScreenBounds(DiagramNode node)
    {
        if (Diagram is null) return default;
        return new Rect(
            node.X * Diagram.Zoom + Diagram.PanX,
            node.Y * Diagram.Zoom + Diagram.PanY,
            node.Width * Diagram.Zoom,
            node.Height * Diagram.Zoom);
    }

    public void ZoomBy(double factor)
    {
        if (Diagram is null) return;
        var nextZoom = Math.Clamp(Diagram.Zoom * factor, 0.25, 3.0);
        var center = new Point(Bounds.Width / 2, Bounds.Height / 2);
        var before = ScreenToWorld(center);
        Diagram.Zoom = nextZoom;
        Diagram.PanX = center.X - before.X * Diagram.Zoom;
        Diagram.PanY = center.Y - before.Y * Diagram.Zoom;
        StatusChanged?.Invoke($"Zoom: {Diagram.Zoom * 100:0}%");
        InvalidateVisual();
        ViewportChanged?.Invoke();
    }

    public void FitToWindow(double padding = 40)
    {
        if (Diagram is null || Diagram.Nodes.Count == 0 || Bounds.Width < 20 || Bounds.Height < 20)
            return;

        var minX = Diagram.Nodes.Min(n => n.X);
        var minY = Diagram.Nodes.Min(n => n.Y);
        var maxX = Diagram.Nodes.Max(n => n.X + n.Width);
        var maxY = Diagram.Nodes.Max(n => n.Y + n.Height);

        var contentW = Math.Max(1, maxX - minX);
        var contentH = Math.Max(1, maxY - minY);
        var availW = Math.Max(1, Bounds.Width - padding * 2);
        var availH = Math.Max(1, Bounds.Height - padding * 2);

        Diagram.Zoom = Math.Clamp(Math.Min(availW / contentW, availH / contentH), 0.25, 2.0);
        Diagram.PanX = (Bounds.Width - contentW * Diagram.Zoom) / 2 - minX * Diagram.Zoom;
        Diagram.PanY = (Bounds.Height - contentH * Diagram.Zoom) / 2 - minY * Diagram.Zoom;
        StatusChanged?.Invoke($"Fit to window ({Diagram.Zoom * 100:0}%)");
        InvalidateVisual();
        ViewportChanged?.Invoke();
    }

    public static double ComputePreferredClassifierHeight(ModelElement elem, SymbolStyle style)
    {
        double h = 14 + style.FontSize + 10;
        if (!string.IsNullOrWhiteSpace(elem.Stereotype) || elem.ElementType is "uml:Interface" or "uml:Enum" or "uml:DataType")
            h += 14;
        if (style.ShowAttributes && elem.Attributes.Count > 0)
            h += 10 + elem.Attributes.Count * 15;
        if (style.ShowOperations && elem.Operations.Count > 0)
            h += 10 + elem.Operations.Count * 15;
        return Math.Max(54, Math.Ceiling(h / 10.0) * 10.0);
    }

    public void ExportToPng(string filePath, double scale = 2.0)
    {
        const double pad = 35;
        Rect contentBounds;
        if (Diagram is null || Diagram.Nodes.Count == 0)
        {
            contentBounds = new Rect(0, 0, 800, 500);
        }
        else
        {
            var minX = Diagram.Nodes.Min(n => n.X) - pad;
            var minY = Diagram.Nodes.Min(n => n.Y) - pad;
            var maxX = Diagram.Nodes.Max(n => n.X + n.Width) + pad;
            var maxY = Diagram.Nodes.Max(n => n.Y + n.Height) + pad;
            contentBounds = new Rect(minX, minY, Math.Max(300, maxX - minX), Math.Max(200, maxY - minY));
        }

        var pxW = Math.Clamp((int)Math.Ceiling(contentBounds.Width * scale), 1, 8192);
        var pxH = Math.Clamp((int)Math.Ceiling(contentBounds.Height * scale), 1, 8192);
        using var rtb = new RenderTargetBitmap(new PixelSize(pxW, pxH), new Vector(96 * scale, 96 * scale));

        using (var ctx = rtb.CreateDrawingContext())
        {
            ctx.FillRectangle(Brushes.White, new Rect(0, 0, contentBounds.Width, contentBounds.Height));
            if (Project is not null && Diagram is not null)
            {
                using (ctx.PushTransform(Matrix.CreateTranslation(-contentBounds.X, -contentBounds.Y)))
                {
                    foreach (var node in Diagram.Nodes.OrderBy(n => n.ZIndex))
                        DrawNode(ctx, node, isExport: true);
                    foreach (var edge in Diagram.Edges)
                        DrawEdge(ctx, edge, isExport: true);
                }
            }
        }

        rtb.Save(filePath);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        context.FillRectangle(Brushes.White, new Rect(Bounds.Size));

        if (Project is null || Diagram is null)
            return;

        if (ShowGrid)
            DrawGrid(context);

        using (context.PushTransform(Matrix.CreateTranslation(Diagram.PanX, Diagram.PanY)))
        using (context.PushTransform(Matrix.CreateScale(Diagram.Zoom, Diagram.Zoom)))
        {
            foreach (var node in Diagram.Nodes.OrderBy(n => n.ZIndex))
                DrawNode(context, node, isExport: false);

            foreach (var edge in Diagram.Edges)
                DrawEdge(context, edge, isExport: false);

            if (_reconnectingEdge is not null && _reconnectingEndpoint != EdgeEndpointKind.None)
            {
                var fixedEnd = GetFixedEndpointWorld(_reconnectingEdge, _reconnectingEndpoint);
                var dragTarget = _reconnectHoverNode is not null
                    ? GetNodeAnchorPoint(_reconnectHoverNode, fixedEnd, 0.5)
                    : _hoverWorld;
                var validTarget = _reconnectHoverNode is not null &&
                    IsReconnectTargetValid(_reconnectingEdge, _reconnectingEndpoint, _reconnectHoverNode);
                var previewPen = new Pen(validTarget ? Brushes.DodgerBlue : Brushes.Crimson, 1.8 / Diagram.Zoom, DashStyle.Dash);
                context.DrawLine(previewPen, fixedEnd, dragTarget);

                if (_reconnectHoverNode is not null)
                {
                    var hlRect = new Rect(_reconnectHoverNode.X, _reconnectHoverNode.Y, _reconnectHoverNode.Width, _reconnectHoverNode.Height)
                        .Inflate(3 / Diagram.Zoom);
                    context.DrawRectangle(null, previewPen, hlRect);
                }
            }

            if (_activeGuides.Count > 0)
            {
                var guidePen = new Pen(Brushes.DodgerBlue, 1.0 / Diagram.Zoom, DashStyle.Dash);
                foreach (var g in _activeGuides)
                {
                    if (g.IsVertical)
                        context.DrawLine(guidePen, new Point(g.Position, g.From), new Point(g.Position, g.To));
                    else
                        context.DrawLine(guidePen, new Point(g.From, g.Position), new Point(g.To, g.Position));
                }
            }

            if (_linkSourceNode is not null)
            {
                var srcCenter = GetCenter(_linkSourceNode);
                context.DrawLine(new Pen(Brushes.DodgerBlue, 1.5, DashStyle.Dash), srcCenter, _hoverWorld);
            }

            if (_isMarqueeSelecting)
            {
                var marquee = NormalizeRect(_marqueeStartWorld, _hoverWorld);
                context.DrawRectangle(
                    new SolidColorBrush(Color.Parse("#221E90FF")),
                    new Pen(Brushes.DodgerBlue, 1 / Diagram.Zoom, DashStyle.Dash),
                    marquee);
            }
        }
    }

    private (double SrcRatio, double DstRatio) GetEdgeAnchorRatios(Guid edgeId) =>
        _edgeAnchorRatios.TryGetValue(edgeId, out var r) ? r : (0.5, 0.5);

    private void SetEdgeAnchorRatio(Guid edgeId, EdgeEndpointKind endpoint, double ratio)
    {
        var clamped = Math.Clamp(ratio, 0.08, 0.92);
        var cur = GetEdgeAnchorRatios(edgeId);
        _edgeAnchorRatios[edgeId] = endpoint == EdgeEndpointKind.Source
            ? (clamped, cur.DstRatio)
            : (cur.SrcRatio, clamped);
    }

    private Point GetNodeAnchorPoint(DiagramNode node, Point toward, double ratio)
    {
        var r = Math.Clamp(ratio, 0.08, 0.92);
        if (Math.Abs(r - 0.5) < 0.001)
            return IntersectNode(node, toward);

        var c = GetCenter(node);
        var dx = toward.X - c.X;
        var dy = toward.Y - c.Y;
        if (Math.Abs(dx) < 0.01 && Math.Abs(dy) < 0.01) return c;

        var offsetFactor = (r - 0.5) * 2.0;
        var elemType = Project?.FindElement(node.ElementId)?.ElementType;

        if (elemType == "uml:UseCase")
        {
            var rx = Math.Max(1, node.Width / 2);
            var ry = Math.Max(1, node.Height / 2);
            var angle = Math.Atan2(dy, dx) + offsetFactor * 0.55;
            return new Point(c.X + rx * Math.Cos(angle), c.Y + ry * Math.Sin(angle));
        }

        if (Math.Abs(dx) >= Math.Abs(dy))
        {
            var xEdge = dx >= 0 ? node.X + node.Width : node.X;
            return new Point(xEdge, node.Y + node.Height * r);
        }
        else
        {
            var yEdge = dy >= 0 ? node.Y + node.Height : node.Y;
            return new Point(node.X + node.Width * r, yEdge);
        }
    }

    private double ComputeRatioForPointOnNode(DiagramNode node, Point worldPos)
    {
        var c = GetCenter(node);
        var dx = worldPos.X - c.X;
        var dy = worldPos.Y - c.Y;
        var w = Math.Max(1, node.Width);
        var h = Math.Max(1, node.Height);

        if (Math.Abs(dx) / w >= Math.Abs(dy) / h)
            return Math.Clamp((worldPos.Y - node.Y) / h, 0.08, 0.92);

        return Math.Clamp((worldPos.X - node.X) / w, 0.08, 0.92);
    }

    private bool IsSingleHandleMessageEdge(DiagramEdge edge)
    {
        var rel = Project?.FindRelation(edge.RelationId);
        return rel is not null && IsSequenceMessage(rel.RelationType) && edge.SourceNodeId != edge.TargetNodeId;
    }

    private List<Point> GetShapeHandlePoints(DiagramEdge edge)
    {
        if (IsSingleHandleMessageEdge(edge))
        {
            var ptsMsg = GetEdgePoints(edge);
            if (ptsMsg.Count < 2) return [];
            return [new Point((ptsMsg[0].X + ptsMsg[^1].X) / 2.0, (ptsMsg[0].Y + ptsMsg[^1].Y) / 2.0)];
        }

        if (edge.Waypoints.Count >= 2)
        {
            return
            [
                new Point(edge.Waypoints[0].X, edge.Waypoints[0].Y),
                new Point(edge.Waypoints[^1].X, edge.Waypoints[^1].Y)
            ];
        }

        var pts = GetEdgePoints(edge);
        if (pts.Count < 2) return [];

        if (edge.Waypoints.Count == 1)
        {
            var wp = new Point(edge.Waypoints[0].X, edge.Waypoints[0].Y);
            return
            [
                new Point((pts[0].X + wp.X) / 2.0, (pts[0].Y + wp.Y) / 2.0),
                wp
            ];
        }

        var totalLen = ComputeTotalLength(pts);
        if (totalLen < 1)
            return [pts[0], pts[^1]];

        return [PointAtLength(pts, totalLen * 0.25), PointAtLength(pts, totalLen * 0.75)];
    }

    private static Point PointAtLength(List<Point> pts, double targetDist)
    {
        double acc = 0;
        for (int i = 0; i < pts.Count - 1; i++)
        {
            var dx = pts[i + 1].X - pts[i].X;
            var dy = pts[i + 1].Y - pts[i].Y;
            var segLen = Math.Sqrt(dx * dx + dy * dy);
            if (segLen > 0.001 && acc + segLen >= targetDist)
            {
                var t = (targetDist - acc) / segLen;
                return new Point(pts[i].X + dx * t, pts[i].Y + dy * t);
            }
            acc += segLen;
        }
        return pts[^1];
    }

    private static double ComputeTotalLength(List<Point> pts)
    {
        double len = 0;
        for (int i = 0; i < pts.Count - 1; i++)
            len += Math.Sqrt(Math.Pow(pts[i + 1].X - pts[i].X, 2) + Math.Pow(pts[i + 1].Y - pts[i].Y, 2));
        return len;
    }

    private int HitTestShapeHandle(DiagramEdge edge, Point world)
    {
        var handles = GetShapeHandlePoints(edge);
        var tol = 8.0 / Diagram!.Zoom;

        for (int i = 0; i < handles.Count; i++)
        {
            var dx = world.X - handles[i].X;
            var dy = world.Y - handles[i].Y;
            if (Math.Sqrt(dx * dx + dy * dy) <= tol)
                return i;
        }
        return -1;
    }

    private void BeginDraggingShapeHandle(DiagramEdge edge, int handleSlot, Point worldPos)
    {
        var pts = GetEdgePoints(edge);
        if (pts.Count < 2) return;

        _origWaypoints = edge.Waypoints.Select(p => p.Clone()).ToList();

        if (IsSingleHandleMessageEdge(edge))
        {
            var midX = (pts[0].X + pts[^1].X) / 2.0;
            edge.Waypoints = [new DiagramPoint(Snap(midX), Snap(worldPos.Y))];
            _draggingBendpointEdge = edge;
            _draggingBendpointIndex = 0;
            return;
        }

        if (edge.Waypoints.Count >= 2)
        {
            var list = edge.Waypoints.Select(p => p.Clone()).ToList();
            _draggingBendpointIndex = handleSlot == 0 ? 0 : list.Count - 1;
            list[_draggingBendpointIndex] = new DiagramPoint(Snap(worldPos.X), Snap(worldPos.Y));
            edge.Waypoints = list;
            _draggingBendpointEdge = edge;
            return;
        }

        var totalLen = ComputeTotalLength(pts);
        var pQuarter1 = totalLen >= 1
            ? PointAtLength(pts, totalLen * 0.25)
            : new Point(pts[0].X + (pts[^1].X - pts[0].X) * 0.25, pts[0].Y + (pts[^1].Y - pts[0].Y) * 0.25);
        var pQuarter3 = totalLen >= 1
            ? PointAtLength(pts, totalLen * 0.75)
            : new Point(pts[0].X + (pts[^1].X - pts[0].X) * 0.75, pts[0].Y + (pts[^1].Y - pts[0].Y) * 0.75);

        var wp1 = new DiagramPoint(Snap(pQuarter1.X), Snap(pQuarter1.Y));
        var wp3 = new DiagramPoint(Snap(pQuarter3.X), Snap(pQuarter3.Y));

        if (handleSlot == 0)
            wp1 = new DiagramPoint(Snap(worldPos.X), Snap(worldPos.Y));
        else
            wp3 = new DiagramPoint(Snap(worldPos.X), Snap(worldPos.Y));

        edge.Waypoints = [wp1, wp3];
        _draggingBendpointEdge = edge;
        _draggingBendpointIndex = handleSlot == 0 ? 0 : 1;
    }

    private void ReportInvalidRelation(string reason)
    {
        StatusChanged?.Invoke(reason);
        InvalidRelationAttempted?.Invoke(reason);
    }

    private string NormalizeRelationType(string rawType) =>
        rawType == "uml:DirectedAssociation" ? "uml:Association" : rawType;

    private bool ValidateRelationEndpoints(string rawRelType, ModelElement? srcElem, ModelElement? dstElem, out string reason)
    {
        reason = string.Empty;
        if (srcElem is null || dstElem is null)
        {
            reason = "Invalid source or target element.";
            return false;
        }

        var relType = NormalizeRelationType(rawRelType);
        var srcType = srcElem.ElementType;
        var dstType = dstElem.ElementType;
        var sameElement = srcElem.Id == dstElem.Id;

        if (srcType is "uml:Note" or "uml:Constraint" || dstType is "uml:Note" or "uml:Constraint")
        {
            reason = "Notes and constraints cannot be connected with UML relations.";
            return false;
        }

        if (relType == "uml:SelfMessage")
        {
            if (Diagram?.DiagramType != "uml:SequenceDiagram"
                || srcType is not ("uml:Lifeline" or "uml:Actor" or "uml:ExecutionSpec")
                || !sameElement)
            {
                reason = "Self Message must connect a Lifeline, Execution Specification, or Actor to itself in a Sequence diagram.";
                return false;
            }
            return true;
        }

        if (IsSequenceMessage(relType))
        {
            if (Diagram?.DiagramType != "uml:SequenceDiagram")
            {
                reason = "Messages can only be used in a Sequence diagram.";
                return false;
            }
            if (srcType is not ("uml:Lifeline" or "uml:Actor" or "uml:ExecutionSpec")
                || dstType is not ("uml:Lifeline" or "uml:Actor" or "uml:ExecutionSpec"))
            {
                reason = "Messages can only connect Lifelines, Execution Specifications, and Actors.";
                return false;
            }
            if (sameElement)
            {
                reason = "Use Self Message for connecting a Lifeline to itself.";
                return false;
            }
            return true;
        }

        if (relType is "uml:ControlFlow" or "uml:ObjectFlow")
        {
            bool isActivityNode(string t) => t is "uml:Action" or "uml:Decision" or "uml:ForkJoin"
                or "uml:SendSignal" or "uml:AcceptEvent" or "uml:TimeEvent"
                or "uml:ObjectNode" or "uml:DataStore" or "uml:ActivityInitial"
                or "uml:ActivityFinal" or "uml:FlowFinal";

            if (!isActivityNode(srcType) || !isActivityNode(dstType))
            {
                reason = "Flows can only connect Activity nodes.";
                return false;
            }
            if (sameElement)
            {
                reason = "Flows cannot connect a node to itself.";
                return false;
            }
            if (srcType is "uml:ActivityFinal" or "uml:FlowFinal")
            {
                reason = "Final nodes cannot be flow sources.";
                return false;
            }
            if (dstType == "uml:ActivityInitial")
            {
                reason = "Initial node cannot be a flow target.";
                return false;
            }
            return true;
        }

        if (relType == "uml:Transition")
        {
            bool isStateNode(string t) => t is "uml:State" or "uml:CompositeState"
                or "uml:InitialState" or "uml:FinalState" or "uml:Terminate"
                or "uml:ShallowHistory" or "uml:DeepHistory" or "uml:EntryPoint" or "uml:ExitPoint"
                or "uml:Decision" or "uml:ForkJoin";

            if (!isStateNode(srcType) || !isStateNode(dstType))
            {
                reason = "Transitions can only connect State Machine nodes.";
                return false;
            }
            if (srcType is "uml:FinalState" or "uml:Terminate")
            {
                reason = "Final or Terminate states cannot be transition sources.";
                return false;
            }
            if (dstType is "uml:InitialState" or "uml:EntryPoint")
            {
                reason = "Initial or Entry points cannot be transition targets.";
                return false;
            }
            return true;
        }

        if (sameElement)
        {
            reason = "Cannot connect an element to itself with this relation type.";
            return false;
        }

        if (relType is "uml:Include" or "uml:Extend")
        {
            if (srcType != "uml:UseCase" || dstType != "uml:UseCase")
            {
                reason = "Include and Extend can only connect Use Cases.";
                return false;
            }
            return true;
        }

        if (relType == "uml:Generalization")
        {
            if (srcType == "uml:Class" && dstType == "uml:Class") return true;
            if (srcType == "uml:Interface" && dstType == "uml:Interface") return true;
            if (srcType == "uml:Actor" && dstType == "uml:Actor") return true;
            if (srcType == "uml:UseCase" && dstType == "uml:UseCase") return true;
            if (srcType == "uml:Package" && dstType == "uml:Package") return true;
            if (srcType == "uml:DataType" && dstType == "uml:DataType") return true;

            reason = srcType == "uml:Class" && dstType == "uml:Interface"
                ? "Class cannot inherit from Interface with Generalization (use Realization)."
                : $"Generalization is not allowed from {srcType.Replace("uml:", string.Empty)} to {dstType.Replace("uml:", string.Empty)}.";
            return false;
        }

        if (relType == "uml:Realization")
        {
            if (srcType == "uml:Class" && dstType == "uml:Interface") return true;
            if (srcType == "uml:Interface" && dstType == "uml:Interface") return true;
            reason = "Realization requires a Class or Interface source and an Interface target.";
            return false;
        }

        if (relType is "uml:Association" or "uml:Aggregation" or "uml:Composition" or "uml:Dependency")
        {
            bool isStructuralNode(string t) => t is "uml:Class" or "uml:Interface" or "uml:Enum"
                or "uml:DataType" or "uml:Package" or "uml:Actor" or "uml:UseCase"
                or "uml:ObjectNode" or "uml:DataStore" or "uml:Lifeline";

            if (!isStructuralNode(srcType) || !isStructuralNode(dstType))
            {
                reason = $"Relation is not valid between {srcType.Replace("uml:", string.Empty)} and {dstType.Replace("uml:", string.Empty)}.";
                return false;
            }

            if (Diagram?.DiagramType == "uml:UseCaseDiagram" && relType is "uml:Aggregation" or "uml:Composition")
            {
                reason = "Aggregation and Composition are not used in Use Case diagrams.";
                return false;
            }

            if (relType is "uml:Aggregation" or "uml:Composition")
            {
                bool isContainerClassifier(string t) => t is "uml:Class" or "uml:Interface" or "uml:Package" or "uml:DataStore";
                if (!isContainerClassifier(srcType) || !isContainerClassifier(dstType))
                {
                    reason = "Aggregation and Composition are only allowed between structural classifiers/packages.";
                    return false;
                }
            }

            return true;
        }

        return true;
    }

    private bool IsReconnectTargetValid(DiagramEdge edge, EdgeEndpointKind endpoint, DiagramNode candidateNode)
    {
        if (Project is null || Diagram is null) return false;
        var rel = Project.FindRelation(edge.RelationId);
        if (rel is null) return false;

        var candidateElem = Project.FindElement(candidateNode.ElementId);
        if (candidateElem is null) return false;

        var otherNodeId = endpoint == EdgeEndpointKind.Source ? edge.TargetNodeId : edge.SourceNodeId;
        var otherNode = Diagram.Nodes.FirstOrDefault(n => n.Id == otherNodeId);
        var otherElem = otherNode is not null ? Project.FindElement(otherNode.ElementId) : null;

        var srcElem = endpoint == EdgeEndpointKind.Source ? candidateElem : otherElem;
        var dstElem = endpoint == EdgeEndpointKind.Source ? otherElem : candidateElem;
        return ValidateRelationEndpoints(rel.RelationType, srcElem, dstElem, out _);
    }

    private Point GetFixedEndpointWorld(DiagramEdge edge, EdgeEndpointKind movingEndpoint)
    {
        var pts = GetEdgePoints(edge);
        if (pts.Count >= 2)
            return movingEndpoint == EdgeEndpointKind.Source ? pts[^1] : pts[0];

        var fixedNodeId = movingEndpoint == EdgeEndpointKind.Source ? edge.TargetNodeId : edge.SourceNodeId;
        var fixedNode = Diagram?.Nodes.FirstOrDefault(n => n.Id == fixedNodeId);
        return fixedNode is not null ? GetCenter(fixedNode) : _hoverWorld;
    }

    private EdgeEndpointKind HitTestEdgeEndpoint(DiagramEdge edge, Point world)
    {
        var pts = GetEdgePoints(edge);
        if (pts.Count < 2) return EdgeEndpointKind.None;

        var tol = 8.5 / Diagram!.Zoom;
        var srcPt = pts[0];
        var dstPt = pts[^1];

        var dSrc = Math.Sqrt((world.X - srcPt.X) * (world.X - srcPt.X) + (world.Y - srcPt.Y) * (world.Y - srcPt.Y));
        var dDst = Math.Sqrt((world.X - dstPt.X) * (world.X - dstPt.X) + (world.Y - dstPt.Y) * (world.Y - dstPt.Y));

        if (dSrc <= tol && dSrc <= dDst) return EdgeEndpointKind.Source;
        if (dDst <= tol) return EdgeEndpointKind.Target;
        return EdgeEndpointKind.None;
    }

    private (int Index, int Count) GetParallelEdgeInfo(DiagramEdge edge)
    {
        if (Diagram is null) return (0, 1);

        var siblings = Diagram.Edges
            .Where(e =>
                (e.SourceNodeId == edge.SourceNodeId && e.TargetNodeId == edge.TargetNodeId) ||
                (e.SourceNodeId == edge.TargetNodeId && e.TargetNodeId == edge.SourceNodeId))
            .ToList();

        if (siblings.Count <= 1) return (0, 1);
        var idx = siblings.IndexOf(edge);
        return (Math.Max(0, idx), siblings.Count);
    }

    private static double GetCenteredLaneOffset(int index, int count, double spacing = 22.0)
    {
        if (count <= 1) return 0;
        return (index - (count - 1) / 2.0) * spacing;
    }

    private void ApplySmartGuides(double dx, double dy)
    {
        _activeGuides.Clear();
        if (Diagram is null || _dragOrigPositions.Count == 0) return;

        var movingSet = _dragOrigPositions.Keys.ToHashSet();
        var others = Diagram.Nodes.Where(n => !movingSet.Contains(n)).ToList();

        double minX = double.MaxValue, minY = double.MaxValue;
        double maxX = double.MinValue, maxY = double.MinValue;
        foreach (var (node, orig) in _dragOrigPositions)
        {
            minX = Math.Min(minX, orig.X + dx);
            minY = Math.Min(minY, orig.Y + dy);
            maxX = Math.Max(maxX, orig.X + dx + node.Width);
            maxY = Math.Max(maxY, orig.Y + dy + node.Height);
        }

        double midX = (minX + maxX) / 2.0;
        double midY = (minY + maxY) / 2.0;
        const double tol = 6.0;

        double? snapDx = null, snapDy = null;
        double bestXDist = tol + 1, bestYDist = tol + 1;
        GuideLine? bestV = null, bestH = null;

        double[] candXs = [minX, midX, maxX];
        double[] candYs = [minY, midY, maxY];

        foreach (var other in others)
        {
            double oLeft = other.X;
            double oMidX = other.X + other.Width / 2.0;
            double oRight = other.X + other.Width;
            double[] targetXs = [oLeft, oMidX, oRight];

            foreach (var cx in candXs)
            {
                foreach (var tx in targetXs)
                {
                    var d = Math.Abs(cx - tx);
                    if (d <= tol && d < bestXDist)
                    {
                        bestXDist = d;
                        snapDx = tx - cx;
                        bestV = new GuideLine(true, tx,
                            Math.Min(minY, other.Y) - 14,
                            Math.Max(maxY, other.Y + other.Height) + 14);
                    }
                }
            }

            double oTop = other.Y;
            double oMidY = other.Y + other.Height / 2.0;
            double oBottom = other.Y + other.Height;
            double[] targetYs = [oTop, oMidY, oBottom];

            foreach (var cy in candYs)
            {
                foreach (var ty in targetYs)
                {
                    var d = Math.Abs(cy - ty);
                    if (d <= tol && d < bestYDist)
                    {
                        bestYDist = d;
                        snapDy = ty - cy;
                        bestH = new GuideLine(false, ty,
                            Math.Min(minX, other.X) - 14,
                            Math.Max(maxX, other.X + other.Width) + 14);
                    }
                }
            }
        }

        var finalDx = dx + (snapDx ?? 0);
        var finalDy = dy + (snapDy ?? 0);

        foreach (var (node, orig) in _dragOrigPositions)
        {
            node.X = snapDx.HasValue ? Math.Round(orig.X + finalDx, 1) : Snap(orig.X + finalDx);
            node.Y = snapDy.HasValue ? Math.Round(orig.Y + finalDy, 1) : Snap(orig.Y + finalDy);
        }

        if (bestV.HasValue) _activeGuides.Add(bestV.Value);
        if (bestH.HasValue) _activeGuides.Add(bestH.Value);
    }

    private void DrawGrid(DrawingContext context)
    {
        if (Diagram is null) return;
        double step = 20 * Diagram.Zoom;
        if (step < 8) return;

        var pen = new Pen(new SolidColorBrush(Color.Parse("#FFF3F4F6")), 1);
        double offsetX = Diagram.PanX % step;
        double offsetY = Diagram.PanY % step;

        for (double x = offsetX; x < Bounds.Width; x += step)
            context.DrawLine(pen, new Point(x, 0), new Point(x, Bounds.Height));
        for (double y = offsetY; y < Bounds.Height; y += step)
            context.DrawLine(pen, new Point(0, y), new Point(Bounds.Width, y));
    }

    private double? GetLifelineDestroyY(DiagramNode lifeline)
    {
        if (Diagram is null || Project is null) return null;

        double? minDestroyY = null;
        foreach (var edge in Diagram.Edges)
        {
            if (edge.TargetNodeId != lifeline.Id) continue;
            var rel = Project.FindRelation(edge.RelationId);
            if (rel?.RelationType != "uml:DestroyMessage") continue;

            var y = edge.Waypoints.Count > 0
                ? edge.Waypoints[0].Y
                : GetCenter(lifeline).Y;

            if (minDestroyY is null || y < minDestroyY.Value)
                minDestroyY = y;
        }

        return minDestroyY;
    }

    private void DrawNode(DrawingContext context, DiagramNode node, bool isExport)
    {
        var elem = Project!.FindElement(node.ElementId);
        var rect = new Rect(node.X, node.Y, node.Width, node.Height);
        var fill = ParseBrush(node.Style.FillColor, "#FFFFFCE8");
        var stroke = ParseBrush(node.Style.StrokeColor, "#FF9C7A2C");
        var textBrush = ParseBrush(node.Style.TextColor, "#FF1E1E1E");
        var pen = new Pen(stroke, node.Style.StrokeThickness, node.Style.IsDashed ? DashStyle.Dash : null);
        var type = elem?.ElementType ?? string.Empty;

        switch (type)
        {
            case "uml:Actor":
                if (Diagram?.DiagramType == "uml:SequenceDiagram")
                {
                    var headRect = new Rect(rect.X, rect.Y, rect.Width, Math.Min(82, rect.Height * 0.4));
                    DrawActor(context, headRect, pen, textBrush, elem?.Name ?? "Actor", node.Style.FontSize);
                    var lineBottom = GetLifelineDestroyY(node) is double dy
                        ? Math.Clamp(dy, headRect.Bottom + 4, rect.Bottom)
                        : rect.Bottom;
                    if (lineBottom > headRect.Bottom + 4)
                        context.DrawLine(new Pen(stroke, 1.4, DashStyle.Dash), new Point(rect.Center.X, headRect.Bottom + 4), new Point(rect.Center.X, lineBottom));
                }
                else
                {
                    DrawActor(context, rect, pen, textBrush, elem?.Name ?? "Actor", node.Style.FontSize);
                }
                break;

            case "uml:UseCase":
                context.DrawEllipse(fill, pen, rect.Center, rect.Width / 2, rect.Height / 2);
                if (!string.IsNullOrWhiteSpace(elem?.Stereotype))
                {
                    DrawSingleLine(context, $"«{elem.Stereotype}»", rect.X + 14, rect.Center.Y - node.Style.FontSize - 4, rect.Width - 28, textBrush, 10, false, false, false, true);
                    DrawSingleLine(context, elem.Name, rect.X + 14, rect.Center.Y - 2, rect.Width - 28, textBrush, node.Style.FontSize, true, elem.IsAbstract, false, true);
                }
                else
                {
                    DrawSingleLine(context, elem?.Name ?? "UseCase", rect.X + 14, rect.Center.Y - node.Style.FontSize / 2 - 2, rect.Width - 28, textBrush, node.Style.FontSize, true, elem?.IsAbstract == true, false, true);
                }
                break;

            case "uml:SystemBoundary":
                context.DrawRectangle(fill, pen, rect, 2, 2);
                DrawSingleLine(context, elem?.Name ?? "System", rect.X + 10, rect.Y + 8, rect.Width - 20, textBrush, node.Style.FontSize, true, false, false, true);
                break;

            case "uml:Lifeline":
                var headerH = Math.Min(36, rect.Height * 0.3);
                var headerRect = new Rect(rect.X, rect.Y, rect.Width, headerH);
                context.DrawRectangle(fill, pen, headerRect, 2, 2);
                DrawCenteredText(context, elem?.Name ?? "Lifeline", headerRect, textBrush, node.Style.FontSize, true);
                var lifeBottom = GetLifelineDestroyY(node) is double ldy
                    ? Math.Clamp(ldy, headerRect.Bottom, rect.Bottom)
                    : rect.Bottom;
                if (lifeBottom > headerRect.Bottom)
                    context.DrawLine(new Pen(stroke, 1.4, DashStyle.Dash), new Point(rect.Center.X, headerRect.Bottom), new Point(rect.Center.X, lifeBottom));
                break;

            case "uml:ExecutionSpec":
                context.DrawRectangle(fill, pen, rect, 1, 1);
                break;

            case "uml:CombinedFragment" or "uml:InteractionUse":
                context.DrawRectangle(fill, pen, rect);
                var opLabel = type == "uml:InteractionUse"
                    ? "ref"
                    : NormalizeFragmentOperator(elem?.Name);
                var tabW = Math.Min(rect.Width * 0.55, Math.Max(48, opLabel.Length * 8 + 20));
                DrawPolygon(context, ParseBrush("#FFFFF8DC", "#FFFFF8DC"), pen,
                [
                    new(rect.Left, rect.Top),
                    new(rect.Left + tabW, rect.Top),
                    new(rect.Left + tabW, rect.Top + 16),
                    new(rect.Left + tabW - 8, rect.Top + 22),
                    new(rect.Left, rect.Top + 22)
                ]);
                DrawSingleLine(context, opLabel, rect.X + 6, rect.Y + 4, tabW - 12, textBrush, 11, true, false, false, false);

                var fragOperands = new List<string>();
                var fragGuard = string.Empty;
                if (!string.IsNullOrWhiteSpace(elem?.Documentation))
                {
                    foreach (var rawLine in elem.Documentation.Split('\n'))
                    {
                        var trimmed = rawLine.Trim();
                        if (string.IsNullOrEmpty(trimmed)) continue;
                        if (trimmed.StartsWith("---", StringComparison.Ordinal))
                        {
                            var opName = trimmed.Trim('-').Trim();
                            fragOperands.Add(string.IsNullOrWhiteSpace(opName) ? $"operand{fragOperands.Count + 1}" : opName);
                        }
                        else if (string.IsNullOrEmpty(fragGuard))
                        {
                            fragGuard = trimmed.Trim('[', ']');
                        }
                    }
                }

                if (type == "uml:InteractionUse" && !string.IsNullOrWhiteSpace(elem?.Name))
                    DrawCenteredText(context, elem.Name, rect, textBrush, node.Style.FontSize, false);
                else if (!string.IsNullOrWhiteSpace(fragGuard))
                    DrawSingleLine(context, $"[{fragGuard}]", rect.X + tabW + 8, rect.Y + 4, rect.Width - tabW - 14, textBrush, 10.5, false, false, false, false);

                if (type == "uml:CombinedFragment" && fragOperands.Count > 0)
                {
                    var bodyTop = rect.Y + 24;
                    var secH = Math.Max(24, (rect.Bottom - bodyTop) / fragOperands.Count);
                    for (int i = 0; i < fragOperands.Count; i++)
                    {
                        var sy = bodyTop + i * secH;
                        if (i > 0 && sy < rect.Bottom - 6)
                            context.DrawLine(new Pen(stroke, 1.1, DashStyle.Dash), new Point(rect.Left, sy), new Point(rect.Right, sy));
                        if (sy + 14 < rect.Bottom)
                            DrawSingleLine(context, $"[{fragOperands[i]}]", rect.X + 10, sy + 3, rect.Width - 20, textBrush, 9.5, false, true, false, false);
                    }
                }
                break;

            case "uml:Partition":
                DrawVerticalPartition(context, rect, elem, fill, pen, textBrush, node.Style.FontSize);
                break;

            case "uml:HorizontalPartition":
                DrawHorizontalPartition(context, rect, elem, fill, pen, textBrush, node.Style.FontSize);
                break;

            case "uml:InitialState" or "uml:ActivityInitial":
                var rInit = Math.Min(rect.Width, rect.Height) / 2 - 4;
                context.DrawEllipse(stroke, pen, rect.Center, rInit, rInit);
                break;

            case "uml:FinalState" or "uml:ActivityFinal":
                var rOut = Math.Min(rect.Width, rect.Height) / 2 - 2;
                context.DrawEllipse(Brushes.White, new Pen(stroke, 2), rect.Center, rOut, rOut);
                context.DrawEllipse(stroke, null, rect.Center, rOut * 0.55, rOut * 0.55);
                DrawLabelBelow(context, elem?.Name ?? string.Empty, rect, textBrush, 11);
                break;

            case "uml:FlowFinal" or "uml:ExitPoint":
                var rFf = Math.Min(rect.Width, rect.Height) / 2 - 2;
                context.DrawEllipse(Brushes.White, pen, rect.Center, rFf, rFf);
                var d = rFf * 0.7;
                context.DrawLine(pen, new Point(rect.Center.X - d, rect.Center.Y - d), new Point(rect.Center.X + d, rect.Center.Y + d));
                context.DrawLine(pen, new Point(rect.Center.X + d, rect.Center.Y - d), new Point(rect.Center.X - d, rect.Center.Y + d));
                DrawLabelBelow(context, elem?.Name ?? string.Empty, rect, textBrush, 11);
                break;

            case "uml:EntryPoint":
                var rEp = Math.Min(rect.Width, rect.Height) / 2 - 2;
                context.DrawEllipse(Brushes.White, pen, rect.Center, rEp, rEp);
                DrawLabelBelow(context, elem?.Name ?? string.Empty, rect, textBrush, 11);
                break;

            case "uml:Terminate":
                var txPen = new Pen(stroke, 2.5);
                context.DrawLine(txPen, rect.TopLeft + new Vector(4, 4), rect.BottomRight - new Vector(4, 4));
                context.DrawLine(txPen, rect.TopRight + new Vector(-4, 4), rect.BottomLeft + new Vector(4, -4));
                break;

            case "uml:ShallowHistory" or "uml:DeepHistory":
                var rH = Math.Min(rect.Width, rect.Height) / 2 - 2;
                context.DrawEllipse(fill, pen, rect.Center, rH, rH);
                DrawCenteredText(context, type == "uml:DeepHistory" ? "H*" : "H", rect, textBrush, 12, true);
                break;

            case "uml:Decision":
                DrawPolygon(context, fill, pen, [new(rect.Center.X, rect.Top), new(rect.Right, rect.Center.Y), new(rect.Center.X, rect.Bottom), new(rect.Left, rect.Center.Y)]);
                DrawLabelBelow(context, elem?.Name ?? string.Empty, rect, textBrush, 11);
                break;

            case "uml:ForkJoin":
                context.DrawRectangle(stroke, pen, rect, 2, 2);
                break;

            case "uml:SendSignal":
                var tip = Math.Min(22, rect.Width * 0.2);
                DrawPolygon(context, fill, pen, [new(rect.Left, rect.Top), new(rect.Right - tip, rect.Top), new(rect.Right, rect.Center.Y), new(rect.Right - tip, rect.Bottom), new(rect.Left, rect.Bottom)]);
                DrawCenteredText(context, elem?.Name ?? "SendSignal", new Rect(rect.X, rect.Y, rect.Width - tip * 0.5, rect.Height), textBrush, node.Style.FontSize, true);
                break;

            case "uml:AcceptEvent":
                var notch = Math.Min(22, rect.Width * 0.2);
                DrawPolygon(context, fill, pen, [new(rect.Left, rect.Top), new(rect.Right, rect.Top), new(rect.Right, rect.Bottom), new(rect.Left, rect.Bottom), new(rect.Left + notch, rect.Center.Y)]);
                DrawCenteredText(context, elem?.Name ?? "AcceptEvent", new Rect(rect.X + notch * 0.5, rect.Y, rect.Width - notch * 0.5, rect.Height), textBrush, node.Style.FontSize, true);
                break;

            case "uml:TimeEvent":
                DrawPolygon(context, fill, pen, [new(rect.Left + 4, rect.Top), new(rect.Right - 4, rect.Top), rect.Center, new(rect.Right - 4, rect.Bottom), new(rect.Left + 4, rect.Bottom), rect.Center]);
                DrawLabelBelow(context, elem?.Name ?? "TimeEvent", rect, textBrush, 11);
                break;

            case "uml:ObjectNode" or "uml:DataStore":
                context.DrawRectangle(fill, pen, rect, 1, 1);
                if (type == "uml:DataStore")
                {
                    DrawSingleLine(context, "«datastore»", rect.X + 4, rect.Y + 6, rect.Width - 8, textBrush, 10, false, false, false, true);
                    DrawSingleLine(context, elem?.Name ?? "DataStore", rect.X + 4, rect.Y + 22, rect.Width - 8, textBrush, node.Style.FontSize, true, false, false, true);
                }
                else
                {
                    DrawCenteredText(context, elem?.Name ?? "Object", rect, textBrush, node.Style.FontSize, true);
                }
                break;

            case "uml:Action":
                context.DrawRectangle(fill, pen, rect, 16, 16);
                DrawCenteredText(context, elem?.Name ?? "Action", rect, textBrush, node.Style.FontSize, true);
                DrawActionPins(context, rect, elem, fill, pen, textBrush);
                break;

            case "uml:State" or "uml:CompositeState":
                context.DrawRectangle(fill, pen, rect, 12, 12);
                DrawStateContent(context, elem, rect, pen, textBrush, node.Style.FontSize, type == "uml:CompositeState");
                break;

            case "uml:Note":
                DrawNote(context, rect, fill, pen, textBrush, elem?.Documentation is { Length: > 0 } dNote ? dNote : elem?.Name ?? "Note", node.Style.FontSize);
                break;

            case "uml:Constraint":
                context.DrawRectangle(fill, new Pen(stroke, 1.2, DashStyle.Dash), rect, 4, 4);
                var bodyText = elem?.Documentation is { Length: > 0 } dCons ? dCons : elem?.Name ?? "constraint";
                DrawCenteredText(context, $"{{{bodyText}}}", rect, textBrush, node.Style.FontSize - 1, false);
                break;

            case "uml:Package":
                var tab = new Rect(rect.X, rect.Y, Math.Min(70, rect.Width * 0.45), 18);
                var body = new Rect(rect.X, rect.Y + 18, rect.Width, Math.Max(20, rect.Height - 18));
                context.DrawRectangle(fill, pen, tab);
                context.DrawRectangle(fill, pen, body);
                DrawCenteredText(context, elem?.Name ?? "Package", body, textBrush, node.Style.FontSize, true);
                break;

            default:
                context.DrawRectangle(fill, pen, rect, 2, 2);
                DrawClassifierContent(context, node, elem, rect, pen, textBrush);
                break;
        }

        if (!isExport && _selectedNodes.Contains(node))
        {
            var isPrimary = SelectedNode == node;
            var selPen = new Pen(isPrimary ? Brushes.DodgerBlue : Brushes.SteelBlue, 1.2 / Diagram!.Zoom, DashStyle.Dash);
            context.DrawRectangle(null, selPen, rect.Inflate(2 / Diagram.Zoom));

            if (isPrimary)
            {
                var hs = 7 / Diagram.Zoom;
                var handlePen = new Pen(Brushes.White, 1 / Diagram.Zoom);
                foreach (var (_, pt) in GetResizeHandles(node))
                {
                    var handleRect = new Rect(pt.X - hs / 2, pt.Y - hs / 2, hs, hs);
                    context.DrawRectangle(Brushes.DodgerBlue, handlePen, handleRect);
                }
            }
        }
    }

    private static void DrawActionPins(
        DrawingContext ctx,
        Rect actionRect,
        ModelElement? elem,
        IBrush fill,
        IPen pen,
        IBrush textBrush)
    {
        if (elem is null || string.IsNullOrWhiteSpace(elem.Documentation))
            return;

        var inPins = new List<string>();
        var outPins = new List<string>();
        foreach (var rawLine in elem.Documentation.Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.StartsWith("inPin:", StringComparison.OrdinalIgnoreCase))
                inPins.Add(line["inPin:".Length..].Trim());
            else if (line.StartsWith("outPin:", StringComparison.OrdinalIgnoreCase))
                outPins.Add(line["outPin:".Length..].Trim());
        }

        const double pinSize = 10;
        for (int i = 0; i < inPins.Count; i++)
        {
            var py = actionRect.Y + 10 + i * 16;
            if (py + pinSize > actionRect.Bottom - 4) break;
            var pinRect = new Rect(actionRect.X - pinSize / 2, py, pinSize, pinSize);
            ctx.DrawRectangle(fill, pen, pinRect);
            if (!string.IsNullOrWhiteSpace(inPins[i]))
                DrawSingleLine(ctx, inPins[i], pinRect.X - 64, pinRect.Y - 2, 60, textBrush, 9.5, false, false, false, false);
        }

        for (int i = 0; i < outPins.Count; i++)
        {
            var py = actionRect.Y + 10 + i * 16;
            if (py + pinSize > actionRect.Bottom - 4) break;
            var pinRect = new Rect(actionRect.Right - pinSize / 2, py, pinSize, pinSize);
            ctx.DrawRectangle(fill, pen, pinRect);
            if (!string.IsNullOrWhiteSpace(outPins[i]))
                DrawSingleLine(ctx, outPins[i], pinRect.Right + 4, pinRect.Y - 2, 60, textBrush, 9.5, false, false, false, false);
        }
    }

    private IEnumerable<(ResizeHandle Handle, Point WorldPos)> GetResizeHandles(DiagramNode node)
    {
        var cx = node.X + node.Width / 2;
        var cy = node.Y + node.Height / 2;
        var r = node.X + node.Width;
        var b = node.Y + node.Height;

        yield return (ResizeHandle.Top, new Point(cx, node.Y));
        yield return (ResizeHandle.Bottom, new Point(cx, b));
        yield return (ResizeHandle.Left, new Point(node.X, cy));
        yield return (ResizeHandle.Right, new Point(r, cy));

        var zoom = Diagram?.Zoom ?? 1.0;
        if (node.Width * zoom >= 32 && node.Height * zoom >= 32)
        {
            yield return (ResizeHandle.TopLeft, new Point(node.X, node.Y));
            yield return (ResizeHandle.TopRight, new Point(r, node.Y));
            yield return (ResizeHandle.BottomLeft, new Point(node.X, b));
            yield return (ResizeHandle.BottomRight, new Point(r, b));
        }
    }

    private ResizeHandle HitTestResizeHandle(DiagramNode node, Point world)
    {
        var tol = 7 / Diagram!.Zoom;
        foreach (var (handle, pt) in GetResizeHandles(node))
        {
            if (Math.Abs(world.X - pt.X) <= tol && Math.Abs(world.Y - pt.Y) <= tol)
                return handle;
        }
        return ResizeHandle.None;
    }

    private static Cursor GetCursorForHandle(ResizeHandle handle) => handle switch
    {
        ResizeHandle.Top or ResizeHandle.Bottom => ResizeNsCursor,
        ResizeHandle.Left or ResizeHandle.Right => ResizeWeCursor,
        ResizeHandle.TopLeft or ResizeHandle.BottomRight => ResizeNwseCursor,
        ResizeHandle.TopRight or ResizeHandle.BottomLeft => ResizeNeswCursor,
        _ => DefaultCursor
    };

    private static List<ModelElement> GetPartitionLanes(ModelElement? elem)
    {
        if (elem is null) return [];
        return elem.Children.Count > 0 ? elem.Children : [elem];
    }

    private ModelElement GetHitPartitionLane(DiagramNode node, ModelElement elem, Point worldPos, out Rect headerScreenRect)
    {
        var lanes = GetPartitionLanes(elem);
        var count = Math.Max(1, lanes.Count);

        if (elem.ElementType == "uml:HorizontalPartition")
        {
            var laneH = node.Height / count;
            var idx = Math.Clamp((int)((worldPos.Y - node.Y) / laneH), 0, count - 1);
            var x = node.X * Diagram!.Zoom + Diagram.PanX;
            var y = (node.Y + idx * laneH) * Diagram.Zoom + Diagram.PanY;
            headerScreenRect = new Rect(x, y, Math.Max(140, node.Width * Diagram.Zoom * 0.4), 30);
            return lanes[idx];
        }

        var laneW = node.Width / count;
        var col = Math.Clamp((int)((worldPos.X - node.X) / laneW), 0, count - 1);
        var cx = (node.X + col * laneW) * Diagram!.Zoom + Diagram.PanX;
        var cy = node.Y * Diagram.Zoom + Diagram.PanY;
        headerScreenRect = new Rect(cx, cy, laneW * Diagram.Zoom, 30);
        return lanes[col];
    }

    private (DiagramNode? ContainerNode, ModelElement? LaneElem) FindEnclosingPartitionLane(Point worldPos, DiagramNode? excludeNode = null)
    {
        if (Diagram is null || Project is null) return (null, null);
        foreach (var n in Diagram.Nodes
            .Where(n => n != excludeNode && Project.FindElement(n.ElementId)?.ElementType is "uml:Partition" or "uml:HorizontalPartition")
            .OrderByDescending(n => n.ZIndex))
        {
            if (!new Rect(n.X, n.Y, n.Width, n.Height).Contains(worldPos))
                continue;
            var partElem = Project.FindElement(n.ElementId);
            if (partElem is null) continue;
            var lane = GetHitPartitionLane(n, partElem, worldPos, out _);
            return (n, lane);
        }
        return (null, null);
    }

    private void AttachToPartitionIfInside(ModelElement childElem, DiagramNode childNode, Point worldPos)
    {
        if (Project is null || Diagram is null || CommandManager is null) return;
        var (_, targetLane) = FindEnclosingPartitionLane(worldPos, childNode);
        if (targetLane is null || targetLane.Id == childElem.Id || childElem.ParentId == targetLane.Id)
            return;

        var oldParentId = childElem.ParentId;
        var oldParentElem = oldParentId is Guid pid ? Project.FindElement(pid) : Project.RootPackage;

        CommandManager.Execute(new RelayCommand("Assign Node to Partition",
            () =>
            {
                oldParentElem?.Children.Remove(childElem);
                childElem.ParentId = targetLane.Id;
                if (!targetLane.Children.Contains(childElem))
                    targetLane.Children.Add(childElem);
            },
            () =>
            {
                targetLane.Children.Remove(childElem);
                childElem.ParentId = oldParentId;
                if (oldParentElem is not null && !oldParentElem.Children.Contains(childElem))
                    oldParentElem.Children.Add(childElem);
            }));
    }

    private void CollectPartitionDescendants(ModelElement partitionRoot, HashSet<Guid> result)
    {
        foreach (var child in partitionRoot.Children)
        {
            result.Add(child.Id);
            CollectPartitionDescendants(child, result);
        }
    }

    private static void DrawVerticalPartition(
        DrawingContext ctx,
        Rect rect,
        ModelElement? elem,
        IBrush fill,
        IPen pen,
        IBrush textBrush,
        double fontSize)
    {
        var lanes = GetPartitionLanes(elem);
        var count = Math.Max(1, lanes.Count);
        var laneW = rect.Width / count;
        var headerH = Math.Min(28, rect.Height * 0.25);
        var headerFill = ParseBrush("#FFE4ECFA", "#FFE4ECFA");

        ctx.DrawRectangle(fill, pen, rect);
        ctx.DrawRectangle(headerFill, pen, new Rect(rect.X, rect.Y, rect.Width, headerH));

        for (int i = 0; i < count; i++)
        {
            var lx = rect.X + i * laneW;
            if (i > 0)
                ctx.DrawLine(pen, new Point(lx, rect.Top), new Point(lx, rect.Bottom));

            var label = lanes.Count > i ? lanes[i].Name : $"Partition{i}";
            DrawSingleLine(ctx, label, lx + 4, rect.Y + (headerH - fontSize - 2) / 2, laneW - 8, textBrush, fontSize, true, false, false, true);
        }
    }

    private static void DrawHorizontalPartition(
        DrawingContext ctx,
        Rect rect,
        ModelElement? elem,
        IBrush fill,
        IPen pen,
        IBrush textBrush,
        double fontSize)
    {
        var lanes = GetPartitionLanes(elem);
        var count = Math.Max(1, lanes.Count);
        var laneH = rect.Height / count;
        var headerW = Math.Min(28, rect.Width * 0.25);
        var headerFill = ParseBrush("#FFE4ECFA", "#FFE4ECFA");

        ctx.DrawRectangle(fill, pen, rect);
        ctx.DrawRectangle(headerFill, pen, new Rect(rect.X, rect.Y, headerW, rect.Height));

        for (int i = 0; i < count; i++)
        {
            var ly = rect.Y + i * laneH;
            if (i > 0)
                ctx.DrawLine(pen, new Point(rect.Left, ly), new Point(rect.Right, ly));

            var headerCell = new Rect(rect.X, ly, headerW, laneH);
            var label = lanes.Count > i ? lanes[i].Name : $"Partition{i}";
            var ft = MakeText(label, textBrush, fontSize, true, false);
            ft.MaxTextWidth = Math.Max(16, laneH - 12);
            ft.MaxLineCount = 1;
            ft.Trimming = TextTrimming.CharacterEllipsis;
            using (ctx.PushTransform(Matrix.CreateTranslation(headerCell.Center.X, headerCell.Center.Y)))
            using (ctx.PushTransform(Matrix.CreateRotation(-Math.PI / 2)))
            {
                ctx.DrawText(ft, new Point(-ft.Width / 2, -ft.Height / 2));
            }
        }
    }

    private static void DrawStateContent(DrawingContext ctx, ModelElement? elem, Rect rect, IPen pen, IBrush textBrush, double fontSize, bool forceHeader)
    {
        if (elem is null) return;

        var behaviorLines = new List<string>();
        var regionNames = new List<string>();
        if (!string.IsNullOrWhiteSpace(elem.Documentation))
        {
            foreach (var rawLine in elem.Documentation.Split('\n'))
            {
                var trimmed = rawLine.Trim();
                if (string.IsNullOrEmpty(trimmed)) continue;
                if (trimmed.StartsWith("---", StringComparison.Ordinal))
                {
                    var rName = trimmed.Trim('-').Trim();
                    regionNames.Add(string.IsNullOrWhiteSpace(rName) ? $"Region {regionNames.Count + 1}" : rName);
                }
                else if (trimmed.StartsWith("entry /", StringComparison.OrdinalIgnoreCase)
                    || trimmed.StartsWith("do /", StringComparison.OrdinalIgnoreCase)
                    || trimmed.StartsWith("exit /", StringComparison.OrdinalIgnoreCase))
                {
                    behaviorLines.Add(trimmed);
                }
            }
        }

        var hasBody = behaviorLines.Count > 0 || regionNames.Count > 0;
        if (!hasBody && !forceHeader)
        {
            DrawCenteredText(ctx, elem.Name, rect, textBrush, fontSize, true);
            return;
        }

        var headerY = rect.Y + 6;
        DrawSingleLine(ctx, elem.Name, rect.X + 8, headerY, rect.Width - 16, textBrush, fontSize, true, false, false, true);
        var lineY = headerY + fontSize + 8;
        ctx.DrawLine(pen, new Point(rect.X, lineY), new Point(rect.Right, lineY));

        var y = lineY + 5;
        if (behaviorLines.Count > 0)
        {
            var behAreaW = Math.Max(40, rect.Width - 16);
            foreach (var line in behaviorLines)
            {
                if (y + 14 > rect.Bottom) break;
                var ft = MakeText(line, textBrush, 10.5, false, false);
                ft.MaxTextWidth = behAreaW;
                ft.MaxLineCount = 1;
                ft.Trimming = TextTrimming.CharacterEllipsis;
                var centeredX = rect.X + 8 + Math.Max(0, (behAreaW - ft.Width) / 2);
                ctx.DrawText(ft, new Point(centeredX, y));
                y += 14;
            }
        }

        if (regionNames.Count > 0 && y + 18 < rect.Bottom)
        {
            y += 3;
            ctx.DrawLine(pen, new Point(rect.X, y), new Point(rect.Right, y));

            var bodyTop = y;
            var colW = rect.Width / regionNames.Count;

            for (int i = 0; i < regionNames.Count; i++)
            {
                var rx = rect.X + i * colW;
                if (i > 0)
                    ctx.DrawLine(new Pen(pen.Brush, 1.1, DashStyle.Dash), new Point(rx, bodyTop), new Point(rx, rect.Bottom));

                var pillRect = new Rect(rx + 6, bodyTop + 5, Math.Max(20, colW - 12), 16);
                ctx.DrawRectangle(ParseBrush("#FFF3F6FC", "#FFF3F6FC"), new Pen(pen.Brush, 0.8), pillRect, 3, 3);
                DrawSingleLine(ctx, regionNames[i], pillRect.X + 4, pillRect.Y + 2, pillRect.Width - 8, textBrush, 9.5, true, false, false, true);
            }
        }
    }

    private static void DrawNote(DrawingContext ctx, Rect r, IBrush fill, IPen pen, IBrush textBrush, string text, double fontSize)
    {
        const double fold = 14;
        DrawPolygon(ctx, fill, pen, [new(r.Left, r.Top), new(r.Right - fold, r.Top), new(r.Right, r.Top + fold), new(r.Right, r.Bottom), new(r.Left, r.Bottom)]);
        ctx.DrawLine(pen, new Point(r.Right - fold, r.Top), new Point(r.Right - fold, r.Top + fold));
        ctx.DrawLine(pen, new Point(r.Right - fold, r.Top + fold), new Point(r.Right, r.Top + fold));
        DrawSingleLine(ctx, text, r.X + 8, r.Y + 10, r.Width - fold - 10, textBrush, fontSize - 1, false, false, false, false);
    }

    private static void DrawClassifierContent(
        DrawingContext context,
        DiagramNode node,
        ModelElement? elem,
        Rect rect,
        IPen pen,
        IBrush textBrush)
    {
        if (elem is null) return;

        double y = rect.Y + 6;
        string headerStereo = !string.IsNullOrWhiteSpace(elem.Stereotype)
            ? $"«{elem.Stereotype}»"
            : elem.ElementType switch
            {
                "uml:Interface" => "«interface»",
                "uml:Enum" => "«enumeration»",
                "uml:DataType" => "«datatype»",
                _ => string.Empty
            };

        if (!string.IsNullOrEmpty(headerStereo))
        {
            DrawSingleLine(context, headerStereo, rect.X + 6, y, rect.Width - 12, textBrush, 10, false, false, false, true);
            y += 14;
        }

        DrawSingleLine(context, elem.Name, rect.X + 6, y, rect.Width - 12, textBrush, node.Style.FontSize, true, elem.IsAbstract, false, true);
        y += node.Style.FontSize + 8;

        bool isClassifier = elem.ElementType is "uml:Class" or "uml:Interface" or "uml:Enum" or "uml:DataType";
        if (!isClassifier) return;

        if (node.Style.ShowAttributes && elem.Attributes.Count > 0 && y < rect.Bottom - 8)
        {
            context.DrawLine(pen, new Point(rect.X, y), new Point(rect.Right, y));
            y += 4;
            foreach (var attr in elem.Attributes)
            {
                if (y + 14 > rect.Bottom) break;
                DrawSingleLine(context, attr.FormatSignature(), rect.X + 6, y, rect.Width - 12, textBrush, 11, false, false, attr.IsStatic, false);
                y += 15;
            }
        }

        if (node.Style.ShowOperations && elem.Operations.Count > 0 && y < rect.Bottom - 8)
        {
            context.DrawLine(pen, new Point(rect.X, y), new Point(rect.Right, y));
            y += 4;
            foreach (var op in elem.Operations)
            {
                if (y + 14 > rect.Bottom) break;
                DrawSingleLine(context, op.FormatSignature(), rect.X + 6, y, rect.Width - 12, textBrush, 11, false, op.IsAbstract, op.IsStatic, false);
                y += 15;
            }
        }
    }

    private static bool IsSequenceMessage(string relType) =>
        relType is "uml:Message" or "uml:AsyncMessage" or "uml:ReturnMessage" or "uml:CreateMessage" or "uml:DestroyMessage" or "uml:SelfMessage";

    private static string FormatGuard(string guard)
    {
        var g = guard.Trim();
        if (string.IsNullOrEmpty(g)) return string.Empty;
        return g.StartsWith('[') && g.EndsWith(']') ? g : $"[{g}]";
    }

    private static string FormatRelationCenterLabel(ModelRelation? rel)
    {
        if (rel is null) return string.Empty;

        if (IsSequenceMessage(rel.RelationType))
        {
            var call = !string.IsNullOrWhiteSpace(rel.Argument) && !rel.Name.Contains('(')
                ? $"{rel.Name}({rel.Argument})"
                : rel.Name;

            if (rel.RelationType == "uml:CreateMessage")
                return $"«create» {call}".Trim();

            return !string.IsNullOrWhiteSpace(rel.Stereotype)
                ? $"«{rel.Stereotype}» {call}".Trim()
                : call;
        }

        if (rel.RelationType is "uml:ControlFlow" or "uml:ObjectFlow")
        {
            var guard = FormatGuard(rel.Guard);
            if (!string.IsNullOrWhiteSpace(guard))
            {
                var showName = !string.IsNullOrWhiteSpace(rel.Name) &&
                    !string.Equals(rel.Name, "ControlFlow", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(rel.Name, "ObjectFlow", StringComparison.OrdinalIgnoreCase);
                return showName ? $"{rel.Name} {guard}" : guard;
            }
            return rel.Name;
        }

        if (rel.RelationType == "uml:Transition")
        {
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(rel.ReceivedEvent))
                parts.Add(rel.ReceivedEvent.Trim());
            var guard = FormatGuard(rel.Guard);
            if (!string.IsNullOrEmpty(guard))
                parts.Add(guard);
            if (!string.IsNullOrWhiteSpace(rel.ActionExpression))
                parts.Add($"/ {rel.ActionExpression.Trim()}");
            else if (!string.IsNullOrWhiteSpace(rel.SentSignal))
                parts.Add($"/ ^{rel.SentSignal.Trim()}");

            return parts.Count > 0 ? string.Join(" ", parts) : rel.Name;
        }

        return rel.RelationType switch
        {
            "uml:Include" => $"«include» {rel.Name}".Trim(),
            "uml:Extend" => $"«extend» {rel.Name}".Trim(),
            _ => !string.IsNullOrWhiteSpace(rel.Stereotype)
                ? $"«{rel.Stereotype}» {rel.Name}".Trim()
                : rel.Name
        };
    }

    private List<Point> GetEdgePoints(DiagramEdge edge)
    {
        var src = Diagram?.Nodes.FirstOrDefault(n => n.Id == edge.SourceNodeId);
        var dst = Diagram?.Nodes.FirstOrDefault(n => n.Id == edge.TargetNodeId);
        if (src is null || dst is null) return [];

        var rel = Project?.FindRelation(edge.RelationId);
        var relType = rel?.RelationType ?? "uml:Association";
        var (parallelIdx, parallelCount) = GetParallelEdgeInfo(edge);
        var laneOffset = GetCenteredLaneOffset(parallelIdx, parallelCount, 22.0);
        var (srcRatio, dstRatio) = GetEdgeAnchorRatios(edge.Id);

        if (src.Id == dst.Id)
        {
            if (IsSequenceMessage(relType))
            {
                var y = edge.Waypoints.Count > 0 ? edge.Waypoints[0].Y : src.Y + 110 + laneOffset;
                var x = GetCenter(src).X;
                return [new(x, y), new(x + 42, y), new(x + 42, y + 26), new(x, y + 26)];
            }

            var rx = src.X + src.Width;
            var ty = src.Y + 14 + laneOffset;
            return [new(rx, ty), new(rx + 32, ty), new(rx + 32, ty + 30), new(rx, ty + 30)];
        }

        if (IsSequenceMessage(relType))
        {
            var dstElemType = Project?.FindElement(dst.ElementId)?.ElementType;
            if (relType == "uml:CreateMessage" && dstElemType == "uml:Lifeline")
            {
                var dstHeaderH = Math.Min(36, dst.Height * 0.3);
                var dstBoxCenterY = dst.Y + dstHeaderH / 2.0;
                var startX = GetCenter(src).X;
                var endX = startX <= dst.X + dst.Width / 2.0 ? dst.X : dst.X + dst.Width;
                return [new Point(startX, dstBoxCenterY), new Point(endX, dstBoxCenterY)];
            }

            var minY = Math.Max(src.Y, dst.Y) + 46;
            var maxY = Math.Min(src.Y + src.Height, dst.Y + dst.Height) - 10;
            var y = edge.Waypoints.Count > 0
                ? edge.Waypoints[0].Y
                : Math.Clamp((GetCenter(src).Y + GetCenter(dst).Y) / 2 + laneOffset, minY, Math.Max(minY, maxY));
            return [new Point(GetCenter(src).X, y), new Point(GetCenter(dst).X, y)];
        }

        if (edge.Waypoints.Count > 0)
        {
            var pts = new List<Point>(edge.Waypoints.Count + 2);
            var firstWp = new Point(edge.Waypoints[0].X, edge.Waypoints[0].Y);
            var lastWp = new Point(edge.Waypoints[^1].X, edge.Waypoints[^1].Y);
            pts.Add(GetNodeAnchorPoint(src, firstWp, srcRatio));
            foreach (var wp in edge.Waypoints)
                pts.Add(new Point(wp.X, wp.Y));
            pts.Add(GetNodeAnchorPoint(dst, lastWp, dstRatio));
            return pts;
        }

        var c1 = GetCenter(src);
        var c2 = GetCenter(dst);

        if (Math.Abs(laneOffset) > 0.01)
        {
            var vx = c2.X - c1.X;
            var vy = c2.Y - c1.Y;
            var vLen = Math.Sqrt(vx * vx + vy * vy);
            if (vLen > 0.01)
            {
                var px = -vy / vLen * laneOffset;
                var py = vx / vLen * laneOffset;
                var s1 = new Point(c1.X + px, c1.Y + py);
                var s2 = new Point(c2.X + px, c2.Y + py);

                if (!edge.IsOrthogonal)
                    return [GetNodeAnchorPoint(src, s2, srcRatio), GetNodeAnchorPoint(dst, s1, dstRatio)];

                var a = GetNodeAnchorPoint(src, s2, srcRatio);
                var b = GetNodeAnchorPoint(dst, s1, dstRatio);
                if (Math.Abs(b.X - a.X) >= Math.Abs(b.Y - a.Y))
                {
                    var midX = (a.X + b.X) / 2.0;
                    if (Math.Abs(a.Y - b.Y) < 4) return [a, b];
                    return [a, new Point(midX, a.Y), new Point(midX, b.Y), b];
                }
                else
                {
                    var midY = (a.Y + b.Y) / 2.0;
                    if (Math.Abs(a.X - b.X) < 4) return [a, b];
                    return [a, new Point(a.X, midY), new Point(b.X, midY), b];
                }
            }
        }

        if (!edge.IsOrthogonal)
            return [GetNodeAnchorPoint(src, c2, srcRatio), GetNodeAnchorPoint(dst, c1, dstRatio)];

        var dx = c2.X - c1.X;
        var dy = c2.Y - c1.Y;

        if (Math.Abs(dx) >= Math.Abs(dy))
        {
            var x1 = dx >= 0 ? src.X + src.Width : src.X;
            var x2 = dx >= 0 ? dst.X : dst.X + dst.Width;
            var y1 = src.Y + src.Height * srcRatio;
            var y2 = dst.Y + dst.Height * dstRatio;
            var midX = (x1 + x2) / 2;
            if (Math.Abs(y1 - y2) < 4)
                return [new Point(x1, y1), new Point(x2, y2)];
            return [new Point(x1, y1), new Point(midX, y1), new Point(midX, y2), new Point(x2, y2)];
        }
        else
        {
            var y1 = dy >= 0 ? src.Y + src.Height : src.Y;
            var y2 = dy >= 0 ? dst.Y : dst.Y + dst.Height;
            var x1 = src.X + src.Width * srcRatio;
            var x2 = dst.X + dst.Width * dstRatio;
            var midY = (y1 + y2) / 2;
            if (Math.Abs(x1 - x2) < 4)
                return [new Point(x1, y1), new Point(x2, y2)];
            return [new Point(x1, y1), new Point(x1, midY), new Point(x2, midY), new Point(x2, y2)];
        }
    }

    private void DrawEdge(DrawingContext context, DiagramEdge edge, bool isExport)
    {
        var pts = GetEdgePoints(edge);
        if (pts.Count < 2) return;

        var rel = Project!.FindRelation(edge.RelationId);
        var relType = rel?.RelationType ?? "uml:Association";
        var isSelected = !isExport && SelectedEdge == edge;
        var (parallelIdx, parallelCount) = GetParallelEdgeInfo(edge);
        var laneOffset = GetCenteredLaneOffset(parallelIdx, parallelCount, 22.0);

        bool dashed = edge.Style.IsDashed || relType is
            "uml:Realization" or "uml:Dependency" or "uml:Include" or "uml:Extend"
            or "uml:ReturnMessage" or "uml:CreateMessage" or "uml:ObjectFlow";

        var stroke = isSelected ? Brushes.DodgerBlue : ParseBrush(edge.Style.StrokeColor, "#FF5C430D");
        var pen = new Pen(stroke, isSelected ? 2.2 : 1.4, dashed ? DashStyle.Dash : null);

        for (int i = 0; i < pts.Count - 1; i++)
            context.DrawLine(pen, pts[i], pts[i + 1]);

        var srcFrom = pts[1];
        var srcTo = pts[0];
        var dstFrom = pts[^2];
        var dstTo = pts[^1];
        var nav = rel?.Navigability ?? NavigabilityKind.SourceToTarget;

        if (relType is "uml:Generalization" or "uml:Realization")
        {
            DrawTriangleHead(context, dstFrom, dstTo, Brushes.White, pen);
        }
        else if (relType == "uml:Composition")
        {
            DrawDiamondHead(context, srcFrom, srcTo, stroke, pen);
            if (nav is NavigabilityKind.SourceToTarget or NavigabilityKind.Bidirectional)
                DrawOpenArrow(context, dstFrom, dstTo, pen);
        }
        else if (relType == "uml:Aggregation")
        {
            DrawDiamondHead(context, srcFrom, srcTo, Brushes.White, pen);
            if (nav is NavigabilityKind.SourceToTarget or NavigabilityKind.Bidirectional)
                DrawOpenArrow(context, dstFrom, dstTo, pen);
        }
        else if (relType == "uml:Association")
        {
            if (nav is NavigabilityKind.SourceToTarget or NavigabilityKind.Bidirectional)
                DrawOpenArrow(context, dstFrom, dstTo, pen);
            if (nav is NavigabilityKind.TargetToSource or NavigabilityKind.Bidirectional)
                DrawOpenArrow(context, srcFrom, srcTo, pen);
        }
        else if (relType is "uml:Message" or "uml:SelfMessage")
        {
            DrawTriangleHead(context, dstFrom, dstTo, stroke, pen);
        }
        else if (relType == "uml:DestroyMessage")
        {
            DrawTriangleHead(context, dstFrom, dstTo, stroke, pen);
            var xPen = new Pen(stroke, 2);
            context.DrawLine(xPen, dstTo + new Vector(-6, -6), dstTo + new Vector(6, 6));
            context.DrawLine(xPen, dstTo + new Vector(6, -6), dstTo + new Vector(-6, 6));
        }
        else
        {
            DrawOpenArrow(context, dstFrom, dstTo, pen);
        }

        var centerLabel = FormatRelationCenterLabel(rel);
        if (!string.IsNullOrWhiteSpace(centerLabel))
        {
            var midIdx = (pts.Count - 1) / 2;
            var mid = new Point((pts[midIdx].X + pts[midIdx + 1].X) / 2, (pts[midIdx].Y + pts[midIdx + 1].Y) / 2 - 15 + laneOffset * 0.4);
            var ft = MakeText(centerLabel, Brushes.Black, 11, false, false);
            context.DrawText(ft, new Point(mid.X - ft.Width / 2, mid.Y));
        }

        if (rel is not null)
        {
            DrawEndAnnotation(context, pts[0], pts[1], rel.SourceRole, rel.SourceVisibility, rel.SourceMultiplicity);
            DrawEndAnnotation(context, pts[^1], pts[^2], rel.TargetRole, rel.TargetVisibility, rel.TargetMultiplicity);
        }

        if (isSelected)
        {
            var handleRadius = 5.0 / Diagram!.Zoom;
            var handlePen = new Pen(Brushes.White, 1.2 / Diagram.Zoom);

            foreach (var sh in GetShapeHandlePoints(edge))
                context.DrawEllipse(Brushes.DodgerBlue, handlePen, sh, handleRadius, handleRadius);

            context.DrawEllipse(Brushes.DodgerBlue, handlePen, pts[0], handleRadius, handleRadius);
            context.DrawEllipse(Brushes.DodgerBlue, handlePen, pts[^1], handleRadius, handleRadius);
        }
    }

    private static void DrawEndAnnotation(
        DrawingContext ctx,
        Point anchor,
        Point next,
        string role,
        VisibilityKind vis,
        string multiplicity)
    {
        var hasRole = !string.IsNullOrWhiteSpace(role);
        var hasMult = !string.IsNullOrWhiteSpace(multiplicity);
        if (!hasRole && !hasMult) return;

        var dx = next.X - anchor.X;
        var dy = next.Y - anchor.Y;
        var len = Math.Sqrt(dx * dx + dy * dy);
        if (len < 1) return;

        var ux = dx / len;
        var uy = dy / len;
        var basePos = new Point(anchor.X + ux * 24, anchor.Y + uy * 24);
        var nx = -uy;
        var ny = ux;

        if (hasMult)
        {
            var ft = MakeText(multiplicity, Brushes.Black, 10.5, false, false);
            ctx.DrawText(ft, new Point(basePos.X + nx * 13 - ft.Width / 2, basePos.Y + ny * 13 - ft.Height / 2));
        }

        if (hasRole)
        {
            var ft = MakeText($"{ModelAttribute.FormatVisibility(vis)} {role}", Brushes.Black, 10.5, false, false);
            ctx.DrawText(ft, new Point(basePos.X - nx * 15 - ft.Width / 2, basePos.Y - ny * 15 - ft.Height / 2));
        }
    }

    private DiagramNode? FindNearestLifeline(double worldX, double maxDistance)
    {
        if (Diagram is null || Project is null) return null;

        DiagramNode? best = null;
        double bestDist = maxDistance;

        foreach (var n in Diagram.Nodes)
        {
            var t = Project.FindElement(n.ElementId)?.ElementType;
            if (t is not ("uml:Lifeline" or "uml:Actor")) continue;

            var dist = Math.Abs(GetCenter(n).X - worldX);
            if (dist <= bestDist)
            {
                bestDist = dist;
                best = n;
            }
        }

        return best;
    }

    private DiagramNode ResolveMessageEndpointNode(DiagramNode node)
    {
        var elem = Project?.FindElement(node.ElementId);
        if (elem?.ElementType == "uml:ExecutionSpec")
        {
            var host = FindNearestLifeline(GetCenter(node).X, 40);
            if (host is not null)
                return host;
        }
        return node;
    }

    private double GetLifelineMinExecY(DiagramNode lifeline)
    {
        var t = Project?.FindElement(lifeline.ElementId)?.ElementType;
        var headerH = t == "uml:Actor"
            ? Math.Min(82, lifeline.Height * 0.4)
            : Math.Min(36, lifeline.Height * 0.3);
        return lifeline.Y + headerH + 6;
    }

    private DiagramNode? FindEnclosingCompositeState(Point worldPos, DiagramNode? excludeNode = null)
    {
        if (Diagram is null || Project is null) return null;
        foreach (var n in Diagram.Nodes
            .Where(n => n != excludeNode && Project.FindElement(n.ElementId)?.ElementType == "uml:CompositeState")
            .OrderByDescending(n => n.ZIndex))
        {
            if (new Rect(n.X, n.Y, n.Width, n.Height).Contains(worldPos))
                return n;
        }
        return null;
    }

    private void AttachToCompositeIfInside(ModelElement childElem, DiagramNode childNode, Point worldPos)
    {
        if (Project is null || Diagram is null || CommandManager is null) return;
        var targetComp = FindEnclosingCompositeState(worldPos, childNode);
        var currentParentId = childElem.ParentId;

        if (targetComp is not null)
        {
            var compElem = Project.FindElement(targetComp.ElementId);
            if (compElem is not null && compElem.Id != childElem.Id && currentParentId != compElem.Id)
            {
                var oldParentElem = currentParentId is Guid pid ? Project.FindElement(pid) : Project.RootPackage;
                CommandManager.Execute(new RelayCommand("Nest State Inside CompositeState",
                    () =>
                    {
                        oldParentElem?.Children.Remove(childElem);
                        childElem.ParentId = compElem.Id;
                        if (!compElem.Children.Contains(childElem))
                            compElem.Children.Add(childElem);
                        childNode.ZIndex = Math.Max(childNode.ZIndex, targetComp.ZIndex + 1);
                    },
                    () =>
                    {
                        compElem.Children.Remove(childElem);
                        childElem.ParentId = currentParentId;
                        if (oldParentElem is not null && !oldParentElem.Children.Contains(childElem))
                            oldParentElem.Children.Add(childElem);
                    }));
            }
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (Project is null || Diagram is null || CommandManager is null || Registry is null)
            return;

        Focus();
        var props = e.GetCurrentPoint(this).Properties;
        var screenPos = e.GetPosition(this);
        var worldPos = ScreenToWorld(screenPos);
        var mods = e.KeyModifiers;

        if (props.IsRightButtonPressed || props.IsMiddleButtonPressed ||
            (props.IsLeftButtonPressed && mods.HasFlag(KeyModifiers.Alt)))
        {
            _isPanning = true;
            _lastPanScreen = screenPos;
            Cursor = PanCursor;
            e.Pointer.Capture(this);
            return;
        }

        if (!props.IsLeftButtonPressed)
            return;

        if (SelectedEdge is not null && ActiveTool is null)
        {
            var ep = HitTestEdgeEndpoint(SelectedEdge, worldPos);
            if (ep != EdgeEndpointKind.None)
            {
                _reconnectingEdge = SelectedEdge;
                _reconnectingEndpoint = ep;
                _reconnectHoverNode = HitTestNode(worldPos);
                var ratios = GetEdgeAnchorRatios(SelectedEdge.Id);
                _origAnchorRatio = ep == EdgeEndpointKind.Source ? ratios.SrcRatio : ratios.DstRatio;
                _hoverWorld = worldPos;
                Cursor = ReconnectCursor;
                e.Pointer.Capture(this);
                InvalidateVisual();
                return;
            }

            var shapeSlot = HitTestShapeHandle(SelectedEdge, worldPos);
            if (shapeSlot >= 0)
            {
                BeginDraggingShapeHandle(SelectedEdge, shapeSlot, worldPos);
                Cursor = ReconnectCursor;
                e.Pointer.Capture(this);
                InvalidateVisual();
                return;
            }

            var wpIdx = HitTestBendpoint(SelectedEdge, worldPos);
            if (wpIdx >= 0)
            {
                _draggingBendpointEdge = SelectedEdge;
                _draggingBendpointIndex = wpIdx;
                _origWaypoints = SelectedEdge.Waypoints.Select(p => p.Clone()).ToList();
                e.Pointer.Capture(this);
                return;
            }
        }

        if (SelectedNode is not null && ActiveTool is null)
        {
            var handle = HitTestResizeHandle(SelectedNode, worldPos);
            if (handle != ResizeHandle.None)
            {
                _resizingNode = SelectedNode;
                _activeResizeHandle = handle;
                _origNodeRect = new Rect(SelectedNode.X, SelectedNode.Y, SelectedNode.Width, SelectedNode.Height);
                _dragStartWorld = worldPos;
                e.Pointer.Capture(this);
                return;
            }
        }

        var hitNode = HitTestNode(worldPos);
        var hitNodeType = hitNode is not null ? Project.FindElement(hitNode.ElementId)?.ElementType : null;

        if (ActiveTool is null && (hitNode is null || hitNodeType is "uml:Partition" or "uml:HorizontalPartition" or "uml:CompositeState"))
        {
            var edgeHit = HitTestEdge(worldPos, out var segIdx);
            if (edgeHit is not null)
            {
                SelectEdge(edgeHit);

                if (e.ClickCount == 2)
                {
                    if (mods.HasFlag(KeyModifiers.Control))
                    {
                        var newList = edgeHit.Waypoints.Select(p => p.Clone()).ToList();
                        var insertAt = newList.Count == 0 ? 0 : Math.Clamp(segIdx, 0, newList.Count);
                        newList.Insert(insertAt, new DiagramPoint(Snap(worldPos.X), Snap(worldPos.Y)));
                        CommandManager.Execute(new UpdateEdgeRoutingCommand(edgeHit, edgeHit.IsOrthogonal, newList));
                        StatusChanged?.Invoke("Added bendpoint (drag blue dot to reshape)");
                    }
                    else
                    {
                        EdgeEditRequested?.Invoke(edgeHit);
                    }
                }
                else
                {
                    StatusChanged?.Invoke("Link selected (drag blue dots to shape or reconnect, double-click to edit)");
                }

                InvalidateVisual();
                return;
            }
        }

        if (e.ClickCount == 2 && ActiveTool is null && hitNode is not null)
        {
            SetSelection([hitNode]);
            var hitElem = Project.FindElement(hitNode.ElementId);
            if (hitElem is not null && hitElem.ElementType is "uml:Partition" or "uml:HorizontalPartition")
            {
                var laneElem = GetHitPartitionLane(hitNode, hitElem, worldPos, out var laneRect);
                NodeRenameRequested?.Invoke(hitNode, laneElem, laneRect);
            }
            else
            {
                NodeRenameRequested?.Invoke(hitNode, null, null);
            }
            return;
        }

        if (ActiveTool is not null && !ActiveTool.IsRelation)
        {
            var targetType = ActiveTool.TargetType;
            var hitType = hitNode is not null ? Project.FindElement(hitNode.ElementId)?.ElementType : null;
            var canPlace = hitNode is null
                || IsContainerType(hitType)
                || targetType == "uml:ExecutionSpec"
                || targetType is "uml:Partition" or "uml:HorizontalPartition";

            if (canPlace)
            {
                var parentCompElem = hitNode is not null && hitType == "uml:CompositeState"
                    ? Project.FindElement(hitNode.ElementId)
                    : null;

                var (_, hitLaneElem) = hitNode is not null && hitType is "uml:Partition" or "uml:HorizontalPartition"
                    ? FindEnclosingPartitionLane(worldPos, null)
                    : (null, null);

                var ownerId = parentCompElem?.Id
                    ?? hitLaneElem?.Id
                    ?? (Diagram.OwnerElementId != Guid.Empty ? Diagram.OwnerElementId : Project.RootPackage.Id);

                if (targetType is "uml:Partition" or "uml:HorizontalPartition")
                {
                    CreatePartitionContainer(targetType, ownerId, worldPos);
                    return;
                }

                var isFragment = targetType == "uml:CombinedFragment";
                var defaultName = targetType switch
                {
                    "uml:CombinedFragment" => NormalizeFragmentOperator(ActiveTool.Label),
                    "uml:InteractionUse" => "RefInteraction",
                    "uml:Constraint" => "constraint",
                    "uml:SystemBoundary" => "System",
                    _ => ActiveTool.Label.Replace(" ", string.Empty).Replace("/", string.Empty)
                };

                var defaultDoc = isFragment && string.Equals(defaultName, "par", StringComparison.OrdinalIgnoreCase)
                    ? "--- operand1\n--- operand2"
                    : string.Empty;

                var newElem = new ModelElement
                {
                    Name = defaultName,
                    ElementType = targetType,
                    Documentation = defaultDoc,
                    ParentId = parentCompElem?.Id ?? hitLaneElem?.Id
                };
                var (w, h, z) = GetDefaultNodeLayout(targetType, Diagram.DiagramType);
                if ((parentCompElem is not null || hitLaneElem is not null) && hitNode is not null)
                    z = Math.Max(z, hitNode.ZIndex + 1);

                var x = Snap(worldPos.X);
                var y = Snap(worldPos.Y);

                if (targetType == "uml:ExecutionSpec")
                {
                    var lifeline = FindNearestLifeline(worldPos.X, 220);
                    if (lifeline is not null)
                    {
                        x = GetCenter(lifeline).X - w / 2;
                        y = Math.Max(y, GetLifelineMinExecY(lifeline));
                    }
                }

                var newNode = new DiagramNode
                {
                    ElementId = newElem.Id,
                    X = x,
                    Y = y,
                    Width = w,
                    Height = h,
                    ZIndex = z,
                    Style = Registry.GetDefaultStyle(newElem.ElementType)
                };

                CommandManager.Execute(new CompositeCommand($"Create {newElem.Name}",
                [
                    new AddElementCommand(Project, ownerId, newElem),
                    new AddNodeCommand(Diagram, newNode)
                ]));

                ActiveTool = null;
                SetSelection([newNode]);
                ModelMutated?.Invoke();
                StatusChanged?.Invoke($"Created {newElem.Name}");
                return;
            }
        }

        if (ActiveTool is not null && ActiveTool.IsRelation && hitNode is not null)
        {
            if (ActiveTool.TargetType == "uml:SelfMessage")
            {
                var elem = Project.FindElement(hitNode.ElementId);
                if (!ValidateRelationEndpoints(ActiveTool.TargetType, elem, elem, out var selfReason))
                {
                    ActiveTool = null;
                    ReportInvalidRelation(selfReason);
                    InvalidateVisual();
                    return;
                }

                CreateLink(hitNode, hitNode, ActiveTool, worldPos);
                ActiveTool = null;
                return;
            }

            if (_linkSourceNode is null)
            {
                _linkSourceNode = hitNode;
                _hoverWorld = worldPos;
                StatusChanged?.Invoke($"Select target node for {ActiveTool.Label}...");
                InvalidateVisual();
                return;
            }

            if (_linkSourceNode != hitNode || ActiveTool.TargetType == "uml:Transition")
            {
                var srcElem = Project.FindElement(_linkSourceNode.ElementId);
                var dstElem = Project.FindElement(hitNode.ElementId);
                if (!ValidateRelationEndpoints(ActiveTool.TargetType, srcElem, dstElem, out var reason))
                {
                    ReportInvalidRelation(reason);
                }
                else
                {
                    CreateLink(_linkSourceNode, hitNode, ActiveTool, worldPos);
                }
            }

            _linkSourceNode = null;
            ActiveTool = null;
            InvalidateVisual();
            return;
        }

        _linkSourceNode = null;

        if (hitNode is null)
        {
            var hitEdge = HitTestEdge(worldPos, out var segIdx);
            if (hitEdge is not null)
            {
                SelectEdge(hitEdge);

                if (e.ClickCount == 2)
                {
                    if (mods.HasFlag(KeyModifiers.Control))
                    {
                        var newList = hitEdge.Waypoints.Select(p => p.Clone()).ToList();
                        var insertAt = newList.Count == 0 ? 0 : Math.Clamp(segIdx, 0, newList.Count);
                        newList.Insert(insertAt, new DiagramPoint(Snap(worldPos.X), Snap(worldPos.Y)));
                        CommandManager.Execute(new UpdateEdgeRoutingCommand(hitEdge, hitEdge.IsOrthogonal, newList));
                        StatusChanged?.Invoke("Added bendpoint (drag blue dot to reshape)");
                    }
                    else
                    {
                        EdgeEditRequested?.Invoke(hitEdge);
                    }
                }
                else
                {
                    StatusChanged?.Invoke("Link selected (drag blue dots to shape or reconnect, double-click to edit)");
                }

                InvalidateVisual();
                return;
            }

            if (!mods.HasFlag(KeyModifiers.Shift))
                ClearSelection();
            _isMarqueeSelecting = true;
            _marqueeStartWorld = worldPos;
            _hoverWorld = worldPos;
            e.Pointer.Capture(this);
            InvalidateVisual();
            return;
        }

        SelectedEdge = null;
        if (mods.HasFlag(KeyModifiers.Shift))
        {
            if (!_selectedNodes.Remove(hitNode))
                _selectedNodes.Add(hitNode);
            SelectedNode = _selectedNodes.Contains(hitNode) ? hitNode : _selectedNodes.LastOrDefault();
            EdgeSelectionChanged?.Invoke(null);
            SelectionChanged?.Invoke(SelectedNode, _selectedNodes);
        }
        else if (!_selectedNodes.Contains(hitNode))
        {
            SetSelection([hitNode]);
        }
        else
        {
            SelectedNode = hitNode;
            EdgeSelectionChanged?.Invoke(null);
            SelectionChanged?.Invoke(SelectedNode, _selectedNodes);
        }

        _dragOrigPositions.Clear();
        foreach (var n in _selectedNodes)
            _dragOrigPositions[n] = new Point(n.X, n.Y);

        foreach (var n in _selectedNodes.ToList())
        {
            var elem = Project.FindElement(n.ElementId);
            if (elem?.ElementType is "uml:CompositeState" or "uml:Partition" or "uml:HorizontalPartition")
            {
                var descendantIds = new HashSet<Guid>();
                CollectPartitionDescendants(elem, descendantIds);
                foreach (var childNode in Diagram.Nodes)
                {
                    if (!_dragOrigPositions.ContainsKey(childNode) && descendantIds.Contains(childNode.ElementId))
                        _dragOrigPositions[childNode] = new Point(childNode.X, childNode.Y);
                }
            }

            if (elem?.ElementType is not ("uml:Lifeline" or "uml:Actor")) continue;
            var cx = GetCenter(n).X;
            foreach (var other in Diagram.Nodes)
            {
                if (_dragOrigPositions.ContainsKey(other)) continue;
                if (Project.FindElement(other.ElementId)?.ElementType == "uml:ExecutionSpec" &&
                    Math.Abs(GetCenter(other).X - cx) <= 6)
                {
                    _dragOrigPositions[other] = new Point(other.X, other.Y);
                }
            }
        }

        _dragOrigWaypoints.Clear();
        var movedNodeIds = _dragOrigPositions.Keys.Select(n => n.Id).ToHashSet();
        foreach (var edge in Diagram.Edges)
        {
            if (movedNodeIds.Contains(edge.SourceNodeId) && movedNodeIds.Contains(edge.TargetNodeId))
            {
                foreach (var wp in edge.Waypoints)
                    _dragOrigWaypoints[wp] = new Point(wp.X, wp.Y);
            }
        }

        _isDraggingSelection = _selectedNodes.Count > 0;
        _dragStartWorld = worldPos;
        e.Pointer.Capture(this);
        InvalidateVisual();
    }

    private void CreatePartitionContainer(string partitionType, Guid ownerId, Point worldPos)
    {
        var existingContainers = Diagram!.Nodes.Count(n =>
            Project!.FindElement(n.ElementId)?.ElementType is "uml:Partition" or "uml:HorizontalPartition");
        var existingLanes = Diagram.Nodes
            .Select(n => Project!.FindElement(n.ElementId))
            .Where(e => e?.ElementType is "uml:Partition" or "uml:HorizontalPartition")
            .Sum(e => Math.Max(1, e!.Children.Count));

        var container = new ModelElement
        {
            Name = existingContainers == 0 ? "Partitions" : $"Partitions{existingContainers + 1}",
            ElementType = partitionType
        };

        var lane1 = new ModelElement
        {
            Name = existingLanes == 0 ? "Partition" : $"Partition{existingLanes}",
            ElementType = partitionType,
            ParentId = container.Id
        };
        var lane2 = new ModelElement
        {
            Name = $"Partition{existingLanes + 1}",
            ElementType = partitionType,
            ParentId = container.Id
        };
        container.Children.Add(lane1);
        container.Children.Add(lane2);

        var (w, h, z) = GetDefaultNodeLayout(partitionType, Diagram.DiagramType);
        var node = new DiagramNode
        {
            ElementId = container.Id,
            X = Snap(worldPos.X),
            Y = Snap(worldPos.Y),
            Width = w,
            Height = h,
            ZIndex = z,
            Style = Registry!.GetDefaultStyle(partitionType)
        };

        CommandManager!.Execute(new CompositeCommand("Create Partitions",
        [
            new AddElementCommand(Project!, ownerId, container),
            new AddNodeCommand(Diagram, node)
        ]));

        ActiveTool = null;
        SetSelection([node]);
        ModelMutated?.Invoke();
        StatusChanged?.Invoke($"Created {lane1.Name} / {lane2.Name}");
    }

    private void CreateLink(DiagramNode src, DiagramNode dst, PaletteItem tool, Point worldPos)
    {
        var relType = NormalizeRelationType(tool.TargetType);
        if (IsSequenceMessage(relType))
        {
            src = ResolveMessageEndpointNode(src);
            dst = ResolveMessageEndpointNode(dst);
        }

        var nav = tool.TargetType == "uml:Association" ? NavigabilityKind.None : NavigabilityKind.SourceToTarget;
        var rel = new ModelRelation
        {
            RelationType = relType,
            SourceId = src.ElementId,
            TargetId = dst.ElementId,
            Navigability = nav
        };

        var isSeq = IsSequenceMessage(relType);
        var isUseCase = Diagram?.DiagramType == "uml:UseCaseDiagram";
        var edge = new DiagramEdge
        {
            RelationId = rel.Id,
            SourceNodeId = src.Id,
            TargetNodeId = dst.Id,
            IsOrthogonal = !isSeq && !isUseCase
        };

        _edgeAnchorRatios[edge.Id] = (0.5, 0.5);

        if (isSeq)
        {
            var midX = (GetCenter(src).X + GetCenter(dst).X) / 2;
            edge.Waypoints.Add(new DiagramPoint(Snap(midX), Snap(worldPos.Y)));
        }

        CommandManager!.Execute(new AddRelationCommand(Project!, rel, Diagram!, edge));
        SelectEdge(edge);
        StatusChanged?.Invoke($"Linked with {tool.Label} (double-click arrow to edit)");
        ModelMutated?.Invoke();
    }

    private void CommitReconnectEdge(DiagramEdge edge, EdgeEndpointKind endpoint, DiagramNode targetNode)
    {
        if (Project is null || Diagram is null || CommandManager is null) return;
        var rel = Project.FindRelation(edge.RelationId);
        if (rel is null) return;

        var targetElem = Project.FindElement(targetNode.ElementId);
        if (targetElem is null) return;

        var oldSrcNodeId = edge.SourceNodeId;
        var oldDstNodeId = edge.TargetNodeId;
        var oldSrcElemId = rel.SourceId;
        var oldDstElemId = rel.TargetId;

        var newSrcNodeId = endpoint == EdgeEndpointKind.Source ? targetNode.Id : oldSrcNodeId;
        var newDstNodeId = endpoint == EdgeEndpointKind.Target ? targetNode.Id : oldDstNodeId;
        var newSrcElemId = endpoint == EdgeEndpointKind.Source ? targetElem.Id : oldSrcElemId;
        var newDstElemId = endpoint == EdgeEndpointKind.Target ? targetElem.Id : oldDstElemId;

        var newSrcElem = Project.FindElement(newSrcElemId);
        var newDstElem = Project.FindElement(newDstElemId);
        if (!ValidateRelationEndpoints(rel.RelationType, newSrcElem, newDstElem, out var reason))
        {
            SetEdgeAnchorRatio(edge.Id, endpoint, _origAnchorRatio);
            ReportInvalidRelation(reason);
            return;
        }

        var finalRatio = endpoint == EdgeEndpointKind.Source
            ? GetEdgeAnchorRatios(edge.Id).SrcRatio
            : GetEdgeAnchorRatios(edge.Id).DstRatio;

        if (newSrcNodeId == oldSrcNodeId && newDstNodeId == oldDstNodeId)
        {
            if (Math.Abs(finalRatio - _origAnchorRatio) > 0.001)
            {
                var prevR = _origAnchorRatio;
                CommandManager.Execute(new RelayCommand("Adjust Link Anchor",
                    () => SetEdgeAnchorRatio(edge.Id, endpoint, finalRatio),
                    () => SetEdgeAnchorRatio(edge.Id, endpoint, prevR)));
                ModelMutated?.Invoke();
            }
            return;
        }

        SetEdgeAnchorRatio(edge.Id, endpoint, 0.5);
        CommandManager.Execute(new RelayCommand("Reconnect Link",
            () =>
            {
                edge.SourceNodeId = newSrcNodeId;
                edge.TargetNodeId = newDstNodeId;
                rel.SourceId = newSrcElemId;
                rel.TargetId = newDstElemId;
            },
            () =>
            {
                edge.SourceNodeId = oldSrcNodeId;
                edge.TargetNodeId = oldDstNodeId;
                rel.SourceId = oldSrcElemId;
                rel.TargetId = oldDstElemId;
            }));

        StatusChanged?.Invoke($"Reconnected link to '{targetElem.Name}'");
        ModelMutated?.Invoke();
    }

    private sealed class RelayCommand(string description, Action executeAction, Action undoAction) : IModelCommand
    {
        public string Description => description;
        public void Execute() => executeAction();
        public void Undo() => undoAction();
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (Diagram is null) return;

        var screenPos = e.GetPosition(this);
        var worldPos = ScreenToWorld(screenPos);
        _hoverWorld = worldPos;

        if (_isPanning)
        {
            Diagram.PanX += screenPos.X - _lastPanScreen.X;
            Diagram.PanY += screenPos.Y - _lastPanScreen.Y;
            _lastPanScreen = screenPos;
            InvalidateVisual();
            ViewportChanged?.Invoke();
            return;
        }

        if (_reconnectingEdge is not null && _reconnectingEndpoint != EdgeEndpointKind.None)
        {
            _reconnectHoverNode = HitTestNode(worldPos);
            if (_reconnectHoverNode is not null)
            {
                var attachedNodeId = _reconnectingEndpoint == EdgeEndpointKind.Source
                    ? _reconnectingEdge.SourceNodeId
                    : _reconnectingEdge.TargetNodeId;
                if (_reconnectHoverNode.Id == attachedNodeId)
                {
                    var ratio = ComputeRatioForPointOnNode(_reconnectHoverNode, worldPos);
                    SetEdgeAnchorRatio(_reconnectingEdge.Id, _reconnectingEndpoint, ratio);
                }
            }
            Cursor = ReconnectCursor;
            InvalidateVisual();
            return;
        }

        if (_draggingBendpointEdge is not null && _draggingBendpointIndex >= 0 &&
            _draggingBendpointIndex < _draggingBendpointEdge.Waypoints.Count)
        {
            if (IsSingleHandleMessageEdge(_draggingBendpointEdge))
            {
                var src = Diagram.Nodes.FirstOrDefault(n => n.Id == _draggingBendpointEdge.SourceNodeId);
                var dst = Diagram.Nodes.FirstOrDefault(n => n.Id == _draggingBendpointEdge.TargetNodeId);
                var midX = src is not null && dst is not null
                    ? (GetCenter(src).X + GetCenter(dst).X) / 2.0
                    : _draggingBendpointEdge.Waypoints[_draggingBendpointIndex].X;
                _draggingBendpointEdge.Waypoints[_draggingBendpointIndex].X = Snap(midX);
                _draggingBendpointEdge.Waypoints[_draggingBendpointIndex].Y = Snap(worldPos.Y);
            }
            else
            {
                _draggingBendpointEdge.Waypoints[_draggingBendpointIndex].X = Snap(worldPos.X);
                _draggingBendpointEdge.Waypoints[_draggingBendpointIndex].Y = Snap(worldPos.Y);
            }
            InvalidateVisual();
            return;
        }

        if (_isMarqueeSelecting)
        {
            InvalidateVisual();
            return;
        }

        if (_isDraggingSelection)
        {
            var dx = worldPos.X - _dragStartWorld.X;
            var dy = worldPos.Y - _dragStartWorld.Y;
            var movingLifeline = _selectedNodes.Any(n =>
                Project?.FindElement(n.ElementId)?.ElementType is "uml:Lifeline" or "uml:Actor");

            var hasExecSpec = _dragOrigPositions.Keys.Any(n =>
                Project?.FindElement(n.ElementId)?.ElementType == "uml:ExecutionSpec");

            if (hasExecSpec && !movingLifeline)
            {
                _activeGuides.Clear();
                foreach (var (node, orig) in _dragOrigPositions)
                {
                    var elemType = Project?.FindElement(node.ElementId)?.ElementType;
                    if (elemType == "uml:ExecutionSpec")
                    {
                        var proposedX = orig.X + dx;
                        var proposedY = Snap(orig.Y + dy);
                        var lifeline = FindNearestLifeline(proposedX + node.Width / 2, 120);
                        if (lifeline is not null)
                        {
                            node.X = GetCenter(lifeline).X - node.Width / 2;
                            node.Y = Math.Max(proposedY, GetLifelineMinExecY(lifeline));
                        }
                        else
                        {
                            node.X = Snap(proposedX);
                            node.Y = proposedY;
                        }
                    }
                    else
                    {
                        node.X = Snap(orig.X + dx);
                        node.Y = Snap(orig.Y + dy);
                    }
                }
            }
            else
            {
                ApplySmartGuides(dx, dy);
            }

            foreach (var (wp, origWp) in _dragOrigWaypoints)
            {
                wp.X = Snap(origWp.X + dx);
                wp.Y = Snap(origWp.Y + dy);
            }

            InvalidateVisual();
            ViewportChanged?.Invoke();
            return;
        }

        if (_resizingNode is not null && _activeResizeHandle != ResizeHandle.None)
        {
            var dx = worldPos.X - _dragStartWorld.X;
            var dy = worldPos.Y - _dragStartWorld.Y;
            var elemType = Project?.FindElement(_resizingNode.ElementId)?.ElementType;
            var minW = elemType == "uml:ExecutionSpec" ? 10.0 : elemType == "uml:ForkJoin" ? 12.0 : 24.0;
            var minH = elemType == "uml:ForkJoin" ? 12.0 : 20.0;

            double x = _origNodeRect.X;
            double y = _origNodeRect.Y;
            double w = _origNodeRect.Width;
            double h = _origNodeRect.Height;

            if (_activeResizeHandle is ResizeHandle.Left or ResizeHandle.TopLeft or ResizeHandle.BottomLeft)
            {
                var newX = Math.Min(Snap(_origNodeRect.X + dx), _origNodeRect.Right - minW);
                w = _origNodeRect.Right - newX;
                x = newX;
            }
            else if (_activeResizeHandle is ResizeHandle.Right or ResizeHandle.TopRight or ResizeHandle.BottomRight)
            {
                w = Math.Max(minW, Snap(_origNodeRect.Width + dx));
            }

            if (_activeResizeHandle is ResizeHandle.Top or ResizeHandle.TopLeft or ResizeHandle.TopRight)
            {
                var newY = Math.Min(Snap(_origNodeRect.Y + dy), _origNodeRect.Bottom - minH);
                h = _origNodeRect.Bottom - newY;
                y = newY;
            }
            else if (_activeResizeHandle is ResizeHandle.Bottom or ResizeHandle.BottomLeft or ResizeHandle.BottomRight)
            {
                h = Math.Max(minH, Snap(_origNodeRect.Height + dy));
            }

            if (elemType is "uml:Lifeline" or "uml:Actor" && GetLifelineDestroyY(_resizingNode) is double lockY)
            {
                var minAllowedH = Math.Max(minH, lockY - y);
                h = Math.Max(minH, Math.Min(h, minAllowedH));
            }

            _resizingNode.X = x;
            _resizingNode.Y = y;
            _resizingNode.Width = w;
            _resizingNode.Height = h;
            InvalidateVisual();
            ViewportChanged?.Invoke();
            return;
        }

        if (_linkSourceNode is not null)
        {
            InvalidateVisual();
            return;
        }

        if (SelectedEdge is not null && ActiveTool is null &&
            (HitTestEdgeEndpoint(SelectedEdge, worldPos) != EdgeEndpointKind.None || HitTestShapeHandle(SelectedEdge, worldPos) >= 0))
        {
            Cursor = ReconnectCursor;
        }
        else if (SelectedNode is not null && ActiveTool is null)
        {
            var hoverHandle = HitTestResizeHandle(SelectedNode, worldPos);
            Cursor = GetCursorForHandle(hoverHandle);
        }
        else
        {
            Cursor = DefaultCursor;
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);

        if (_isPanning)
        {
            _isPanning = false;
            Cursor = DefaultCursor;
            e.Pointer.Capture(null);
            ViewportChanged?.Invoke();
        }

        if (_reconnectingEdge is not null && _reconnectingEndpoint != EdgeEndpointKind.None)
        {
            var targetNode = _reconnectHoverNode ?? HitTestNode(_hoverWorld);
            if (targetNode is not null)
                CommitReconnectEdge(_reconnectingEdge, _reconnectingEndpoint, targetNode);
            else
                SetEdgeAnchorRatio(_reconnectingEdge.Id, _reconnectingEndpoint, _origAnchorRatio);

            _reconnectingEdge = null;
            _reconnectingEndpoint = EdgeEndpointKind.None;
            _reconnectHoverNode = null;
            Cursor = DefaultCursor;
            e.Pointer.Capture(null);
        }

        if (_draggingBendpointEdge is not null && _origWaypoints is not null && CommandManager is not null)
        {
            var finalWps = _draggingBendpointEdge.Waypoints.Select(p => p.Clone()).ToList();
            _draggingBendpointEdge.Waypoints = _origWaypoints;
            CommandManager.Execute(new UpdateEdgeRoutingCommand(_draggingBendpointEdge, _draggingBendpointEdge.IsOrthogonal, finalWps));
            _draggingBendpointEdge = null;
            _draggingBendpointIndex = -1;
            _origWaypoints = null;
            Cursor = DefaultCursor;
            e.Pointer.Capture(null);
            ModelMutated?.Invoke();
        }

        if (_isMarqueeSelecting && Diagram is not null)
        {
            var marquee = NormalizeRect(_marqueeStartWorld, _hoverWorld);
            if (marquee.Width > 3 || marquee.Height > 3)
            {
                var hits = Diagram.Nodes
                    .Where(n => marquee.Intersects(new Rect(n.X, n.Y, n.Width, n.Height)))
                    .ToList();
                foreach (var h in hits)
                    _selectedNodes.Add(h);
                SelectedNode = _selectedNodes.LastOrDefault();
                SelectionChanged?.Invoke(SelectedNode, _selectedNodes);
            }
            _isMarqueeSelecting = false;
            e.Pointer.Capture(null);
        }

        if (_isDraggingSelection && CommandManager is not null && Project is not null)
        {
            _activeGuides.Clear();
            var moves = new List<IModelCommand>();
            foreach (var (node, orig) in _dragOrigPositions)
            {
                var finalX = node.X;
                var finalY = node.Y;
                if (Math.Abs(finalX - orig.X) > 0.5 || Math.Abs(finalY - orig.Y) > 0.5)
                {
                    node.X = orig.X;
                    node.Y = orig.Y;
                    moves.Add(new MoveNodeCommand(node, finalX, finalY));
                }

                var elem = Project.FindElement(node.ElementId);
                if (elem is not null)
                {
                    var center = new Point(finalX + node.Width / 2, finalY + node.Height / 2);
                    if (elem.ElementType is "uml:State" or "uml:InitialState" or "uml:FinalState" or "uml:ShallowHistory" or "uml:DeepHistory")
                        AttachToCompositeIfInside(elem, node, center);
                    else if (elem.ElementType is "uml:Action" or "uml:Decision" or "uml:ForkJoin"
                        or "uml:SendSignal" or "uml:AcceptEvent" or "uml:TimeEvent"
                        or "uml:ActivityInitial" or "uml:ActivityFinal" or "uml:FlowFinal")
                        AttachToPartitionIfInside(elem, node, center);
                }
            }

            if (moves.Count == 1)
            {
                CommandManager.Execute(moves[0]);
                ModelMutated?.Invoke();
            }
            else if (moves.Count > 1)
            {
                CommandManager.Execute(new CompositeCommand($"Move {moves.Count} Nodes", moves));
                ModelMutated?.Invoke();
            }

            _isDraggingSelection = false;
            _dragOrigPositions.Clear();
            _dragOrigWaypoints.Clear();
            e.Pointer.Capture(null);
        }

        if (_resizingNode is not null && CommandManager is not null)
        {
            var finalX = _resizingNode.X;
            var finalY = _resizingNode.Y;
            var finalW = _resizingNode.Width;
            var finalH = _resizingNode.Height;

            var posChanged = Math.Abs(finalX - _origNodeRect.X) > 0.5 || Math.Abs(finalY - _origNodeRect.Y) > 0.5;
            var sizeChanged = Math.Abs(finalW - _origNodeRect.Width) > 0.5 || Math.Abs(finalH - _origNodeRect.Height) > 0.5;

            if (posChanged || sizeChanged)
            {
                _resizingNode.X = _origNodeRect.X;
                _resizingNode.Y = _origNodeRect.Y;
                _resizingNode.Width = _origNodeRect.Width;
                _resizingNode.Height = _origNodeRect.Height;

                var cmds = new List<IModelCommand>();
                if (posChanged) cmds.Add(new MoveNodeCommand(_resizingNode, finalX, finalY));
                if (sizeChanged) cmds.Add(new ResizeNodeCommand(_resizingNode, finalW, finalH));

                CommandManager.Execute(cmds.Count == 1 ? cmds[0] : new CompositeCommand("Resize Node", cmds));
                ModelMutated?.Invoke();
            }

            _resizingNode = null;
            _activeResizeHandle = ResizeHandle.None;
            e.Pointer.Capture(null);
        }

        InvalidateVisual();
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _activeGuides.Clear();
        _reconnectingEdge = null;
        _reconnectingEndpoint = EdgeEndpointKind.None;
        _reconnectHoverNode = null;

        if (_draggingBendpointEdge is not null && _origWaypoints is not null)
        {
            _draggingBendpointEdge.Waypoints = _origWaypoints;
            _draggingBendpointEdge = null;
            _draggingBendpointIndex = -1;
            _origWaypoints = null;
        }

        if (_isDraggingSelection)
        {
            foreach (var (node, orig) in _dragOrigPositions)
            {
                node.X = orig.X;
                node.Y = orig.Y;
            }
            _isDraggingSelection = false;
            _dragOrigPositions.Clear();
            _dragOrigWaypoints.Clear();
        }

        if (_resizingNode is not null)
        {
            _resizingNode.X = _origNodeRect.X;
            _resizingNode.Y = _origNodeRect.Y;
            _resizingNode.Width = _origNodeRect.Width;
            _resizingNode.Height = _origNodeRect.Height;
            _resizingNode = null;
            _activeResizeHandle = ResizeHandle.None;
        }

        _isPanning = false;
        _isMarqueeSelecting = false;
        Cursor = DefaultCursor;
        InvalidateVisual();
        ViewportChanged?.Invoke();
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (Diagram is null) return;

        if (e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            var factor = e.Delta.Y > 0 ? 1.1 : 0.9;
            var nextZoom = Math.Clamp(Diagram.Zoom * factor, 0.25, 3.0);
            var pos = e.GetPosition(this);
            var before = ScreenToWorld(pos);
            Diagram.Zoom = nextZoom;
            Diagram.PanX = pos.X - before.X * Diagram.Zoom;
            Diagram.PanY = pos.Y - before.Y * Diagram.Zoom;
            StatusChanged?.Invoke($"Zoom: {Diagram.Zoom * 100:0}%");
        }
        else if (e.KeyModifiers.HasFlag(KeyModifiers.Shift))
        {
            Diagram.PanX += e.Delta.Y * 35;
        }
        else
        {
            Diagram.PanY += e.Delta.Y * 35;
            Diagram.PanX += e.Delta.X * 35;
        }

        InvalidateVisual();
        ViewportChanged?.Invoke();
    }

    private static bool IsContainerType(string? elementType) =>
        elementType is "uml:Partition" or "uml:HorizontalPartition" or "uml:SystemBoundary"
            or "uml:CombinedFragment" or "uml:CompositeState" or "uml:Package";

    private static (double W, double H, int Z) GetDefaultNodeLayout(string elementType, string diagramType) => elementType switch
    {
        "uml:InitialState" or "uml:FinalState" or "uml:ActivityInitial" or "uml:ActivityFinal"
            or "uml:FlowFinal" or "uml:Terminate" or "uml:ShallowHistory" or "uml:DeepHistory"
            or "uml:EntryPoint" or "uml:ExitPoint" => (34, 34, 2),
        "uml:Decision" => (54, 54, 1),
        "uml:ForkJoin" => (120, 12, 1),
        "uml:TimeEvent" => (38, 46, 1),
        "uml:SendSignal" or "uml:AcceptEvent" => (140, 48, 1),
        "uml:ObjectNode" or "uml:DataStore" => (130, 52, 1),
        "uml:Partition" => (440, 380, -10),
        "uml:HorizontalPartition" => (460, 360, -10),
        "uml:UseCase" => (150, 66, 1),
        "uml:SystemBoundary" => (320, 400, -10),
        "uml:Lifeline" => (130, 340, 0),
        "uml:ExecutionSpec" => (14, 70, 5),
        "uml:CombinedFragment" => (320, 160, -5),
        "uml:InteractionUse" => (220, 80, 2),
        "uml:Actor" when diagramType == "uml:SequenceDiagram" => (80, 340, 0),
        "uml:Actor" => (70, 110, 0),
        "uml:Action" => (140, 52, 1),
        "uml:State" => (140, 66, 1),
        "uml:CompositeState" => (260, 170, -5),
        "uml:Note" or "uml:Constraint" => (150, 64, 3),
        "uml:Package" => (220, 140, -5),
        _ => (170, 60, 0)
    };

    private Point ScreenToWorld(Point screen) =>
        new((screen.X - Diagram!.PanX) / Diagram.Zoom, (screen.Y - Diagram.PanY) / Diagram.Zoom);

    private int HitTestBendpoint(DiagramEdge edge, Point world)
    {
        var tol = 8 / Diagram!.Zoom;
        for (int i = 0; i < edge.Waypoints.Count; i++)
        {
            var dx = world.X - edge.Waypoints[i].X;
            var dy = world.Y - edge.Waypoints[i].Y;
            if (Math.Sqrt(dx * dx + dy * dy) <= tol)
                return i;
        }
        return -1;
    }

    private DiagramEdge? HitTestEdge(Point world, out int segmentIndex)
    {
        segmentIndex = 0;
        if (Diagram is null) return null;
        var tol = 8 / Diagram.Zoom;

        for (int i = Diagram.Edges.Count - 1; i >= 0; i--)
        {
            var edge = Diagram.Edges[i];
            var pts = GetEdgePoints(edge);
            for (int s = 0; s < pts.Count - 1; s++)
            {
                if (DistanceToSegment(world, pts[s], pts[s + 1]) <= tol)
                {
                    segmentIndex = s;
                    return edge;
                }
            }
        }
        return null;
    }

    private static double DistanceToSegment(Point p, Point a, Point b)
    {
        var dx = b.X - a.X;
        var dy = b.Y - a.Y;
        var lenSq = dx * dx + dy * dy;
        if (lenSq < 0.0001) return Math.Sqrt((p.X - a.X) * (p.X - a.X) + (p.Y - a.Y) * (p.Y - a.Y));
        var t = Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / lenSq, 0, 1);
        var proj = new Point(a.X + t * dx, a.Y + t * dy);
        return Math.Sqrt((p.X - proj.X) * (p.X - proj.X) + (p.Y - proj.Y) * (p.Y - proj.Y));
    }

    private DiagramNode? HitTestNode(Point world)
    {
        foreach (var n in Diagram!.Nodes
            .Select((node, index) => (node, index))
            .OrderByDescending(x => x.node.ZIndex)
            .ThenByDescending(x => x.index)
            .Select(x => x.node))
        {
            if (new Rect(n.X, n.Y, n.Width, n.Height).Contains(world))
                return n;
        }
        return null;
    }

    private double Snap(double v) => SnapToGrid ? Math.Round(v / GridSize) * GridSize : v;
    private static Point GetCenter(DiagramNode n) => new(n.X + n.Width / 2, n.Y + n.Height / 2);

    private static Rect NormalizeRect(Point a, Point b) =>
        new(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));

    private Point IntersectNode(DiagramNode node, Point toward)
    {
        var c = GetCenter(node);
        var dx = toward.X - c.X;
        var dy = toward.Y - c.Y;
        if (Math.Abs(dx) < 0.01 && Math.Abs(dy) < 0.01) return c;

        var elemType = Project?.FindElement(node.ElementId)?.ElementType;
        if (elemType == "uml:UseCase")
        {
            var rx = Math.Max(1, node.Width / 2);
            var ry = Math.Max(1, node.Height / 2);
            var norm = Math.Sqrt((dx * dx) / (rx * rx) + (dy * dy) / (ry * ry));
            if (norm > 0.0001)
                return new Point(c.X + dx / norm, c.Y + dy / norm);
        }

        var scaleX = Math.Abs(dx) > 0.01 ? (node.Width / 2) / Math.Abs(dx) : double.MaxValue;
        var scaleY = Math.Abs(dy) > 0.01 ? (node.Height / 2) / Math.Abs(dy) : double.MaxValue;
        var scale = Math.Min(scaleX, scaleY);
        return new Point(c.X + dx * scale, c.Y + dy * scale);
    }

    private static void DrawPolygon(DrawingContext ctx, IBrush fill, IPen pen, Point[] pts)
    {
        var g = new StreamGeometry();
        using (var gc = g.Open())
        {
            gc.BeginFigure(pts[0], true);
            for (int i = 1; i < pts.Length; i++)
                gc.LineTo(pts[i]);
            gc.EndFigure(true);
        }
        ctx.DrawGeometry(fill, pen, g);
    }

    private static void DrawActor(DrawingContext ctx, Rect r, IPen pen, IBrush textBrush, string name, double fontSize)
    {
        var cx = r.Center.X;
        var headR = Math.Min(11, r.Height * 0.14);
        var headY = r.Y + headR + 4;
        ctx.DrawEllipse(Brushes.White, pen, new Point(cx, headY), headR, headR);
        ctx.DrawLine(pen, new Point(cx, headY + headR), new Point(cx, r.Y + r.Height * 0.54));
        ctx.DrawLine(pen, new Point(cx - 16, r.Y + r.Height * 0.36), new Point(cx + 16, r.Y + r.Height * 0.36));
        ctx.DrawLine(pen, new Point(cx, r.Y + r.Height * 0.54), new Point(cx - 14, r.Y + r.Height * 0.74));
        ctx.DrawLine(pen, new Point(cx, r.Y + r.Height * 0.54), new Point(cx + 14, r.Y + r.Height * 0.74));
        DrawSingleLine(ctx, name, r.X, r.Y + r.Height * 0.78, r.Width, textBrush, fontSize, true, false, false, true);
    }

    private static void DrawOpenArrow(DrawingContext ctx, Point from, Point to, IPen pen)
    {
        var angle = Math.Atan2(to.Y - from.Y, to.X - from.X);
        const double len = 10;
        ctx.DrawLine(pen, to, new Point(to.X - len * Math.Cos(angle - 0.45), to.Y - len * Math.Sin(angle - 0.45)));
        ctx.DrawLine(pen, to, new Point(to.X - len * Math.Cos(angle + 0.45), to.Y - len * Math.Sin(angle + 0.45)));
    }

    private static void DrawTriangleHead(DrawingContext ctx, Point from, Point to, IBrush fill, IPen pen)
    {
        var angle = Math.Atan2(to.Y - from.Y, to.X - from.X);
        const double len = 13;
        DrawPolygon(ctx, fill, pen,
        [
            to,
            new(to.X - len * Math.Cos(angle - 0.42), to.Y - len * Math.Sin(angle - 0.42)),
            new(to.X - len * Math.Cos(angle + 0.42), to.Y - len * Math.Sin(angle + 0.42))
        ]);
    }

    private static void DrawDiamondHead(DrawingContext ctx, Point from, Point to, IBrush fill, IPen pen)
    {
        var angle = Math.Atan2(to.Y - from.Y, to.X - from.X);
        const double len = 10;
        DrawPolygon(ctx, fill, pen,
        [
            to,
            new(to.X - len * Math.Cos(angle - 0.45), to.Y - len * Math.Sin(angle - 0.45)),
            new(to.X - len * 1.8 * Math.Cos(angle), to.Y - len * 1.8 * Math.Sin(angle)),
            new(to.X - len * Math.Cos(angle + 0.45), to.Y - len * Math.Sin(angle + 0.45))
        ]);
    }

    private static FormattedText MakeText(string text, IBrush brush, double size, bool bold, bool italic) =>
        new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface("Inter", italic ? FontStyle.Italic : FontStyle.Normal, bold ? FontWeight.SemiBold : FontWeight.Normal),
            size, brush);

    private static void DrawSingleLine(
        DrawingContext ctx,
        string text,
        double x,
        double y,
        double maxWidth,
        IBrush brush,
        double size,
        bool bold,
        bool italic,
        bool underline,
        bool centered)
    {
        var ft = MakeText(text, brush, size, bold, italic);
        ft.MaxTextWidth = Math.Max(10, maxWidth);
        ft.MaxLineCount = 1;
        ft.Trimming = TextTrimming.CharacterEllipsis;
        var drawX = centered ? x + Math.Max(0, (maxWidth - ft.Width) / 2) : x;
        ctx.DrawText(ft, new Point(drawX, y));
        if (underline)
        {
            var lineY = y + ft.Height - 1;
            ctx.DrawLine(new Pen(brush, 1), new Point(drawX, lineY), new Point(drawX + Math.Min(ft.Width, maxWidth), lineY));
        }
    }

    private static void DrawCenteredText(DrawingContext ctx, string text, Rect rect, IBrush brush, double size, bool bold)
    {
        var ft = MakeText(text, brush, size, bold, false);
        ctx.DrawText(ft, new Point(rect.Center.X - ft.Width / 2, rect.Center.Y - ft.Height / 2));
    }

    private static void DrawLabelBelow(DrawingContext ctx, string text, Rect rect, IBrush brush, double size)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        var ft = MakeText(text, brush, size, false, false);
        ctx.DrawText(ft, new Point(rect.Center.X - ft.Width / 2, rect.Bottom + 4));
    }

    private static IBrush ParseBrush(string hex, string fallback) =>
        Color.TryParse(hex, out var c) ? new SolidColorBrush(c) : new SolidColorBrush(Color.Parse(fallback));
}