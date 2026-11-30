using ModelioClone.Core.Diagrams;
using ModelioClone.Core.Modules;

namespace ModelioClone.Modules.Uml;

public sealed class UmlModule : IModelingModule
{
    public string Id => "uml";
    public string Name => "UML2 Modeler";
    public string Version => "6.2.0";

    public IReadOnlyList<string> ElementTypes { get; } =
    [
        "uml:Package", "uml:Class", "uml:Interface", "uml:Enum", "uml:Note",
        "uml:Actor", "uml:UseCase", "uml:SystemBoundary",
        "uml:InitialState", "uml:State", "uml:FinalState", "uml:Decision",
        "uml:Lifeline"
    ];

    public IReadOnlyList<string> RelationTypes { get; } =
    [
        "uml:Association", "uml:Generalization", "uml:Realization",
        "uml:Aggregation", "uml:Composition", "uml:Dependency",
        "uml:Include", "uml:Extend", "uml:Transition", "uml:Message"
    ];

    public IReadOnlyList<DiagramDefinition> Diagrams { get; } =
    [
        new DiagramDefinition(
            "uml:ClassDiagram",
            "UML Class Diagram",
            "uml",
            [
                new PaletteItem("cls", "Class", "Nodes", "uml:Class", false, "C"),
                new PaletteItem("iface", "Interface", "Nodes", "uml:Interface", false, "I"),
                new PaletteItem("enum", "Enum", "Nodes", "uml:Enum", false, "E"),
                new PaletteItem("pkg", "Package", "Nodes", "uml:Package", false, "P"),
                new PaletteItem("note", "Note", "Nodes", "uml:Note", false, "N"),
                new PaletteItem("assoc", "Association", "Links", "uml:Association", true, "—"),
                new PaletteItem("gen", "Generalization", "Links", "uml:Generalization", true, "▷"),
                new PaletteItem("real", "Realization", "Links", "uml:Realization", true, "⇢"),
                new PaletteItem("agg", "Aggregation", "Links", "uml:Aggregation", true, "◇"),
                new PaletteItem("comp", "Composition", "Links", "uml:Composition", true, "◆"),
                new PaletteItem("dep", "Dependency", "Links", "uml:Dependency", true, "→")
            ]),
        new DiagramDefinition(
            "uml:UseCaseDiagram",
            "UML Use Case Diagram",
            "uml",
            [
                new PaletteItem("actor", "Actor", "Nodes", "uml:Actor", false, "A"),
                new PaletteItem("uc", "Use Case", "Nodes", "uml:UseCase", false, "U"),
                new PaletteItem("sys", "System", "Nodes", "uml:SystemBoundary", false, "S"),
                new PaletteItem("note", "Note", "Nodes", "uml:Note", false, "N"),
                new PaletteItem("assoc", "Association", "Links", "uml:Association", true, "—"),
                new PaletteItem("inc", "Include", "Links", "uml:Include", true, "«inc»"),
                new PaletteItem("ext", "Extend", "Links", "uml:Extend", true, "«ext»"),
                new PaletteItem("gen", "Generalization", "Links", "uml:Generalization", true, "▷")
            ]),
        new DiagramDefinition(
            "uml:StateDiagram",
            "UML State Machine Diagram",
            "uml",
            [
                new PaletteItem("init", "Initial", "Nodes", "uml:InitialState", false, "●"),
                new PaletteItem("state", "State", "Nodes", "uml:State", false, "▭"),
                new PaletteItem("dec", "Choice", "Nodes", "uml:Decision", false, "◇"),
                new PaletteItem("final", "Final", "Nodes", "uml:FinalState", false, "◉"),
                new PaletteItem("trans", "Transition", "Links", "uml:Transition", true, "→")
            ]),
        new DiagramDefinition(
            "uml:SequenceDiagram",
            "UML Sequence Diagram",
            "uml",
            [
                new PaletteItem("life", "Lifeline", "Nodes", "uml:Lifeline", false, "L"),
                new PaletteItem("actor", "Actor", "Nodes", "uml:Actor", false, "A"),
                new PaletteItem("msg", "Message", "Links", "uml:Message", true, "→")
            ])
    ];

    public IReadOnlyList<IAuditRule> AuditRules { get; } =
    [
        new DuplicateSiblingNameRule(),
        new CircularInheritanceRule(),
        new EmptyNameOrTypeRule()
    ];

    public SymbolStyle GetDefaultStyle(string elementType) => elementType switch
    {
        "uml:Class" => new SymbolStyle { FillColor = "#FFFFF6D6", StrokeColor = "#FF3A4F6A" },
        "uml:Interface" => new SymbolStyle { FillColor = "#FFE3F2FD", StrokeColor = "#FF1E5F9C" },
        "uml:Enum" => new SymbolStyle { FillColor = "#FFE8F5E9", StrokeColor = "#FF2E7D32" },
        "uml:Package" => new SymbolStyle { FillColor = "#FFF3E5F5", StrokeColor = "#FF6A1B9A" },
        "uml:UseCase" => new SymbolStyle { FillColor = "#FFFFFDE7", StrokeColor = "#FF827717" },
        "uml:Actor" => new SymbolStyle { FillColor = "#FFFFFFFF", StrokeColor = "#FF263238" },
        "uml:State" => new SymbolStyle { FillColor = "#FFE0F7FA", StrokeColor = "#FF006064" },
        "uml:InitialState" => new SymbolStyle { FillColor = "#FF263238", StrokeColor = "#FF263238" },
        "uml:FinalState" => new SymbolStyle { FillColor = "#FF263238", StrokeColor = "#FF263238" },
        "uml:Note" => new SymbolStyle { FillColor = "#FFFFF9C4", StrokeColor = "#FFF9A825" },
        _ => new SymbolStyle()
    };
}