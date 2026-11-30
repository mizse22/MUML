using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using ModelioClone.Core.Diagrams;
using ModelioClone.Core.Project;

namespace ModelioClone.Desktop.Controls;

public sealed class DiagramMinimap : Control
{
    private bool _isDragging;
    private Rect _worldBounds;
    private double _scale = 1.0;
    private double _offsetX;
    private double _offsetY;

    public ProjectModel? Project { get; set; }
    public Diagram? Diagram { get; set; }
    public DiagramCanvas? TargetCanvas { get; set; }

    public DiagramMinimap()
    {
        ClipToBounds = true;
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        context.FillRectangle(new SolidColorBrush(Color.Parse("#FFF8FAFC")), new Rect(Bounds.Size));

        if (Diagram is null || TargetCanvas is null || Bounds.Width < 10 || Bounds.Height < 10)
            return;

        ComputeTransform(out var viewportWorld);

        var edgePen = new Pen(new SolidColorBrush(Color.Parse("#FF94A3B8")), 1);
        foreach (var edge in Diagram.Edges)
        {
            var src = Diagram.Nodes.FirstOrDefault(n => n.Id == edge.SourceNodeId);
            var dst = Diagram.Nodes.FirstOrDefault(n => n.Id == edge.TargetNodeId);
            if (src is null || dst is null) continue;

            var p1 = WorldToMini(new Point(src.X + src.Width / 2, src.Y + src.Height / 2));
            var p2 = WorldToMini(new Point(dst.X + dst.Width / 2, dst.Y + dst.Height / 2));
            context.DrawLine(edgePen, p1, p2);
        }

        foreach (var node in Diagram.Nodes)
        {
            IBrush fill = Color.TryParse(node.Style.FillColor, out var fc)
                ? new SolidColorBrush(fc)
                : Brushes.LightGoldenrodYellow;
            IBrush stroke = Color.TryParse(node.Style.StrokeColor, out var sc)
                ? new SolidColorBrush(sc)
                : Brushes.SlateGray;

            var topLeft = WorldToMini(new Point(node.X, node.Y));
            var r = new Rect(topLeft.X, topLeft.Y, Math.Max(3, node.Width * _scale), Math.Max(2, node.Height * _scale));
            context.DrawRectangle(fill, new Pen(stroke, 0.8), r);
        }

        if (viewportWorld.Width > 0 && viewportWorld.Height > 0)
        {
            var vpTopLeft = WorldToMini(viewportWorld.TopLeft);
            var vpRect = new Rect(vpTopLeft.X, vpTopLeft.Y, viewportWorld.Width * _scale, viewportWorld.Height * _scale);
            context.DrawRectangle(
                new SolidColorBrush(Color.Parse("#261D4ED8")),
                new Pen(new SolidColorBrush(Color.Parse("#FF2563EB")), 1.4),
                vpRect);
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (Diagram is null || TargetCanvas is null) return;
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;

        _isDragging = true;
        e.Pointer.Capture(this);
        PanToMiniPoint(e.GetPosition(this));
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_isDragging)
            PanToMiniPoint(e.GetPosition(this));
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_isDragging)
        {
            _isDragging = false;
            e.Pointer.Capture(null);
        }
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _isDragging = false;
    }

    private void PanToMiniPoint(Point miniPos)
    {
        if (Diagram is null || TargetCanvas is null || _scale <= 0.0001) return;

        var worldX = (miniPos.X - _offsetX) / _scale + _worldBounds.X;
        var worldY = (miniPos.Y - _offsetY) / _scale + _worldBounds.Y;

        Diagram.PanX = TargetCanvas.Bounds.Width / 2 - worldX * Diagram.Zoom;
        Diagram.PanY = TargetCanvas.Bounds.Height / 2 - worldY * Diagram.Zoom;
        TargetCanvas.InvalidateVisual();
        InvalidateVisual();
    }

    private void ComputeTransform(out Rect viewportWorld)
    {
        var canvasW = Math.Max(1, TargetCanvas!.Bounds.Width);
        var canvasH = Math.Max(1, TargetCanvas.Bounds.Height);
        viewportWorld = new Rect(
            -Diagram!.PanX / Diagram.Zoom,
            -Diagram.PanY / Diagram.Zoom,
            canvasW / Diagram.Zoom,
            canvasH / Diagram.Zoom);

        double minX = viewportWorld.Left;
        double minY = viewportWorld.Top;
        double maxX = viewportWorld.Right;
        double maxY = viewportWorld.Bottom;

        foreach (var n in Diagram.Nodes)
        {
            minX = Math.Min(minX, n.X);
            minY = Math.Min(minY, n.Y);
            maxX = Math.Max(maxX, n.X + n.Width);
            maxY = Math.Max(maxY, n.Y + n.Height);
        }

        const double pad = 40;
        _worldBounds = new Rect(minX - pad, minY - pad, Math.Max(100, (maxX - minX) + pad * 2), Math.Max(100, (maxY - minY) + pad * 2));

        var availW = Math.Max(1, Bounds.Width - 12);
        var availH = Math.Max(1, Bounds.Height - 12);
        _scale = Math.Min(availW / _worldBounds.Width, availH / _worldBounds.Height);
        _offsetX = (Bounds.Width - _worldBounds.Width * _scale) / 2;
        _offsetY = (Bounds.Height - _worldBounds.Height * _scale) / 2;
    }

    private Point WorldToMini(Point world) =>
        new((world.X - _worldBounds.X) * _scale + _offsetX, (world.Y - _worldBounds.Y) * _scale + _offsetY);
}