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
        "uml:Lifeline", "uml:Actor",
        "uml:ActivityInitial", "uml:Action", "uml:Decision", "uml:ForkJoin", "uml:ActivityFinal",
        "uml:InitialState", "uml:State", "uml:FinalState"
    ];

    public IReadOnlyList<string> RelationTypes { get; } =
    [
        "uml:Association", "uml:Generalization", "uml:Realization",
        "uml:Aggregation", "uml:Composition", "uml:Dependency",
        "uml:Message", "uml:AsyncMessage", "uml:ReturnMessage",
        "uml:ControlFlow", "uml:Transition"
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
            "uml:SequenceDiagram",
            "UML Sequence Diagram",
            "uml",
            [
                new PaletteItem("life", "Lifeline", "Nodes", "uml:Lifeline", false, "L"),
                new PaletteItem("actor", "Actor", "Nodes", "uml:Actor", false, "A"),
                new PaletteItem("note", "Note", "Nodes", "uml:Note", false, "N"),
                new PaletteItem("msg", "Sync Message", "Links", "uml:Message", true, "▶"),
                new PaletteItem("amsg", "Async Message", "Links", "uml:AsyncMessage", true, "→"),
                new PaletteItem("rmsg", "Return Message", "Links", "uml:ReturnMessage", true, "⇢")
            ]),
        new DiagramDefinition(
            "uml:ActivityDiagram",
            "UML Activity Diagram",
            "uml",
            [
                new PaletteItem("ainit", "Initial Node", "Nodes", "uml:ActivityInitial", false, "●"),
                new PaletteItem("act", "Action", "Nodes", "uml:Action", false, "A"),
                new PaletteItem("dec", "Decision / Merge", "Nodes", "uml:Decision", false, "◇"),
                new PaletteItem("fork", "Fork / Join", "Nodes", "uml:ForkJoin", false, "▬"),
                new PaletteItem("afinal", "Activity Final", "Nodes", "uml:ActivityFinal", false, "◉"),
                new PaletteItem("note", "Note", "Nodes", "uml:Note", false, "N"),
                new PaletteItem("flow", "Control Flow", "Links", "uml:ControlFlow", true, "→")
            ]),
        new DiagramDefinition(
            "uml:StateDiagram",
            "UML State Machine Diagram",
            "uml",
            [
                new PaletteItem("init", "Initial State", "Nodes", "uml:InitialState", false, "●"),
                new PaletteItem("state", "State", "Nodes", "uml:State", false, "S"),
                new PaletteItem("dec", "Choice", "Nodes", "uml:Decision", false, "◇"),
                new PaletteItem("final", "Final State", "Nodes", "uml:FinalState", false, "◉"),
                new PaletteItem("note", "Note", "Nodes", "uml:Note", false, "N"),
                new PaletteItem("trans", "Transition", "Links", "uml:Transition", true, "→")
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
        "uml:Lifeline" => new SymbolStyle { FillColor = "#FFF8FAFC", StrokeColor = "#FF334155" },
        "uml:Actor" => new SymbolStyle { FillColor = "#FFFFFFFF", StrokeColor = "#FF263238" },
        "uml:Action" => new SymbolStyle { FillColor = "#FFE8F0FE", StrokeColor = "#FF1A73E8" },
        "uml:Decision" => new SymbolStyle { FillColor = "#FFFFF8E1", StrokeColor = "#FFEF6C00" },
        "uml:ForkJoin" => new SymbolStyle { FillColor = "#FF1E293B", StrokeColor = "#FF1E293B" },
        "uml:State" => new SymbolStyle { FillColor = "#FFE0F7FA", StrokeColor = "#FF006064" },
        "uml:InitialState" or "uml:ActivityInitial" => new SymbolStyle { FillColor = "#FF263238", StrokeColor = "#FF263238" },
        "uml:FinalState" or "uml:ActivityFinal" => new SymbolStyle { FillColor = "#FF263238", StrokeColor = "#FF263238" },
        "uml:Note" => new SymbolStyle { FillColor = "#FFFFF9C4", StrokeColor = "#FFF9A825" },
        _ => new SymbolStyle()
    };
}