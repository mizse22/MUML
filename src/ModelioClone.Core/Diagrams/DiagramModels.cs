namespace ModelioClone.Core.Diagrams;

public sealed class SymbolStyle
{
    public string FillColor { get; set; } = "#FFFDF6D8";
    public string StrokeColor { get; set; } = "#FF3A4A5E";
    public string TextColor { get; set; } = "#FF1E1E1E";
    public string FontFamily { get; set; } = "Inter";
    public double FontSize { get; set; } = 12;
    public double StrokeThickness { get; set; } = 1.5;
    public bool IsDashed { get; set; }
    public bool ShowAttributes { get; set; } = true;
    public bool ShowOperations { get; set; } = true;

    public SymbolStyle Clone() => new()
    {
        FillColor = FillColor,
        StrokeColor = StrokeColor,
        TextColor = TextColor,
        FontFamily = FontFamily,
        FontSize = FontSize,
        StrokeThickness = StrokeThickness,
        IsDashed = IsDashed,
        ShowAttributes = ShowAttributes,
        ShowOperations = ShowOperations
    };
}

public sealed class DiagramPoint
{
    public double X { get; set; }
    public double Y { get; set; }

    public DiagramPoint() { }

    public DiagramPoint(double x, double y)
    {
        X = x;
        Y = y;
    }

    public DiagramPoint Clone() => new(X, Y);
}

public sealed class DiagramNode
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ElementId { get; set; }
    public double X { get; set; }
    public double Y { get; set; }
    public double Width { get; set; } = 180;
    public double Height { get; set; } = 110;
    public int ZIndex { get; set; }
    public SymbolStyle Style { get; set; } = new();
}

public sealed class DiagramEdge
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid RelationId { get; set; }
    public Guid SourceNodeId { get; set; }
    public Guid TargetNodeId { get; set; }
    public bool IsOrthogonal { get; set; } = true;
    public List<DiagramPoint> Waypoints { get; set; } = [];
    public SymbolStyle Style { get; set; } = new()
    {
        FillColor = "#00000000",
        StrokeColor = "#FF2F3E4E"
    };
}

public sealed class Diagram
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "Main Diagram";
    public string DiagramType { get; set; } = "uml:ClassDiagram";
    public Guid OwnerElementId { get; set; }
    public List<DiagramNode> Nodes { get; set; } = [];
    public List<DiagramEdge> Edges { get; set; } = [];
    public double Zoom { get; set; } = 1.0;
    public double PanX { get; set; }
    public double PanY { get; set; }
}