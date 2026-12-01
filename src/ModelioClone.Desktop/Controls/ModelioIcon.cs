using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace ModelioClone.Desktop.Controls;

public sealed class ModelioIcon : Control
{
    public static readonly StyledProperty<string> IconKeyProperty =
        AvaloniaProperty.Register<ModelioIcon, string>(nameof(IconKey), string.Empty);

    private static readonly IBrush GoldStroke = SolidColorBrush.Parse("#FFA67C1E");
    private static readonly IBrush GoldFill = SolidColorBrush.Parse("#FFFFF3C4");
    private static readonly IBrush BlueStroke = SolidColorBrush.Parse("#FF2B6CB0");
    private static readonly IBrush BlueFill = SolidColorBrush.Parse("#FFEBF8FF");
    private static readonly IBrush WorkspaceBlue = SolidColorBrush.Parse("#FF2B88D8");
    private static readonly IBrush WorkspaceBlueDark = SolidColorBrush.Parse("#FF1E6FB8");
    private static readonly IBrush WorkspaceTabOrange = SolidColorBrush.Parse("#FFF59E0B");
    private static readonly IBrush BadgeYellow = SolidColorBrush.Parse("#FFFACC15");
    private static readonly IBrush BadgeRed = SolidColorBrush.Parse("#FFDC2626");
    private static readonly IBrush DarkStroke = SolidColorBrush.Parse("#FF334155");

    static ModelioIcon()
    {
        AffectsRender<ModelioIcon>(IconKeyProperty);
    }

    public string IconKey
    {
        get => GetValue(IconKeyProperty);
        set => SetValue(IconKeyProperty, value);
    }

    public override void Render(DrawingContext ctx)
    {
        base.Render(ctx);
        var w = Bounds.Width > 0 ? Bounds.Width : 18;
        var h = Bounds.Height > 0 ? Bounds.Height : 18;
        var p = new Pen(GoldStroke, 1.3);
        var pDash = new Pen(GoldStroke, 1.2, DashStyle.Dash);
        var pBlue = new Pen(BlueStroke, 1.3);
        var pDark = new Pen(DarkStroke, 1.4);

        switch (IconKey)
        {
            case "workspace:Folder":
                DrawWorkspaceFolder(ctx, w, h);
                break;

            case "workspace:Tab":
                ctx.DrawRectangle(WorkspaceTabOrange, null, new Rect(1.5, 2, 5, 2.5));
                ctx.DrawRectangle(WorkspaceTabOrange, null, new Rect(1.5, 4, 9, 6), 1, 1);
                ctx.DrawRectangle(WorkspaceBlue, new Pen(WorkspaceBlueDark, 0.8), new Rect(6, 7.5, 10, 7.5), 1, 1);
                ctx.DrawRectangle(WorkspaceTabOrange, null, new Rect(6, 6, 4.5, 2));
                break;

            case "workspace:New":
                DrawWorkspaceFolder(ctx, w, h);
                ctx.DrawEllipse(BadgeYellow, new Pen(GoldStroke, 0.8), new Point(w - 4.5, 4.5), 3.6, 3.6);
                ctx.DrawLine(new Pen(GoldStroke, 1.1), new Point(w - 6.5, 4.5), new Point(w - 2.5, 4.5));
                ctx.DrawLine(new Pen(GoldStroke, 1.1), new Point(w - 4.5, 2.5), new Point(w - 4.5, 6.5));
                break;

            case "workspace:Import":
                DrawWorkspaceFolder(ctx, w, h);
                var pRed = new Pen(BadgeRed, 1.6);
                ctx.DrawLine(pRed, new Point(w - 5, 1.5), new Point(w - 5, 7.5));
                DrawPoly(ctx, BadgeRed, new Pen(BadgeRed, 0.8), [new(w - 5, 9), new(w - 8, 5.5), new(w - 2, 5.5)]);
                break;

            case "workspace:Refresh":
                var pRef = new Pen(DarkStroke, 1.6);
                ctx.DrawLine(pRef, new Point(4.5, 5), new Point(w - 4.5, 5));
                ctx.DrawLine(pRef, new Point(w - 4.5, 5), new Point(w - 4.5, 9));
                DrawPoly(ctx, DarkStroke, new Pen(DarkStroke, 0.8), [new(w - 2.5, 7), new(w - 6.5, 7), new(w - 4.5, 10)]);
                ctx.DrawLine(pRef, new Point(w - 4.5, h - 5), new Point(4.5, h - 5));
                ctx.DrawLine(pRef, new Point(4.5, h - 5), new Point(4.5, h - 9));
                DrawPoly(ctx, DarkStroke, new Pen(DarkStroke, 0.8), [new(2.5, h - 7), new(6.5, h - 7), new(4.5, h - 10)]);
                break;

            case "tool:Select":
                DrawPoly(ctx, Brushes.White, pDark, [new(4, 2), new(4, h - 4), new(8, h - 8), new(11, h - 2), new(13, h - 3), new(10, h - 9), new(15, h - 9)]);
                break;

            case "tool:ZoomIn":
                ctx.DrawEllipse(null, pDark, new Point(7.5, 7.5), 5, 5);
                ctx.DrawLine(pDark, new Point(11.5, 11.5), new Point(15.5, 15.5));
                ctx.DrawLine(pDark, new Point(5, 7.5), new Point(10, 7.5));
                ctx.DrawLine(pDark, new Point(7.5, 5), new Point(7.5, 10));
                break;

            case "tool:ZoomOut":
                ctx.DrawEllipse(null, pDark, new Point(7.5, 7.5), 5, 5);
                ctx.DrawLine(pDark, new Point(11.5, 11.5), new Point(15.5, 15.5));
                ctx.DrawLine(pDark, new Point(5, 7.5), new Point(10, 7.5));
                break;

            case "tool:Fit":
                ctx.DrawRectangle(null, pDark, new Rect(3, 3, w - 6, h - 6));
                ctx.DrawLine(pDark, new Point(6, 9), new Point(w - 6, 9));
                ctx.DrawLine(pDark, new Point(9, 6), new Point(9, h - 6));
                break;

            case "tool:Grid":
                ctx.DrawRectangle(null, pDark, new Rect(2.5, 2.5, w - 5, h - 5));
                ctx.DrawLine(new Pen(DarkStroke, 0.9), new Point(w / 2, 2.5), new Point(w / 2, h - 2.5));
                ctx.DrawLine(new Pen(DarkStroke, 0.9), new Point(2.5, h / 2), new Point(w - 2.5, h / 2));
                break;

            case "tool:Png":
                ctx.DrawRectangle(BlueFill, pDark, new Rect(2, 4, w - 4, h - 7), 1.5, 1.5);
                ctx.DrawEllipse(Brushes.White, pDark, new Point(w / 2, h / 2 + 0.5), 3.2, 3.2);
                ctx.DrawRectangle(DarkStroke, null, new Rect(5, 2.5, 5, 2));
                break;

            case "project":
                ctx.DrawRectangle(BlueFill, pBlue, new Rect(2, 3, w - 4, h - 6), 1.5, 1.5);
                ctx.DrawRectangle(BlueStroke, null, new Rect(2, 3, w - 4, 4));
                break;

            case "diagram:UseCase":
                ctx.DrawRectangle(Brushes.White, pBlue, new Rect(2, 2, w - 4, h - 4), 1, 1);
                ctx.DrawEllipse(BlueFill, new Pen(BlueStroke, 0.9), new Point(w - 6.2, h / 2), 3.1, 2.1);
                ctx.DrawEllipse(Brushes.White, new Pen(BlueStroke, 0.9), new Point(5.2, 5.2), 1.3, 1.3);
                ctx.DrawLine(new Pen(BlueStroke, 0.9), new Point(5.2, 6.5), new Point(5.2, 10.2));
                ctx.DrawLine(new Pen(BlueStroke, 0.9), new Point(3.6, 8), new Point(6.8, 8));
                ctx.DrawLine(new Pen(BlueStroke, 0.9), new Point(5.2, 10.2), new Point(3.8, 12.2));
                ctx.DrawLine(new Pen(BlueStroke, 0.9), new Point(5.2, 10.2), new Point(6.6, 12.2));
                break;

            case "diagram:Class" or "diagram:Activity" or "diagram:Sequence" or "diagram:State":
                ctx.DrawRectangle(Brushes.White, pBlue, new Rect(2, 2, w - 4, h - 4), 1, 1);
                ctx.DrawRectangle(BlueFill, new Pen(BlueStroke, 0.9), new Rect(4, 4, 5, 4));
                ctx.DrawRectangle(BlueFill, new Pen(BlueStroke, 0.9), new Rect(w - 9, h - 8, 5, 4));
                ctx.DrawLine(new Pen(BlueStroke, 1), new Point(9, 6), new Point(w - 6.5, h - 8));
                break;

            case "uml:Package" or "folder":
                ctx.DrawRectangle(GoldFill, p, new Rect(2, 3, 6.5, 3));
                ctx.DrawRectangle(GoldFill, p, new Rect(2, 5.5, w - 4, h - 8));
                break;

            case "uml:Class":
                ctx.DrawRectangle(GoldFill, p, new Rect(2, 2, w - 4, h - 4));
                ctx.DrawLine(p, new Point(2, 6.5), new Point(w - 2, 6.5));
                ctx.DrawLine(p, new Point(2, 11.5), new Point(w - 2, 11.5));
                break;

            case "uml:Interface":
                ctx.DrawEllipse(GoldFill, p, new Point(w / 2, h / 2), 6, 6);
                break;

            case "uml:Enum":
                ctx.DrawRectangle(GoldFill, p, new Rect(2, 2, w - 4, h - 4));
                DrawMiniText(ctx, "12", w, h, GoldStroke, 8);
                break;

            case "uml:DataType":
                ctx.DrawRectangle(GoldFill, p, new Rect(2, 3, w - 4, h - 6));
                DrawMiniText(ctx, "T", w, h, GoldStroke, 9);
                break;

            case "uml:UseCase":
                ctx.DrawEllipse(GoldFill, p, new Point(w / 2, h / 2), 6.5, 4.5);
                break;

            case "uml:SystemBoundary":
                ctx.DrawRectangle(GoldFill, p, new Rect(2, 2, w - 4, h - 4));
                ctx.DrawLine(p, new Point(2, 6), new Point(w - 2, 6));
                ctx.DrawEllipse(Brushes.White, new Pen(GoldStroke, 1), new Point(w / 2, h / 2 + 2), 4, 2.5);
                break;

            case "uml:Include":
                ctx.DrawLine(pDash, new Point(2, h - 4.5), new Point(w - 3, h - 4.5));
                DrawArrow(ctx, new Point(2, h - 4.5), new Point(w - 2.5, h - 4.5), p);
                DrawMiniText(ctx, "«i»", w, 9, GoldStroke, 7);
                break;

            case "uml:Extend":
                ctx.DrawLine(pDash, new Point(2, h - 4.5), new Point(w - 3, h - 4.5));
                DrawArrow(ctx, new Point(2, h - 4.5), new Point(w - 2.5, h - 4.5), p);
                DrawMiniText(ctx, "«e»", w, 9, GoldStroke, 7);
                break;

            case "uml:Note":
                DrawPoly(ctx, GoldFill, p, [new(3, 2), new(w - 6, 2), new(w - 2, 6), new(w - 2, h - 2), new(3, h - 2)]);
                DrawMiniText(ctx, "N", w - 1, h + 1, GoldStroke, 8.5);
                break;

            case "uml:Constraint":
                DrawMiniText(ctx, "{c}", w, h, DarkStroke, 9.5);
                break;

            case "uml:Association":
                ctx.DrawLine(p, new Point(2, h / 2), new Point(w - 2, h / 2));
                break;

            case "uml:DirectedAssociation" or "uml:ControlFlow" or "uml:Transition" or "uml:AsyncMessage":
                ctx.DrawLine(p, new Point(2, h / 2), new Point(w - 3, h / 2));
                DrawArrow(ctx, new Point(2, h / 2), new Point(w - 2.5, h / 2), p);
                break;

            case "uml:Message":
                ctx.DrawLine(p, new Point(2, h / 2), new Point(w - 4, h / 2));
                DrawPoly(ctx, GoldStroke, p, [new(w - 2, h / 2), new(w - 7, h / 2 - 3), new(w - 7, h / 2 + 3)]);
                break;

            case "uml:ReturnMessage" or "uml:Dependency" or "uml:ObjectFlow":
                ctx.DrawLine(pDash, new Point(2, h / 2), new Point(w - 3, h / 2));
                DrawArrow(ctx, new Point(2, h / 2), new Point(w - 2.5, h / 2), p);
                break;

            case "uml:CreateMessage":
                ctx.DrawLine(pDash, new Point(2, h / 2), new Point(w - 5, h / 2));
                ctx.DrawRectangle(GoldFill, p, new Rect(w - 7, h / 2 - 3, 5, 6));
                break;

            case "uml:DestroyMessage":
                ctx.DrawLine(p, new Point(2, h / 2), new Point(w - 6, h / 2));
                ctx.DrawLine(p, new Point(w - 7, h / 2 - 3), new Point(w - 2, h / 2 + 3));
                ctx.DrawLine(p, new Point(w - 2, h / 2 - 3), new Point(w - 7, h / 2 + 3));
                break;

            case "uml:SelfMessage":
                ctx.DrawLine(p, new Point(4, 5), new Point(w - 4, 5));
                ctx.DrawLine(p, new Point(w - 4, 5), new Point(w - 4, h - 5));
                ctx.DrawLine(p, new Point(w - 4, h - 5), new Point(4, h - 5));
                DrawArrow(ctx, new Point(w - 4, h - 5), new Point(4, h - 5), p);
                break;

            case "uml:Generalization":
                ctx.DrawLine(p, new Point(2, h / 2), new Point(w - 7, h / 2));
                DrawPoly(ctx, Brushes.White, p, [new(w - 2, h / 2), new(w - 7, h / 2 - 3.5), new(w - 7, h / 2 + 3.5)]);
                break;

            case "uml:Realization":
                ctx.DrawLine(pDash, new Point(2, h / 2), new Point(w - 7, h / 2));
                DrawPoly(ctx, Brushes.White, p, [new(w - 2, h / 2), new(w - 7, h / 2 - 3.5), new(w - 7, h / 2 + 3.5)]);
                break;

            case "uml:Aggregation":
                ctx.DrawLine(p, new Point(9, h / 2), new Point(w - 2, h / 2));
                DrawPoly(ctx, Brushes.White, p, [new(2, h / 2), new(5.5, h / 2 - 3), new(9, h / 2), new(5.5, h / 2 + 3)]);
                break;

            case "uml:Composition":
                ctx.DrawLine(p, new Point(9, h / 2), new Point(w - 2, h / 2));
                DrawPoly(ctx, GoldStroke, p, [new(2, h / 2), new(5.5, h / 2 - 3), new(9, h / 2), new(5.5, h / 2 + 3)]);
                break;

            case "uml:Action" or "uml:State":
                ctx.DrawRectangle(GoldFill, p, new Rect(2, 4, w - 4, h - 8), 4, 4);
                break;

            case "uml:CompositeState":
                ctx.DrawRectangle(GoldFill, p, new Rect(2, 3, w - 4, h - 6), 4, 4);
                ctx.DrawLine(p, new Point(2, 7.5), new Point(w - 2, 7.5));
                break;

            case "uml:ActivityInitial" or "uml:InitialState":
                ctx.DrawEllipse(GoldStroke, null, new Point(w / 2, h / 2), 5.5, 5.5);
                break;

            case "uml:ActivityFinal" or "uml:FinalState":
                ctx.DrawEllipse(Brushes.White, p, new Point(w / 2, h / 2), 6, 6);
                ctx.DrawEllipse(GoldStroke, null, new Point(w / 2, h / 2), 3.3, 3.3);
                break;

            case "uml:FlowFinal" or "uml:ExitPoint":
                ctx.DrawEllipse(Brushes.White, p, new Point(w / 2, h / 2), 5.8, 5.8);
                ctx.DrawLine(p, new Point(5, 5), new Point(w - 5, h - 5));
                ctx.DrawLine(p, new Point(w - 5, 5), new Point(5, h - 5));
                break;

            case "uml:EntryPoint":
                ctx.DrawEllipse(Brushes.White, p, new Point(w / 2, h / 2), 5.5, 5.5);
                break;

            case "uml:Terminate":
                ctx.DrawLine(new Pen(GoldStroke, 2), new Point(4, 4), new Point(w - 4, h - 4));
                ctx.DrawLine(new Pen(GoldStroke, 2), new Point(w - 4, 4), new Point(4, h - 4));
                break;

            case "uml:Decision":
                DrawPoly(ctx, GoldFill, p, [new(w / 2, 2.5), new(w - 2.5, h / 2), new(w / 2, h - 2.5), new(2.5, h / 2)]);
                break;

            case "uml:ForkJoin":
                ctx.DrawRectangle(GoldStroke, null, new Rect(2.5, h / 2 - 2, w - 5, 4));
                break;

            case "uml:SendSignal":
                DrawPoly(ctx, GoldFill, p, [new(2, 4), new(w - 6, 4), new(w - 2, h / 2), new(w - 6, h - 4), new(2, h - 4)]);
                break;

            case "uml:AcceptEvent":
                DrawPoly(ctx, GoldFill, p, [new(2, 4), new(w - 2, 4), new(w - 2, h - 4), new(2, h - 4), new(6, h / 2)]);
                break;

            case "uml:TimeEvent":
                DrawPoly(ctx, GoldFill, p, [new(4, 3), new(w - 4, 3), new(w / 2, h / 2), new(w - 4, h - 3), new(4, h - 3), new(w / 2, h / 2)]);
                break;

            case "uml:ObjectNode":
                ctx.DrawRectangle(GoldFill, p, new Rect(2.5, 4.5, w - 5, h - 9));
                break;

            case "uml:DataStore":
                ctx.DrawRectangle(GoldFill, p, new Rect(2, 4, w - 4, h - 8));
                DrawMiniText(ctx, "DS", w, h, GoldStroke, 7.5);
                break;

            case "uml:Partition":
                ctx.DrawRectangle(GoldFill, p, new Rect(2, 2, w - 4, h - 4));
                ctx.DrawLine(p, new Point(2, 6), new Point(w - 2, 6));
                ctx.DrawLine(p, new Point(w / 2, 2), new Point(w / 2, h - 2));
                break;

            case "uml:HorizontalPartition":
                ctx.DrawRectangle(GoldFill, p, new Rect(2, 2, w - 4, h - 4));
                ctx.DrawLine(p, new Point(6, 2), new Point(6, h - 2));
                ctx.DrawLine(p, new Point(2, h / 2), new Point(w - 2, h / 2));
                break;

            case "uml:Lifeline":
                ctx.DrawRectangle(GoldFill, p, new Rect(3, 2, w - 6, 5));
                ctx.DrawLine(pDash, new Point(w / 2, 7), new Point(w / 2, h - 2));
                break;

            case "uml:Actor":
                ctx.DrawEllipse(Brushes.White, p, new Point(w / 2, 4.5), 2.5, 2.5);
                ctx.DrawLine(p, new Point(w / 2, 7), new Point(w / 2, 12.5));
                ctx.DrawLine(p, new Point(4, 9), new Point(w - 4, 9));
                ctx.DrawLine(p, new Point(w / 2, 12.5), new Point(5, 16.5));
                ctx.DrawLine(p, new Point(w / 2, 12.5), new Point(w - 5, 16.5));
                break;

            case "uml:ExecutionSpec":
                ctx.DrawLine(pDash, new Point(w / 2, 2), new Point(w / 2, h - 2));
                ctx.DrawRectangle(GoldFill, p, new Rect(w / 2 - 2.5, 5, 5, h - 10));
                break;

            case "uml:CombinedFragment" or "uml:InteractionUse":
                ctx.DrawRectangle(GoldFill, p, new Rect(2, 2.5, w - 4, h - 5));
                ctx.DrawRectangle(Brushes.White, p, new Rect(2, 2.5, 7, 5));
                break;

            case "uml:ShallowHistory":
                ctx.DrawEllipse(GoldFill, p, new Point(w / 2, h / 2), 6, 6);
                DrawMiniText(ctx, "H", w, h, GoldStroke, 8.5);
                break;

            case "uml:DeepHistory":
                ctx.DrawEllipse(GoldFill, p, new Point(w / 2, h / 2), 6, 6);
                DrawMiniText(ctx, "H*", w, h, GoldStroke, 7.5);
                break;

            default:
                ctx.DrawRectangle(GoldFill, p, new Rect(3, 3, w - 6, h - 6), 2, 2);
                break;
        }
    }

    private static void DrawWorkspaceFolder(DrawingContext ctx, double w, double h)
    {
        ctx.DrawRectangle(WorkspaceTabOrange, null, new Rect(1.5, 3, w * 0.42, 3.5), 1, 1);
        ctx.DrawRectangle(WorkspaceBlue, new Pen(WorkspaceBlueDark, 0.9), new Rect(1.5, 5.5, w - 3, h - 7.5), 1.5, 1.5);
    }

    private static void DrawPoly(DrawingContext ctx, IBrush? fill, IPen pen, Point[] pts)
    {
        var g = new StreamGeometry();
        using (var gc = g.Open())
        {
            gc.BeginFigure(pts[0], fill is not null);
            for (int i = 1; i < pts.Length; i++)
                gc.LineTo(pts[i]);
            gc.EndFigure(true);
        }
        ctx.DrawGeometry(fill, pen, g);
    }

    private static void DrawArrow(DrawingContext ctx, Point from, Point to, IPen pen)
    {
        var a = Math.Atan2(to.Y - from.Y, to.X - from.X);
        const double len = 4.5;
        ctx.DrawLine(pen, to, new Point(to.X - len * Math.Cos(a - 0.55), to.Y - len * Math.Sin(a - 0.55)));
        ctx.DrawLine(pen, to, new Point(to.X - len * Math.Cos(a + 0.55), to.Y - len * Math.Sin(a + 0.55)));
    }

    private static void DrawMiniText(DrawingContext ctx, string text, double w, double h, IBrush brush, double size)
    {
        var ft = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface("Inter", FontStyle.Normal, FontWeight.Bold), size, brush);
        ctx.DrawText(ft, new Point((w - ft.Width) / 2, (h - ft.Height) / 2));
    }
}