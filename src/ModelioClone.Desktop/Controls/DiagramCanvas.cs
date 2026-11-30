using System.Globalization;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using ModelioClone.Core.Commands;
using ModelioClone.Core.Diagrams;
using ModelioClone.Core.Model;
using ModelioClone.Core.Modules;
using ModelioClone.Core.Project;
using ModelioClone.Desktop.Export;

namespace ModelioClone.Desktop.Controls;

public enum AlignmentKind
{
    Left,
    CenterX,
    Right,
    Top,
    CenterY,
    Bottom,
    DistributeHorizontal,
    DistributeVertical
}

public sealed class DiagramCanvas : Control
{
    private readonly HashSet<DiagramNode> _selectedNodes = [];
    private readonly Dictionary<DiagramNode, Point> _dragOrigPositions = [];
    private bool _isDraggingSelection;
    private DiagramNode? _resizingNode;
    private DiagramNode? _linkSourceNode;
    private DiagramEdge? _draggingBendpointEdge;
    private int _draggingBendpointIndex = -1;
    private List<DiagramPoint>? _origWaypoints;
    private Point _dragStartWorld;
    private Size _origNodeSize;
    private Point _lastPanScreen;
    private bool _isPanning;
    private bool _isMarqueeSelecting;
    private Point _marqueeStartWorld;
    private Point _hoverWorld;

    public ProjectModel? Project { get; set; }
    public Diagram? Diagram { get; set; }
    public CommandManager? CommandManager { get; set; }
    public ModuleRegistry? Registry { get; set; }
    public PaletteItem? ActiveTool { get; set; }
    public bool SnapToGrid { get; set; } = true;
    public double GridSize { get; set; } = 10;

    public DiagramNode? SelectedNode { get; private set; }
    public DiagramEdge? SelectedEdge { get; private set; }
    public IReadOnlyCollection<DiagramNode> SelectedNodes => _selectedNodes;

    public event Action<DiagramNode?, IReadOnlyCollection<DiagramNode>>? SelectionChanged;
    public event Action<DiagramEdge?>? EdgeSelectionChanged;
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

    public void ExportToPng(string filePath, double scale = 2.0)
    {
        using var rtb = RenderDiagramBitmap(scale, out _);
        rtb.Save(filePath);
    }

    public void ExportToPdf(string filePath, double scale = 2.0)
    {
        using var rtb = RenderDiagramBitmap(scale, out var logicalSize);
        var w = rtb.PixelSize.Width;
        var h = rtb.PixelSize.Height;
        var stride = w * 4;
        var pixels = new byte[stride * h];
        var handle = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try
        {
            rtb.CopyPixels(new PixelRect(0, 0, w, h), handle.AddrOfPinnedObject(), pixels.Length, stride);
        }
        finally
        {
            handle.Free();
        }

        if (rtb.Format == PixelFormats.Bgra8888)
        {
            for (int i = 0; i < pixels.Length; i += 4)
                (pixels[i], pixels[i + 2]) = (pixels[i + 2], pixels[i]);
        }

        PdfImageWriter.SaveRgbaAsPdf(filePath, pixels, w, h, stride, logicalSize.Width, logicalSize.Height);
    }

    private RenderTargetBitmap RenderDiagramBitmap(double scale, out Size logicalSize)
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

        logicalSize = contentBounds.Size;
        var pxW = Math.Clamp((int)Math.Ceiling(contentBounds.Width * scale), 1, 8192);
        var pxH = Math.Clamp((int)Math.Ceiling(contentBounds.Height * scale), 1, 8192);
        var rtb = new RenderTargetBitmap(new PixelSize(pxW, pxH), new Vector(96 * scale, 96 * scale));

        using var ctx = rtb.CreateDrawingContext();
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

        return rtb;
    }

    public void AlignSelected(AlignmentKind kind)
    {
        if (CommandManager is null || _selectedNodes.Count < 2)
            return;

        var nodes = _selectedNodes.ToList();
        var moves = new List<IModelCommand>();

        switch (kind)
        {
            case AlignmentKind.Left:
                var left = nodes.Min(n => n.X);
                moves.AddRange(nodes.Select(n => new MoveNodeCommand(n, left, n.Y)));
                break;
            case AlignmentKind.CenterX:
                var avgCx = nodes.Average(n => n.X + n.Width / 2);
                moves.AddRange(nodes.Select(n => new MoveNodeCommand(n, Snap(avgCx - n.Width / 2), n.Y)));
                break;
            case AlignmentKind.Right:
                var right = nodes.Max(n => n.X + n.Width);
                moves.AddRange(nodes.Select(n => new MoveNodeCommand(n, right - n.Width, n.Y)));
                break;
            case AlignmentKind.Top:
                var top = nodes.Min(n => n.Y);
                moves.AddRange(nodes.Select(n => new MoveNodeCommand(n, n.X, top)));
                break;
            case AlignmentKind.CenterY:
                var avgCy = nodes.Average(n => n.Y + n.Height / 2);
                moves.AddRange(nodes.Select(n => new MoveNodeCommand(n, n.X, Snap(avgCy - n.Height / 2))));
                break;
            case AlignmentKind.Bottom:
                var bottom = nodes.Max(n => n.Y + n.Height);
                moves.AddRange(nodes.Select(n => new MoveNodeCommand(n, n.X, bottom - n.Height)));
                break;
            case AlignmentKind.DistributeHorizontal when nodes.Count >= 3:
                var orderedX = nodes.OrderBy(n => n.X).ToList();
                var totalSpanX = (orderedX[^1].X + orderedX[^1].Width) - orderedX[0].X;
                var totalWidth = orderedX.Sum(n => n.Width);
                var gapX = (totalSpanX - totalWidth) / (orderedX.Count - 1);
                var curX = orderedX[0].X;
                foreach (var n in orderedX)
                {
                    moves.Add(new MoveNodeCommand(n, Snap(curX), n.Y));
                    curX += n.Width + gapX;
                }
                break;
            case AlignmentKind.DistributeVertical when nodes.Count >= 3:
                var orderedY = nodes.OrderBy(n => n.Y).ToList();
                var totalSpanY = (orderedY[^1].Y + orderedY[^1].Height) - orderedY[0].Y;
                var totalHeight = orderedY.Sum(n => n.Height);
                var gapY = (totalSpanY - totalHeight) / (orderedY.Count - 1);
                var curY = orderedY[0].Y;
                foreach (var n in orderedY)
                {
                    moves.Add(new MoveNodeCommand(n, n.X, Snap(curY)));
                    curY += n.Height + gapY;
                }
                break;
        }

        if (moves.Count > 0)
        {
            CommandManager.Execute(new CompositeCommand($"Align ({kind})", moves));
            StatusChanged?.Invoke($"Aligned {nodes.Count} nodes ({kind})");
            InvalidateVisual();
        }
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        context.FillRectangle(Brushes.White, new Rect(Bounds.Size));

        if (Project is null || Diagram is null)
            return;

        DrawGrid(context);

        using (context.PushTransform(Matrix.CreateTranslation(Diagram.PanX, Diagram.PanY)))
        using (context.PushTransform(Matrix.CreateScale(Diagram.Zoom, Diagram.Zoom)))
        {
            foreach (var node in Diagram.Nodes.OrderBy(n => n.ZIndex))
                DrawNode(context, node, isExport: false);

            foreach (var edge in Diagram.Edges)
                DrawEdge(context, edge, isExport: false);

            if (_linkSourceNode is not null)
            {
                var srcCenter = GetCenter(_linkSourceNode);
                var previewPen = new Pen(Brushes.DodgerBlue, 1.5, DashStyle.Dash);
                context.DrawLine(previewPen, srcCenter, _hoverWorld);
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

    private void DrawGrid(DrawingContext context)
    {
        if (Diagram is null) return;
        double step = 20 * Diagram.Zoom;
        if (step < 8) return;

        var pen = new Pen(new SolidColorBrush(Color.Parse("#FFF1F5F9")), 1);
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
        var fill = ParseBrush(node.Style.FillColor, "#FFFFF6D6");
        var stroke = ParseBrush(node.Style.StrokeColor, "#FF3A4F6A");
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
                    var dashedPen = new Pen(stroke, 1.5, DashStyle.Dash);
                    context.DrawLine(dashedPen, new Point(rect.Center.X, headRect.Bottom + 4), new Point(rect.Center.X, rect.Bottom));
                }
                else
                {
                    DrawActor(context, rect, pen, textBrush, elem?.Name ?? "Actor", node.Style.FontSize);
                }
                break;

            case "uml:Lifeline":
                var headerH = Math.Min(38, rect.Height * 0.3);
                var headerRect = new Rect(rect.X, rect.Y, rect.Width, headerH);
                context.DrawRectangle(fill, pen, headerRect, 2, 2);
                DrawCenteredText(context, elem?.Name ?? "Lifeline", headerRect, textBrush, node.Style.FontSize, true);
                context.DrawLine(new Pen(stroke, 1.5, DashStyle.Dash), new Point(rect.Center.X, headerRect.Bottom), new Point(rect.Center.X, rect.Bottom));
                break;

            case "uml:InitialState" or "uml:ActivityInitial":
                var rInit = Math.Min(rect.Width, rect.Height) / 2 - 4;
                context.DrawEllipse(stroke, pen, rect.Center, rInit, rInit);
                break;

            case "uml:FinalState" or "uml:ActivityFinal":
                var rOut = Math.Min(rect.Width, rect.Height) / 2 - 2;
                context.DrawEllipse(Brushes.White, new Pen(stroke, 2.2), rect.Center, rOut, rOut);
                context.DrawEllipse(stroke, null, rect.Center, rOut * 0.55, rOut * 0.55);
                DrawLabelBelow(context, elem?.Name ?? string.Empty, rect, textBrush, 11);
                break;

            case "uml:Decision":
                DrawDiamond(context, rect, fill, pen);
                DrawLabelBelow(context, elem?.Name ?? string.Empty, rect, textBrush, 11);
                break;

            case "uml:ForkJoin":
                context.DrawRectangle(fill, pen, rect, 2, 2);
                break;

            case "uml:Action":
                context.DrawRectangle(fill, pen, rect, 16, 16);
                DrawCenteredText(context, elem?.Name ?? "Action", rect, textBrush, node.Style.FontSize, true);
                break;

            case "uml:State":
                context.DrawRectangle(fill, pen, rect, 12, 12);
                DrawStateContent(context, elem, rect, pen, textBrush, node.Style.FontSize);
                break;

            case "uml:Note":
                DrawNote(context, rect, fill, pen, textBrush, elem?.Documentation is { Length: > 0 } d ? d : elem?.Name ?? "Note", node.Style.FontSize);
                break;

            case "uml:Package":
                var tab = new Rect(rect.X, rect.Y, Math.Min(70, rect.Width * 0.45), 18);
                var body = new Rect(rect.X, rect.Y + 18, rect.Width, Math.Max(20, rect.Height - 18));
                context.DrawRectangle(fill, pen, tab);
                context.DrawRectangle(fill, pen, body);
                DrawCenteredText(context, elem?.Name ?? "Package", body, textBrush, node.Style.FontSize, true);
                break;

            default:
                context.DrawRectangle(fill, pen, rect, 3, 3);
                DrawClassifierContent(context, node, elem, rect, pen, textBrush);
                break;
        }

        if (!isExport && _selectedNodes.Contains(node))
        {
            var isPrimary = SelectedNode == node;
            var selPen = new Pen(isPrimary ? Brushes.DodgerBlue : Brushes.SteelBlue, 1.5, DashStyle.Dash);
            context.DrawRectangle(null, selPen, rect.Inflate(3));
            if (isPrimary)
            {
                var hs = 8 / Diagram!.Zoom;
                var handle = new Rect(rect.Right - hs / 2, rect.Bottom - hs / 2, hs, hs);
                context.DrawRectangle(Brushes.DodgerBlue, new Pen(Brushes.White, 1 / Diagram.Zoom), handle);
            }
        }
    }

    private static void DrawStateContent(DrawingContext ctx, ModelElement? elem, Rect rect, IPen pen, IBrush textBrush, double fontSize)
    {
        if (elem is null) return;
        var hasBody = !string.IsNullOrWhiteSpace(elem.Documentation);
        if (!hasBody)
        {
            DrawCenteredText(ctx, elem.Name, rect, textBrush, fontSize, true);
            return;
        }

        var headerY = rect.Y + 6;
        DrawSingleLine(ctx, elem.Name, rect.X + 8, headerY, rect.Width - 16, textBrush, fontSize, true, false, false, true);
        var lineY = headerY + fontSize + 8;
        ctx.DrawLine(pen, new Point(rect.X, lineY), new Point(rect.Right, lineY));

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
        var g = new StreamGeometry();
        using (var gc = g.Open())
        {
            gc.BeginFigure(new Point(r.Left, r.Top), true);
            gc.LineTo(new Point(r.Right - fold, r.Top));
            gc.LineTo(new Point(r.Right, r.Top + fold));
            gc.LineTo(new Point(r.Right, r.Bottom));
            gc.LineTo(new Point(r.Left, r.Bottom));
            gc.EndFigure(true);
        }
        ctx.DrawGeometry(fill, pen, g);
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
                _ => string.Empty
            };

        if (!string.IsNullOrEmpty(headerStereo))
        {
            DrawSingleLine(context, headerStereo, rect.X + 6, y, rect.Width - 12, textBrush, 10, false, false, false, true);
            y += 14;
        }

        DrawSingleLine(context, elem.Name, rect.X + 6, y, rect.Width - 12, textBrush, node.Style.FontSize, true, elem.IsAbstract, false, true);
        y += node.Style.FontSize + 8;

        bool isClassifier = elem.ElementType is "uml:Class" or "uml:Interface" or "uml:Enum";
        if (!isClassifier) return;

        if (node.Style.ShowAttributes && y < rect.Bottom - 10)
        {
            context.DrawLine(pen, new Point(rect.X, y), new Point(rect.Right, y));
            y += 4;
            foreach (var attr in elem.Attributes)
            {
                if (y + 15 > rect.Bottom) break;
                DrawSingleLine(context, attr.FormatSignature(), rect.X + 6, y, rect.Width - 12, textBrush, 11, false, false, attr.IsStatic, false);
                y += 15;
            }
            if (elem.Attributes.Count == 0) y += 8;
        }

        if (node.Style.ShowOperations && y < rect.Bottom - 10)
        {
            context.DrawLine(pen, new Point(rect.X, y), new Point(rect.Right, y));
            y += 4;
            foreach (var op in elem.Operations)
            {
                if (y + 15 > rect.Bottom) break;
                DrawSingleLine(context, op.FormatSignature(), rect.X + 6, y, rect.Width - 12, textBrush, 11, false, op.IsAbstract, op.IsStatic, false);
                y += 15;
            }
        }
    }

    private static bool IsSequenceMessage(string relType) =>
        relType is "uml:Message" or "uml:AsyncMessage" or "uml:ReturnMessage";

    private List<Point> GetEdgePoints(DiagramEdge edge)
    {
        var src = Diagram?.Nodes.FirstOrDefault(n => n.Id == edge.SourceNodeId);
        var dst = Diagram?.Nodes.FirstOrDefault(n => n.Id == edge.TargetNodeId);
        if (src is null || dst is null) return [];

        var rel = Project?.FindRelation(edge.RelationId);
        var relType = rel?.RelationType ?? "uml:Association";

        if (IsSequenceMessage(relType))
        {
            var minY = Math.Max(src.Y, dst.Y) + 50;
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
            pts.Add(IntersectRect(src, firstWp));
            foreach (var wp in edge.Waypoints)
                pts.Add(new Point(wp.X, wp.Y));
            pts.Add(IntersectRect(dst, lastWp));
            return pts;
        }

        var c1 = GetCenter(src);
        var c2 = GetCenter(dst);

        if (!edge.IsOrthogonal)
            return [IntersectRect(src, c2), IntersectRect(dst, c1)];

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
            "uml:Realization" or "uml:Dependency" or "uml:ReturnMessage";

        var stroke = isSelected ? Brushes.DodgerBlue : ParseBrush(edge.Style.StrokeColor, "#FF2F3E4E");
        var pen = new Pen(stroke, isSelected ? 2.2 : 1.5, dashed ? DashStyle.Dash : null);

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
        else if (relType == "uml:Message")
        {
            DrawTriangleHead(context, dstFrom, dstTo, stroke, pen);
        }
        else
        {
            DrawOpenArrow(context, dstFrom, dstTo, pen);
        }

        var centerLabel = !string.IsNullOrWhiteSpace(rel?.Stereotype)
            ? $"«{rel.Stereotype}» {rel.Name}".Trim()
            : rel?.Name ?? string.Empty;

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
        var basePos = new Point(anchor.X + ux * 20, anchor.Y + uy * 20);
        var nx = -uy;
        var ny = ux;

        if (hasMult)
        {
            var ft = MakeText(multiplicity, Brushes.Black, 10.5, false, false);
            var pos = new Point(basePos.X + nx * 12 - ft.Width / 2, basePos.Y + ny * 12 - ft.Height / 2);
            ctx.DrawText(ft, pos);
        }

        if (hasRole)
        {
            var roleText = $"{ModelAttribute.FormatVisibility(vis)} {role}";
            var ft = MakeText(roleText, Brushes.Black, 10.5, false, false);
            var pos = new Point(basePos.X - nx * 14 - ft.Width / 2, basePos.Y - ny * 14 - ft.Height / 2);
            ctx.DrawText(ft, pos);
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

        if (props.IsMiddleButtonPressed || (props.IsLeftButtonPressed && mods.HasFlag(KeyModifiers.Alt)))
        {
            _isPanning = true;
            _lastPanScreen = screenPos;
            e.Pointer.Capture(this);
            return;
        }

        if (props.IsRightButtonPressed)
        {
            var rightHit = HitTestNode(worldPos);
            if (rightHit is not null)
            {
                if (!_selectedNodes.Contains(rightHit))
                    SetSelection([rightHit]);
                return;
            }

            var rightEdge = HitTestEdge(worldPos, out _);
            if (rightEdge is not null)
                SelectEdge(rightEdge);
            else
                ClearSelection();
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

        if (SelectedNode is not null && ActiveTool is null && IsOnResizeHandle(SelectedNode, worldPos))
        {
            _resizingNode = SelectedNode;
            _origNodeSize = new Size(SelectedNode.Width, SelectedNode.Height);
            _dragStartWorld = worldPos;
            e.Pointer.Capture(this);
            return;
        }

        var hitNode = HitTestNode(worldPos);

        if (ActiveTool is not null && !ActiveTool.IsRelation && hitNode is null)
        {
            var newElem = new ModelElement
            {
                Name = ActiveTool.Label.Replace(" ", string.Empty),
                ElementType = ActiveTool.TargetType
            };
            var (w, h) = GetDefaultNodeSize(ActiveTool.TargetType, Diagram.DiagramType);
            var newNode = new DiagramNode
            {
                ElementId = newElem.Id,
                X = Snap(worldPos.X),
                Y = Snap(worldPos.Y),
                Width = w,
                Height = h,
                Style = Registry.GetDefaultStyle(newElem.ElementType)
            };

            var ownerId = Diagram.OwnerElementId != Guid.Empty ? Diagram.OwnerElementId : Project.RootPackage.Id;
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

        if (ActiveTool is not null && ActiveTool.IsRelation && hitNode is not null)
        {
            if (_linkSourceNode is null)
            {
                _linkSourceNode = hitNode;
                _hoverWorld = worldPos;
                StatusChanged?.Invoke($"Select target node for {ActiveTool.Label}...");
                InvalidateVisual();
                return;
            }

            if (_linkSourceNode != hitNode)
            {
                var rel = new ModelRelation
                {
                    RelationType = ActiveTool.TargetType,
                    SourceId = _linkSourceNode.ElementId,
                    TargetId = hitNode.ElementId,
                    Navigability = ActiveTool.TargetType == "uml:Association"
                        ? NavigabilityKind.None
                        : NavigabilityKind.SourceToTarget
                };

                var isSeq = IsSequenceMessage(ActiveTool.TargetType);
                var edge = new DiagramEdge
                {
                    RelationId = rel.Id,
                    SourceNodeId = _linkSourceNode.Id,
                    TargetNodeId = hitNode.Id,
                    IsOrthogonal = !isSeq
                };

                if (isSeq)
                {
                    var midX = (GetCenter(_linkSourceNode).X + GetCenter(hitNode).X) / 2;
                    edge.Waypoints.Add(new DiagramPoint(Snap(midX), Snap(worldPos.Y)));
                }

                CommandManager.Execute(new AddRelationCommand(Project, rel, Diagram, edge));
                SelectEdge(edge);
                StatusChanged?.Invoke($"Linked with {ActiveTool.Label}");
                ModelMutated?.Invoke();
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
                    var newList = hitEdge.Waypoints.Select(p => p.Clone()).ToList();
                    var insertAt = newList.Count == 0 ? 0 : Math.Clamp(segIdx, 0, newList.Count);
                    newList.Insert(insertAt, new DiagramPoint(Snap(worldPos.X), Snap(worldPos.Y)));
                    CommandManager.Execute(new UpdateEdgeRoutingCommand(hitEdge, hitEdge.IsOrthogonal, newList));
                    StatusChanged?.Invoke("Added bendpoint (drag blue dot to reshape)");
                }
                else
                {
                    StatusChanged?.Invoke("Link selected (double-click to add bendpoint)");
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

        _isDraggingSelection = _selectedNodes.Count > 0;
        _dragStartWorld = worldPos;
        e.Pointer.Capture(this);
        InvalidateVisual();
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
            foreach (var (node, orig) in _dragOrigPositions)
            {
                node.X = Snap(orig.X + dx);
                node.Y = Snap(orig.Y + dy);
            }
            InvalidateVisual();
            ViewportChanged?.Invoke();
        }
        else if (_resizingNode is not null)
        {
            var dx = worldPos.X - _dragStartWorld.X;
            var dy = worldPos.Y - _dragStartWorld.Y;
            _resizingNode.Width = Math.Max(20, Snap(_origNodeSize.Width + dx));
            _resizingNode.Height = Math.Max(10, Snap(_origNodeSize.Height + dy));
            InvalidateVisual();
            ViewportChanged?.Invoke();
        }
        else if (_linkSourceNode is not null)
        {
            InvalidateVisual();
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);

        if (_isPanning)
        {
            _isPanning = false;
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
            var finalW = _resizingNode.Width;
            var finalH = _resizingNode.Height;
            if (Math.Abs(finalW - _origNodeSize.Width) > 0.5 || Math.Abs(finalH - _origNodeSize.Height) > 0.5)
            {
                _resizingNode.Width = _origNodeSize.Width;
                _resizingNode.Height = _origNodeSize.Height;
                CommandManager.Execute(new ResizeNodeCommand(_resizingNode, finalW, finalH));
                ModelMutated?.Invoke();
            }
            _resizingNode = null;
            e.Pointer.Capture(null);
        }

        InvalidateVisual();
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);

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
            _resizingNode.Width = _origNodeSize.Width;
            _resizingNode.Height = _origNodeSize.Height;
            _resizingNode = null;
        }

        _isPanning = false;
        _isMarqueeSelecting = false;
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

    private static (double W, double H) GetDefaultNodeSize(string elementType, string diagramType) => elementType switch
    {
        "uml:InitialState" or "uml:FinalState" or "uml:ActivityInitial" or "uml:ActivityFinal" => (38, 38),
        "uml:Decision" => (60, 60),
        "uml:ForkJoin" => (120, 12),
        "uml:Lifeline" => (140, 340),
        "uml:Actor" when diagramType == "uml:SequenceDiagram" => (80, 340),
        "uml:Actor" => (70, 110),
        "uml:Action" => (150, 56),
        "uml:State" => (150, 72),
        "uml:Note" => (150, 70),
        _ => (180, 100)
    };

    private Point ScreenToWorld(Point screen) =>
        new((screen.X - Diagram!.PanX) / Diagram.Zoom, (screen.Y - Diagram.PanY) / Diagram.Zoom);

    private bool IsOnResizeHandle(DiagramNode node, Point world)
    {
        var pad = 10 / Diagram!.Zoom;
        var handle = new Rect(node.X + node.Width - pad, node.Y + node.Height - pad, pad * 2, pad * 2);
        return handle.Contains(world);
    }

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
        if (lenSq < 0.0001) return double.Hypot(p.X - a.X, p.Y - a.Y);
        var t = Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / lenSq, 0, 1);
        var proj = new Point(a.X + t * dx, a.Y + t * dy);
        return double.Hypot(p.X - proj.X, p.Y - proj.Y);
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

    private static Point IntersectRect(DiagramNode node, Point toward)
    {
        var c = GetCenter(node);
        var dx = toward.X - c.X;
        var dy = toward.Y - c.Y;
        if (Math.Abs(dx) < 0.01 && Math.Abs(dy) < 0.01) return c;

        var scaleX = Math.Abs(dx) > 0.01 ? (node.Width / 2) / Math.Abs(dx) : double.MaxValue;
        var scaleY = Math.Abs(dy) > 0.01 ? (node.Height / 2) / Math.Abs(dy) : double.MaxValue;
        var scale = Math.Min(scaleX, scaleY);
        return new Point(c.X + dx * scale, c.Y + dy * scale);
    }

    private static void DrawDiamond(DrawingContext ctx, Rect r, IBrush fill, IPen pen)
    {
        var g = new StreamGeometry();
        using (var gc = g.Open())
        {
            gc.BeginFigure(new Point(r.Center.X, r.Top), true);
            gc.LineTo(new Point(r.Right, r.Center.Y));
            gc.LineTo(new Point(r.Center.X, r.Bottom));
            gc.LineTo(new Point(r.Left, r.Center.Y));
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
        var p1 = new Point(to.X - len * Math.Cos(angle - 0.45), to.Y - len * Math.Sin(angle - 0.45));
        var p2 = new Point(to.X - len * Math.Cos(angle + 0.45), to.Y - len * Math.Sin(angle + 0.45));
        ctx.DrawLine(pen, to, p1);
        ctx.DrawLine(pen, to, p2);
    }

    private static void DrawTriangleHead(DrawingContext ctx, Point from, Point to, IBrush fill, IPen pen)
    {
        var angle = Math.Atan2(to.Y - from.Y, to.X - from.X);
        const double len = 13;
        var p1 = new Point(to.X - len * Math.Cos(angle - 0.42), to.Y - len * Math.Sin(angle - 0.42));
        var p2 = new Point(to.X - len * Math.Cos(angle + 0.42), to.Y - len * Math.Sin(angle + 0.42));
        var g = new StreamGeometry();
        using (var gc = g.Open())
        {
            gc.BeginFigure(to, true);
            gc.LineTo(p1);
            gc.LineTo(p2);
            gc.EndFigure(true);
        }
        ctx.DrawGeometry(fill, pen, g);
    }

    private static void DrawDiamondHead(DrawingContext ctx, Point from, Point to, IBrush fill, IPen pen)
    {
        var angle = Math.Atan2(to.Y - from.Y, to.X - from.X);
        const double len = 10;
        var p1 = new Point(to.X - len * Math.Cos(angle - 0.45), to.Y - len * Math.Sin(angle - 0.45));
        var p2 = new Point(to.X - len * 1.8 * Math.Cos(angle), to.Y - len * 1.8 * Math.Sin(angle));
        var p3 = new Point(to.X - len * Math.Cos(angle + 0.45), to.Y - len * Math.Sin(angle + 0.45));
        var g = new StreamGeometry();
        using (var gc = g.Open())
        {
            gc.BeginFigure(to, true);
            gc.LineTo(p1);
            gc.LineTo(p2);
            gc.LineTo(p3);
            gc.EndFigure(true);
        }
        ctx.DrawGeometry(fill, pen, g);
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