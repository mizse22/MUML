using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using ModelioClone.Core.Commands;
using ModelioClone.Core.Diagrams;
using ModelioClone.Core.Model;
using ModelioClone.Core.Modules;
using ModelioClone.Core.Project;

namespace ModelioClone.Desktop.Controls;

public sealed class DiagramCanvas : Control
{
    private DiagramNode? _draggingNode;
    private DiagramNode? _resizingNode;
    private DiagramNode? _linkSourceNode;
    private Point _dragStartWorld;
    private Point _origNodePos;
    private Size _origNodeSize;
    private Point _lastPanScreen;
    private bool _isPanning;
    private Point _hoverWorld;

    public ProjectModel? Project { get; set; }
    public Diagram? Diagram { get; set; }
    public CommandManager? CommandManager { get; set; }
    public ModuleRegistry? Registry { get; set; }
    public PaletteItem? ActiveTool { get; set; }
    public DiagramNode? SelectedNode { get; set; }

    public event Action<DiagramNode?>? SelectionChanged;
    public event Action? ModelMutated;
    public event Action<string>? StatusChanged;

    public DiagramCanvas()
    {
        ClipToBounds = true;
        Focusable = true;
    }

    public void SelectByElementId(Guid elementId)
    {
        SelectedNode = Diagram?.Nodes.FirstOrDefault(n => n.ElementId == elementId);
        SelectionChanged?.Invoke(SelectedNode);
        InvalidateVisual();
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
            foreach (var edge in Diagram.Edges)
                DrawEdge(context, edge);

            if (_linkSourceNode is not null)
            {
                var srcCenter = GetCenter(_linkSourceNode);
                var previewPen = new Pen(Brushes.DodgerBlue, 1.5, DashStyle.Dash);
                context.DrawLine(previewPen, srcCenter, _hoverWorld);
            }

            foreach (var node in Diagram.Nodes.OrderBy(n => n.ZIndex))
                DrawNode(context, node);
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

    private void DrawNode(DrawingContext context, DiagramNode node)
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
            case "uml:UseCase":
                context.DrawEllipse(fill, pen, rect.Center, rect.Width / 2, rect.Height / 2);
                DrawCenteredText(context, elem?.Name ?? "UseCase", rect, textBrush, node.Style.FontSize, true);
                break;

            case "uml:Actor":
                DrawActor(context, rect, pen, textBrush, elem?.Name ?? "Actor", node.Style.FontSize);
                break;

            case "uml:InitialState":
                context.DrawEllipse(stroke, pen, rect.Center, Math.Min(rect.Width, rect.Height) / 2 - 4, Math.Min(rect.Width, rect.Height) / 2 - 4);
                break;

            case "uml:FinalState" or "bpmn:EndEvent":
                var rOut = Math.Min(rect.Width, rect.Height) / 2 - 2;
                context.DrawEllipse(fill, new Pen(stroke, 2.5), rect.Center, rOut, rOut);
                if (type == "uml:FinalState")
                    context.DrawEllipse(stroke, null, rect.Center, rOut * 0.55, rOut * 0.55);
                DrawLabelBelow(context, elem?.Name ?? string.Empty, rect, textBrush, 11);
                break;

            case "bpmn:StartEvent":
                var rStart = Math.Min(rect.Width, rect.Height) / 2 - 2;
                context.DrawEllipse(fill, pen, rect.Center, rStart, rStart);
                DrawLabelBelow(context, elem?.Name ?? string.Empty, rect, textBrush, 11);
                break;

            case "uml:Decision" or "bpmn:ExclusiveGateway" or "bpmn:ParallelGateway":
                DrawDiamond(context, rect, fill, pen);
                var glyph = type == "bpmn:ExclusiveGateway" ? "✕" : type == "bpmn:ParallelGateway" ? "+" : string.Empty;
                if (!string.IsNullOrEmpty(glyph))
                    DrawCenteredText(context, glyph, rect, stroke, 18, true);
                DrawLabelBelow(context, elem?.Name ?? string.Empty, rect, textBrush, 11);
                break;

            case "uml:Package":
                var tab = new Rect(rect.X, rect.Y, Math.Min(70, rect.Width * 0.45), 18);
                var body = new Rect(rect.X, rect.Y + 18, rect.Width, Math.Max(20, rect.Height - 18));
                context.DrawRectangle(fill, pen, tab);
                context.DrawRectangle(fill, pen, body);
                DrawCenteredText(context, elem?.Name ?? "Package", body, textBrush, node.Style.FontSize, true);
                break;

            default:
                double radius = type.StartsWith("bpmn:") || type == "uml:State" ? 10 : 3;
                context.DrawRectangle(fill, pen, rect, radius, radius);
                DrawStructuredBoxContent(context, node, elem, rect, pen, textBrush);
                break;
        }

        if (SelectedNode == node)
        {
            var selPen = new Pen(Brushes.DodgerBlue, 1.5, DashStyle.Dash);
            context.DrawRectangle(null, selPen, rect.Inflate(3));
            var handle = new Rect(rect.Right - 4, rect.Bottom - 4, 8, 8);
            context.DrawRectangle(Brushes.DodgerBlue, new Pen(Brushes.White, 1), handle);
        }
    }

    private static void DrawStructuredBoxContent(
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
                var t when t.StartsWith("archimate:") => $"«{t[10..]}»",
                _ => string.Empty
            };

        if (!string.IsNullOrEmpty(headerStereo))
        {
            DrawSingleLine(context, headerStereo, rect.X + 6, y, rect.Width - 12, textBrush, 10, false, true);
            y += 14;
        }

        DrawSingleLine(context, elem.Name, rect.X + 6, y, rect.Width - 12, textBrush, node.Style.FontSize, true, true);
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
                DrawSingleLine(context, attr.FormatSignature(), rect.X + 6, y, rect.Width - 12, textBrush, 11, false, false);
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
                DrawSingleLine(context, op.FormatSignature(), rect.X + 6, y, rect.Width - 12, textBrush, 11, false, false);
                y += 15;
            }
        }
    }

    private void DrawEdge(DrawingContext context, DiagramEdge edge)
    {
        var src = Diagram!.Nodes.FirstOrDefault(n => n.Id == edge.SourceNodeId);
        var dst = Diagram.Nodes.FirstOrDefault(n => n.Id == edge.TargetNodeId);
        if (src is null || dst is null) return;

        var rel = Project!.FindRelation(edge.RelationId);
        var relType = rel?.RelationType ?? "uml:Association";

        var c1 = GetCenter(src);
        var c2 = GetCenter(dst);
        var p1 = IntersectRect(src, c2);
        var p2 = IntersectRect(dst, c1);

        bool dashed = edge.Style.IsDashed || relType is
            "uml:Realization" or "uml:Dependency" or "uml:Include" or "uml:Extend"
            or "bpmn:MessageFlow" or "bpmn:DataAssociation" or "archimate:Realization";

        var stroke = ParseBrush(edge.Style.StrokeColor, "#FF2F3E4E");
        var pen = new Pen(stroke, 1.5, dashed ? DashStyle.Dash : null);
        context.DrawLine(pen, p1, p2);

        if (relType is "uml:Generalization" or "uml:Realization" or "archimate:Realization")
            DrawTriangleHead(context, p1, p2, Brushes.White, pen);
        else if (relType == "uml:Composition")
            DrawDiamondHead(context, p2, p1, stroke, pen);
        else if (relType == "uml:Aggregation")
            DrawDiamondHead(context, p2, p1, Brushes.White, pen);
        else
            DrawOpenArrow(context, p1, p2, pen);

        var label = relType is "uml:Include" ? "«include»"
            : relType is "uml:Extend" ? "«extend»"
            : rel?.Name ?? string.Empty;

        if (!string.IsNullOrWhiteSpace(label))
        {
            var mid = new Point((p1.X + p2.X) / 2, (p1.Y + p2.Y) / 2 - 14);
            var ft = MakeText(label, Brushes.Black, 11, false);
            context.DrawText(ft, new Point(mid.X - ft.Width / 2, mid.Y));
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

        if (props.IsMiddleButtonPressed || props.IsRightButtonPressed)
        {
            _isPanning = true;
            _lastPanScreen = screenPos;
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
            var isCompact = ActiveTool.TargetType is "uml:InitialState" or "uml:FinalState" or "bpmn:StartEvent" or "bpmn:EndEvent";
            var isDiamond = ActiveTool.TargetType is "uml:Decision" or "bpmn:ExclusiveGateway" or "bpmn:ParallelGateway";
            var newNode = new DiagramNode
            {
                ElementId = newElem.Id,
                X = Snap(worldPos.X),
                Y = Snap(worldPos.Y),
                Width = isCompact ? 46 : isDiamond ? 60 : 180,
                Height = isCompact ? 46 : isDiamond ? 60 : 100,
                Style = Registry.GetDefaultStyle(newElem.ElementType)
            };

            var ownerId = Diagram.OwnerElementId != Guid.Empty ? Diagram.OwnerElementId : Project.RootPackage.Id;
            CommandManager.Execute(new CompositeCommand($"Create {newElem.Name}",
            [
                new AddElementCommand(Project, ownerId, newElem),
                new AddNodeCommand(Diagram, newNode)
            ]));

            SelectedNode = newNode;
            ActiveTool = null;
            SelectionChanged?.Invoke(SelectedNode);
            ModelMutated?.Invoke();
            StatusChanged?.Invoke($"Created {newElem.Name}");
            InvalidateVisual();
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
                    TargetId = hitNode.ElementId
                };
                var edge = new DiagramEdge
                {
                    RelationId = rel.Id,
                    SourceNodeId = _linkSourceNode.Id,
                    TargetNodeId = hitNode.Id
                };
                CommandManager.Execute(new AddRelationCommand(Project, rel, Diagram, edge));
                StatusChanged?.Invoke($"Linked with {ActiveTool.Label}");
                ModelMutated?.Invoke();
            }

            _linkSourceNode = null;
            ActiveTool = null;
            InvalidateVisual();
            return;
        }

        _linkSourceNode = null;
        SelectedNode = hitNode;
        SelectionChanged?.Invoke(SelectedNode);

        if (hitNode is not null)
        {
            var handle = new Rect(hitNode.X + hitNode.Width - 10, hitNode.Y + hitNode.Height - 10, 14, 14);
            if (handle.Contains(worldPos))
            {
                _resizingNode = hitNode;
                _origNodeSize = new Size(hitNode.Width, hitNode.Height);
            }
            else
            {
                _draggingNode = hitNode;
                _origNodePos = new Point(hitNode.X, hitNode.Y);
            }

            _dragStartWorld = worldPos;
            e.Pointer.Capture(this);
        }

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
            return;
        }

        if (_draggingNode is not null)
        {
            var dx = worldPos.X - _dragStartWorld.X;
            var dy = worldPos.Y - _dragStartWorld.Y;
            _draggingNode.X = Snap(_origNodePos.X + dx);
            _draggingNode.Y = Snap(_origNodePos.Y + dy);
            InvalidateVisual();
        }
        else if (_resizingNode is not null)
        {
            var dx = worldPos.X - _dragStartWorld.X;
            var dy = worldPos.Y - _dragStartWorld.Y;
            _resizingNode.Width = Math.Max(40, Snap(_origNodeSize.Width + dx));
            _resizingNode.Height = Math.Max(30, Snap(_origNodeSize.Height + dy));
            InvalidateVisual();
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
        }

        if (_draggingNode is not null && CommandManager is not null)
        {
            var finalX = _draggingNode.X;
            var finalY = _draggingNode.Y;
            if (Math.Abs(finalX - _origNodePos.X) > 0.5 || Math.Abs(finalY - _origNodePos.Y) > 0.5)
            {
                _draggingNode.X = _origNodePos.X;
                _draggingNode.Y = _origNodePos.Y;
                CommandManager.Execute(new MoveNodeCommand(_draggingNode, finalX, finalY));
                ModelMutated?.Invoke();
            }
            _draggingNode = null;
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

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (Diagram is null) return;

        var factor = e.Delta.Y > 0 ? 1.1 : 0.9;
        var nextZoom = Math.Clamp(Diagram.Zoom * factor, 0.25, 3.0);
        var pos = e.GetPosition(this);
        var before = ScreenToWorld(pos);
        Diagram.Zoom = nextZoom;
        Diagram.PanX = pos.X - before.X * Diagram.Zoom;
        Diagram.PanY = pos.Y - before.Y * Diagram.Zoom;
        StatusChanged?.Invoke($"Zoom: {Diagram.Zoom * 100:0}%");
        InvalidateVisual();
    }

    private Point ScreenToWorld(Point screen) =>
        new((screen.X - Diagram!.PanX) / Diagram.Zoom, (screen.Y - Diagram.PanY) / Diagram.Zoom);

    private DiagramNode? HitTestNode(Point world)
    {
        for (int i = Diagram!.Nodes.Count - 1; i >= 0; i--)
        {
            var n = Diagram.Nodes[i];
            if (new Rect(n.X, n.Y, n.Width, n.Height).Contains(world))
                return n;
        }
        return null;
    }

    private static double Snap(double v) => Math.Round(v / 5.0) * 5.0;
    private static Point GetCenter(DiagramNode n) => new(n.X + n.Width / 2, n.Y + n.Height / 2);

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
        var headR = Math.Min(12, r.Height * 0.14);
        var headY = r.Y + headR + 4;
        ctx.DrawEllipse(Brushes.White, pen, new Point(cx, headY), headR, headR);
        ctx.DrawLine(pen, new Point(cx, headY + headR), new Point(cx, r.Y + r.Height * 0.58));
        ctx.DrawLine(pen, new Point(cx - 18, r.Y + r.Height * 0.36), new Point(cx + 18, r.Y + r.Height * 0.36));
        ctx.DrawLine(pen, new Point(cx, r.Y + r.Height * 0.58), new Point(cx - 16, r.Y + r.Height * 0.80));
        ctx.DrawLine(pen, new Point(cx, r.Y + r.Height * 0.58), new Point(cx + 16, r.Y + r.Height * 0.80));
        DrawSingleLine(ctx, name, r.X, r.Y + r.Height * 0.82, r.Width, textBrush, fontSize, true, true);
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

    private static FormattedText MakeText(string text, IBrush brush, double size, bool bold) =>
        new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface("Inter", FontStyle.Normal, bold ? FontWeight.SemiBold : FontWeight.Normal),
            size, brush);

    private static void DrawSingleLine(DrawingContext ctx, string text, double x, double y, double maxWidth, IBrush brush, double size, bool bold, bool centered)
    {
        var ft = MakeText(text, brush, size, bold);
        ft.MaxTextWidth = Math.Max(10, maxWidth);
        ft.MaxLineCount = 1;
        ft.Trimming = TextTrimming.CharacterEllipsis;
        var drawX = centered ? x + Math.Max(0, (maxWidth - ft.Width) / 2) : x;
        ctx.DrawText(ft, new Point(drawX, y));
    }

    private static void DrawCenteredText(DrawingContext ctx, string text, Rect rect, IBrush brush, double size, bool bold)
    {
        var ft = MakeText(text, brush, size, bold);
        ctx.DrawText(ft, new Point(rect.Center.X - ft.Width / 2, rect.Center.Y - ft.Height / 2));
    }

    private static void DrawLabelBelow(DrawingContext ctx, string text, Rect rect, IBrush brush, double size)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        var ft = MakeText(text, brush, size, false);
        ctx.DrawText(ft, new Point(rect.Center.X - ft.Width / 2, rect.Bottom + 4));
    }

    private static IBrush ParseBrush(string hex, string fallback) =>
        Color.TryParse(hex, out var c) ? new SolidColorBrush(c) : new SolidColorBrush(Color.Parse(fallback));
}