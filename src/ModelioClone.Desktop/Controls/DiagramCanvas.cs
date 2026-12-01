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

    private readonly record struct GuideLine(bool IsVertical, double Position, double From, double To);

    private static readonly Cursor DefaultCursor = new(StandardCursorType.Arrow);
    private static readonly Cursor PanCursor = new(StandardCursorType.SizeAll);
    private static readonly Cursor ResizeNsCursor = new(StandardCursorType.SizeNorthSouth);
    private static readonly Cursor ResizeWeCursor = new(StandardCursorType.SizeWestEast);
    private static readonly Cursor ResizeNwseCursor = new(StandardCursorType.TopLeftCorner);
    private static readonly Cursor ResizeNeswCursor = new(StandardCursorType.TopRightCorner);

    private readonly HashSet<DiagramNode> _selectedNodes = [];
    private readonly Dictionary<DiagramNode, Point> _dragOrigPositions = [];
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
    public event Action<PaletteItem?>? ActiveToolChanged;
    public event Action? ModelMutated;
    public event Action? ViewportChanged;
    public event Action<string>? StatusChanged;

    public DiagramCanvas()
    {
        ClipToBounds = true;
        Focusable = true;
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

    private void ApplySmartGuides(double dx, double dy)
    {
        _activeGuides.Clear();
        if (Diagram is null || _dragOrigPositions.Count == 0) return;

        var movingSet = _dragOrigPositions.Keys.ToHashSet();
        var others = Diagram.Nodes.Where(n => !movingSet.Contains(n)).ToList();
        if (others.Count == 0) return;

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
                    context.DrawLine(new Pen(stroke, 1.4, DashStyle.Dash), new Point(rect.Center.X, headRect.Bottom + 4), new Point(rect.Center.X, rect.Bottom));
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
                context.DrawLine(new Pen(stroke, 1.4, DashStyle.Dash), new Point(rect.Center.X, headerRect.Bottom), new Point(rect.Center.X, rect.Bottom));
                break;

            case "uml:ExecutionSpec":
                context.DrawRectangle(fill, pen, rect, 1, 1);
                break;

            case "uml:CombinedFragment" or "uml:InteractionUse":
                context.DrawRectangle(fill, pen, rect);
                var opLabel = type == "uml:InteractionUse" ? "ref" : (elem?.Name is { Length: > 0 } nm ? nm : "alt");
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
                if (type == "uml:InteractionUse" && !string.IsNullOrWhiteSpace(elem?.Name))
                    DrawCenteredText(context, elem.Name, rect, textBrush, node.Style.FontSize, false);
                else if (!string.IsNullOrWhiteSpace(elem?.Documentation))
                    DrawSingleLine(context, $"[{elem.Documentation}]", rect.X + tabW + 8, rect.Y + 4, rect.Width - tabW - 14, textBrush, 10.5, false, false, false, false);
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
                context.DrawRectangle(fill, pen, rect, 2, 2);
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
        var hasBody = !string.IsNullOrWhiteSpace(elem.Documentation);
        if (!hasBody && !forceHeader)
        {
            DrawCenteredText(ctx, elem.Name, rect, textBrush, fontSize, true);
            return;
        }

        var headerY = rect.Y + 6;
        DrawSingleLine(ctx, elem.Name, rect.X + 8, headerY, rect.Width - 16, textBrush, fontSize, true, false, false, true);
        var lineY = headerY + fontSize + 8;
        ctx.DrawLine(pen, new Point(rect.X, lineY), new Point(rect.Right, lineY));

        if (!hasBody) return;
        var y = lineY + 5;
        foreach (var line in elem.Documentation.Split('\n'))
        {
            if (y + 14 > rect.Bottom) break;
            DrawSingleLine(ctx, line.Trim(), rect.X + 8, y, rect.Width - 16, textBrush, 10.5, false, false, false, false);
            y += 14;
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

        if (src.Id == dst.Id)
        {
            if (IsSequenceMessage(relType))
            {
                var y = edge.Waypoints.Count > 0 ? edge.Waypoints[0].Y : src.Y + 110;
                var x = GetCenter(src).X;
                return [new(x, y), new(x + 42, y), new(x + 42, y + 26), new(x, y + 26)];
            }

            var rx = src.X + src.Width;
            var ty = src.Y + 14;
            return [new(rx, ty), new(rx + 32, ty), new(rx + 32, ty + 30), new(rx, ty + 30)];
        }

        if (IsSequenceMessage(relType))
        {
            var minY = Math.Max(src.Y, dst.Y) + 46;
            var maxY = Math.Min(src.Y + src.Height, dst.Y + dst.Height) - 10;
            var y = edge.Waypoints.Count > 0
                ? edge.Waypoints[0].Y
                : Math.Clamp((GetCenter(src).Y + GetCenter(dst).Y) / 2, minY, Math.Max(minY, maxY));
            return [new Point(GetCenter(src).X, y), new Point(GetCenter(dst).X, y)];
        }

        if (edge.Waypoints.Count > 0)
        {
            var pts = new List<Point>(edge.Waypoints.Count + 2);
            var firstWp = new Point(edge.Waypoints[0].X, edge.Waypoints[0].Y);
            var lastWp = new Point(edge.Waypoints[^1].X, edge.Waypoints[^1].Y);
            pts.Add(IntersectNode(src, firstWp));
            foreach (var wp in edge.Waypoints)
                pts.Add(new Point(wp.X, wp.Y));
            pts.Add(IntersectNode(dst, lastWp));
            return pts;
        }

        var c1 = GetCenter(src);
        var c2 = GetCenter(dst);

        if (!edge.IsOrthogonal)
            return [IntersectNode(src, c2), IntersectNode(dst, c1)];

        var dx = c2.X - c1.X;
        var dy = c2.Y - c1.Y;

        if (Math.Abs(dx) >= Math.Abs(dy))
        {
            var x1 = dx >= 0 ? src.X + src.Width : src.X;
            var x2 = dx >= 0 ? dst.X : dst.X + dst.Width;
            var midX = (x1 + x2) / 2;
            if (Math.Abs(c1.Y - c2.Y) < 4)
                return [new Point(x1, c1.Y), new Point(x2, c1.Y)];
            return [new Point(x1, c1.Y), new Point(midX, c1.Y), new Point(midX, c2.Y), new Point(x2, c2.Y)];
        }
        else
        {
            var y1 = dy >= 0 ? src.Y + src.Height : src.Y;
            var y2 = dy >= 0 ? dst.Y : dst.Y + dst.Height;
            var midY = (y1 + y2) / 2;
            if (Math.Abs(c1.X - c2.X) < 4)
                return [new Point(c1.X, y1), new Point(c1.X, y2)];
            return [new Point(c1.X, y1), new Point(c1.X, midY), new Point(c2.X, midY), new Point(c2.X, y2)];
        }
    }

    private void DrawEdge(DrawingContext context, DiagramEdge edge, bool isExport)
    {
        var pts = GetEdgePoints(edge);
        if (pts.Count < 2) return;

        var rel = Project!.FindRelation(edge.RelationId);
        var relType = rel?.RelationType ?? "uml:Association";
        var isSelected = !isExport && SelectedEdge == edge;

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
            var mid = new Point((pts[midIdx].X + pts[midIdx + 1].X) / 2, (pts[midIdx].Y + pts[midIdx + 1].Y) / 2 - 15);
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
            var r = 4.5 / Diagram!.Zoom;
            foreach (var wp in edge.Waypoints)
                context.DrawEllipse(Brushes.DodgerBlue, new Pen(Brushes.White, 1 / Diagram.Zoom), new Point(wp.X, wp.Y), r, r);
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

    private double GetLifelineMinExecY(DiagramNode lifeline)
    {
        var t = Project?.FindElement(lifeline.ElementId)?.ElementType;
        var headerH = t == "uml:Actor"
            ? Math.Min(82, lifeline.Height * 0.4)
            : Math.Min(36, lifeline.Height * 0.3);
        return lifeline.Y + headerH + 6;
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
                var ownerId = Diagram.OwnerElementId != Guid.Empty ? Diagram.OwnerElementId : Project.RootPackage.Id;

                if (targetType is "uml:Partition" or "uml:HorizontalPartition")
                {
                    CreatePartitionContainer(targetType, ownerId, worldPos);
                    return;
                }

                var defaultName = targetType switch
                {
                    "uml:CombinedFragment" => "alt",
                    "uml:InteractionUse" => "RefInteraction",
                    "uml:Constraint" => "constraint",
                    "uml:SystemBoundary" => "System",
                    _ => ActiveTool.Label.Replace(" ", string.Empty).Replace("/", string.Empty)
                };

                var newElem = new ModelElement
                {
                    Name = defaultName,
                    ElementType = targetType
                };
                var (w, h, z) = GetDefaultNodeLayout(targetType, Diagram.DiagramType);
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
                CreateLink(_linkSourceNode, hitNode, ActiveTool, worldPos);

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
                    StatusChanged?.Invoke("Link selected (double-click to edit, Ctrl+double-click for bendpoint)");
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
            var t = Project.FindElement(n.ElementId)?.ElementType;
            if (t is not ("uml:Lifeline" or "uml:Actor")) continue;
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
        var relType = tool.TargetType == "uml:DirectedAssociation" ? "uml:Association" : tool.TargetType;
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

        if (_draggingBendpointEdge is not null && _draggingBendpointIndex >= 0 &&
            _draggingBendpointIndex < _draggingBendpointEdge.Waypoints.Count)
        {
            _draggingBendpointEdge.Waypoints[_draggingBendpointIndex].X = Snap(worldPos.X);
            _draggingBendpointEdge.Waypoints[_draggingBendpointIndex].Y = Snap(worldPos.Y);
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
            var minH = elemType == "uml:ForkJoin" ? 8.0 : 20.0;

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

        if (SelectedNode is not null && ActiveTool is null)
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

        if (_draggingBendpointEdge is not null && _origWaypoints is not null && CommandManager is not null)
        {
            var finalWps = _draggingBendpointEdge.Waypoints.Select(p => p.Clone()).ToList();
            _draggingBendpointEdge.Waypoints = _origWaypoints;
            CommandManager.Execute(new UpdateEdgeRoutingCommand(_draggingBendpointEdge, _draggingBendpointEdge.IsOrthogonal, finalWps));
            _draggingBendpointEdge = null;
            _draggingBendpointIndex = -1;
            _origWaypoints = null;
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

        if (_isDraggingSelection && CommandManager is not null)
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