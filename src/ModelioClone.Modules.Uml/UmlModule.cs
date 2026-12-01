using ModelioClone.Core.Diagrams;
using ModelioClone.Core.Modules;

namespace ModelioClone.Modules.Uml;

public sealed class UmlModule : IModelingModule
{
    public string Id => "uml";
    public string Name => "UML2 Modeler";
    public string Version => "5.4.0";

    public IReadOnlyList<string> ElementTypes { get; } =
    [
        "uml:Package", "uml:Class", "uml:Interface", "uml:Enum", "uml:DataType",
        "uml:Note", "uml:Constraint",
        "uml:UseCase", "uml:SystemBoundary",
        "uml:Lifeline", "uml:Actor", "uml:ExecutionSpec", "uml:CombinedFragment", "uml:InteractionUse",
        "uml:ActivityInitial", "uml:Action", "uml:Decision", "uml:ForkJoin", "uml:ActivityFinal", "uml:FlowFinal",
        "uml:SendSignal", "uml:AcceptEvent", "uml:TimeEvent", "uml:ObjectNode", "uml:DataStore",
        "uml:Partition", "uml:HorizontalPartition",
        "uml:InitialState", "uml:State", "uml:CompositeState", "uml:FinalState", "uml:Terminate",
        "uml:ShallowHistory", "uml:DeepHistory", "uml:EntryPoint", "uml:ExitPoint"
    ];

    public IReadOnlyList<string> RelationTypes { get; } =
    [
        "uml:Association", "uml:DirectedAssociation", "uml:Aggregation", "uml:Composition",
        "uml:Generalization", "uml:Realization", "uml:Dependency",
        "uml:Include", "uml:Extend",
        "uml:Message", "uml:AsyncMessage", "uml:ReturnMessage", "uml:CreateMessage", "uml:DestroyMessage", "uml:SelfMessage",
        "uml:ControlFlow", "uml:ObjectFlow", "uml:Transition"
    ];

    public IReadOnlyList<DiagramDefinition> Diagrams { get; } =
    [
        new DiagramDefinition(
            "uml:ClassDiagram",
            "Class diagram",
            "uml",
            [
                new PaletteItem("cls", "Class", "Class model", "uml:Class", false, "C"),
                new PaletteItem("iface", "Interface", "Class model", "uml:Interface", false, "I"),
                new PaletteItem("enum", "Enumeration", "Class model", "uml:Enum", false, "E"),
                new PaletteItem("dtype", "DataType", "Class model", "uml:DataType", false, "D"),
                new PaletteItem("pkg", "Package", "Class model", "uml:Package", false, "P"),
                new PaletteItem("assoc", "Association", "Class model", "uml:Association", true, "—"),
                new PaletteItem("dassoc", "Directed Association", "Class model", "uml:DirectedAssociation", true, "→"),
                new PaletteItem("agg", "Aggregation", "Class model", "uml:Aggregation", true, "◇"),
                new PaletteItem("comp", "Composition", "Class model", "uml:Composition", true, "◆"),
                new PaletteItem("gen", "Generalization", "Class model", "uml:Generalization", true, "▷"),
                new PaletteItem("real", "Realization", "Class model", "uml:Realization", true, "⇢"),
                new PaletteItem("dep", "Dependency", "Class model", "uml:Dependency", true, "⇢"),
                new PaletteItem("note", "Note", "Common", "uml:Note", false, "N"),
                new PaletteItem("cons", "Constraint", "Common", "uml:Constraint", false, "{c}")
            ]),
        new DiagramDefinition(
            "uml:UseCaseDiagram",
            "Use Case diagram",
            "uml",
            [
                new PaletteItem("ucactor", "Actor", "Use Case model", "uml:Actor", false, "A"),
                new PaletteItem("uc", "Use Case", "Use Case model", "uml:UseCase", false, "U"),
                new PaletteItem("sys", "System Boundary", "Use Case model", "uml:SystemBoundary", false, "B"),
                new PaletteItem("ucpkg", "Package", "Use Case model", "uml:Package", false, "P"),
                new PaletteItem("ucassoc", "Association", "Use Case model", "uml:Association", true, "—"),
                new PaletteItem("inc", "Include", "Use Case model", "uml:Include", true, "«i»"),
                new PaletteItem("ext", "Extend", "Use Case model", "uml:Extend", true, "«e»"),
                new PaletteItem("ucgen", "Generalization", "Use Case model", "uml:Generalization", true, "▷"),
                new PaletteItem("ucdep", "Dependency", "Use Case model", "uml:Dependency", true, "⇢"),
                new PaletteItem("note", "Note", "Common", "uml:Note", false, "N"),
                new PaletteItem("cons", "Constraint", "Common", "uml:Constraint", false, "{c}")
            ]),
        new DiagramDefinition(
            "uml:ActivityDiagram",
            "Activity diagram",
            "uml",
            [
                new PaletteItem("act", "Action", "Control nodes", "uml:Action", false, "A"),
                new PaletteItem("ainit", "Initial Node", "Control nodes", "uml:ActivityInitial", false, "●"),
                new PaletteItem("afinal", "Activity Final", "Control nodes", "uml:ActivityFinal", false, "◉"),
                new PaletteItem("ffinal", "Flow Final", "Control nodes", "uml:FlowFinal", false, "⊗"),
                new PaletteItem("dec", "Decision / Merge", "Control nodes", "uml:Decision", false, "◇"),
                new PaletteItem("fork", "Fork / Join", "Control nodes", "uml:ForkJoin", false, "▬"),
                new PaletteItem("send", "Send Signal", "Events", "uml:SendSignal", false, "▷"),
                new PaletteItem("accept", "Accept Event", "Events", "uml:AcceptEvent", false, "◁"),
                new PaletteItem("time", "Time Event", "Events", "uml:TimeEvent", false, "⌛"),
                new PaletteItem("obj", "Object Node", "Data nodes", "uml:ObjectNode", false, "▭"),
                new PaletteItem("ds", "Data Store", "Data nodes", "uml:DataStore", false, "DS"),
                new PaletteItem("cflow", "Control Flow", "Flows", "uml:ControlFlow", true, "→"),
                new PaletteItem("oflow", "Object Flow", "Flows", "uml:ObjectFlow", true, "⇢"),
                new PaletteItem("vpart", "Vertical Partition", "Partitions", "uml:Partition", false, "▦"),
                new PaletteItem("hpart", "Horizontal Partition", "Partitions", "uml:HorizontalPartition", false, "▤"),
                new PaletteItem("note", "Note", "Common", "uml:Note", false, "N"),
                new PaletteItem("cons", "Constraint", "Common", "uml:Constraint", false, "{c}")
            ]),
        new DiagramDefinition(
            "uml:SequenceDiagram",
            "Sequence diagram",
            "uml",
            [
                new PaletteItem("life", "Lifeline", "Nodes", "uml:Lifeline", false, "L"),
                new PaletteItem("actor", "Actor", "Nodes", "uml:Actor", false, "A"),
                new PaletteItem("exec", "Execution Specification", "Nodes", "uml:ExecutionSpec", false, "▮"),
                new PaletteItem("frag", "Combined Fragment", "Nodes", "uml:CombinedFragment", false, "alt"),
                new PaletteItem("iuse", "Interaction Use", "Nodes", "uml:InteractionUse", false, "ref"),
                new PaletteItem("msg", "Synchronous Message", "Messages", "uml:Message", true, "▶"),
                new PaletteItem("amsg", "Asynchronous Message", "Messages", "uml:AsyncMessage", true, "→"),
                new PaletteItem("rmsg", "Reply / Return Message", "Messages", "uml:ReturnMessage", true, "⇢"),
                new PaletteItem("cmsg", "Create Message", "Messages", "uml:CreateMessage", true, "+→"),
                new PaletteItem("dmsg", "Destroy Message", "Messages", "uml:DestroyMessage", true, "→✕"),
                new PaletteItem("smsg", "Self Message", "Messages", "uml:SelfMessage", true, "↩"),
                new PaletteItem("note", "Note", "Common", "uml:Note", false, "N"),
                new PaletteItem("cons", "Constraint", "Common", "uml:Constraint", false, "{c}")
            ]),
        new DiagramDefinition(
            "uml:StateDiagram",
            "State Machine diagram",
            "uml",
            [
                new PaletteItem("state", "State", "State model", "uml:State", false, "S"),
                new PaletteItem("cstate", "Composite State", "State model", "uml:CompositeState", false, "回"),
                new PaletteItem("trans", "Transition", "State model", "uml:Transition", true, "→"),
                new PaletteItem("init", "Initial State", "State model", "uml:InitialState", false, "●"),
                new PaletteItem("final", "Final State", "State model", "uml:FinalState", false, "◉"),
                new PaletteItem("term", "Terminate", "State model", "uml:Terminate", false, "✕"),
                new PaletteItem("dec", "Choice", "State model", "uml:Decision", false, "◇"),
                new PaletteItem("fork", "Fork / Join", "State model", "uml:ForkJoin", false, "▬"),
                new PaletteItem("shist", "Shallow History", "State model", "uml:ShallowHistory", false, "H"),
                new PaletteItem("dhist", "Deep History", "State model", "uml:DeepHistory", false, "H*"),
                new PaletteItem("entry", "Entry Point", "State model", "uml:EntryPoint", false, "○"),
                new PaletteItem("exit", "Exit Point", "State model", "uml:ExitPoint", false, "⊗"),
                new PaletteItem("note", "Note", "Common", "uml:Note", false, "N"),
                new PaletteItem("cons", "Constraint", "Common", "uml:Constraint", false, "{c}")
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
        "uml:Class" => new SymbolStyle { FillColor = "#FFFFFCE8", StrokeColor = "#FF9C7A2C" },
        "uml:Interface" => new SymbolStyle { FillColor = "#FFEDF5FF", StrokeColor = "#FF3B73B9" },
        "uml:Enum" => new SymbolStyle { FillColor = "#FFF2FAF2", StrokeColor = "#FF3E7B3E" },
        "uml:DataType" => new SymbolStyle { FillColor = "#FFFFFCE8", StrokeColor = "#FF8C6D1F" },
        "uml:Package" => new SymbolStyle { FillColor = "#FFFFF8DC", StrokeColor = "#FFA67C2E" },
        "uml:Note" => new SymbolStyle { FillColor = "#FFFFF9C4", StrokeColor = "#FFC9A227" },
        "uml:Constraint" => new SymbolStyle { FillColor = "#FFF8FAFC", StrokeColor = "#FF64748B", IsDashed = true },
        "uml:UseCase" => new SymbolStyle { FillColor = "#FFFFFCE8", StrokeColor = "#FF9C7A2C" },
        "uml:SystemBoundary" => new SymbolStyle { FillColor = "#18FFF8DC", StrokeColor = "#FF8C6D1F" },
        "uml:Lifeline" => new SymbolStyle { FillColor = "#FFFFFCE8", StrokeColor = "#FF9C7A2C" },
        "uml:Actor" => new SymbolStyle { FillColor = "#FFFFFFFF", StrokeColor = "#FF7C5E1A" },
        "uml:ExecutionSpec" => new SymbolStyle { FillColor = "#FFFFF4C2", StrokeColor = "#FF9C7A2C" },
        "uml:CombinedFragment" => new SymbolStyle { FillColor = "#18FFF8DC", StrokeColor = "#FF8C6D1F" },
        "uml:InteractionUse" => new SymbolStyle { FillColor = "#FFFFFCE8", StrokeColor = "#FF8C6D1F" },
        "uml:Action" => new SymbolStyle { FillColor = "#FFFFFCE8", StrokeColor = "#FF9C7A2C" },
        "uml:Decision" => new SymbolStyle { FillColor = "#FFFFF8DC", StrokeColor = "#FF9C7A2C" },
        "uml:ForkJoin" => new SymbolStyle { FillColor = "#FF7C5E1A", StrokeColor = "#FF5C430D" },
        "uml:SendSignal" or "uml:AcceptEvent" or "uml:TimeEvent" => new SymbolStyle { FillColor = "#FFFFFCE8", StrokeColor = "#FF9C7A2C" },
        "uml:ObjectNode" or "uml:DataStore" => new SymbolStyle { FillColor = "#FFFFF8DC", StrokeColor = "#FF8C6D1F" },
        "uml:Partition" or "uml:HorizontalPartition" => new SymbolStyle
        {
            FillColor = "#DDECF1FA",
            StrokeColor = "#FF8B9BB4",
            TextColor = "#FF1E3A5F"
        },
        "uml:State" or "uml:CompositeState" => new SymbolStyle { FillColor = "#FFFFFCE8", StrokeColor = "#FF9C7A2C" },
        "uml:InitialState" or "uml:ActivityInitial" => new SymbolStyle { FillColor = "#FF8C6D1F", StrokeColor = "#FF6E5312" },
        "uml:FinalState" or "uml:ActivityFinal" or "uml:FlowFinal" or "uml:Terminate"
            or "uml:ShallowHistory" or "uml:DeepHistory" or "uml:EntryPoint" or "uml:ExitPoint" =>
            new SymbolStyle { FillColor = "#FFFFFCE8", StrokeColor = "#FF8C6D1F" },
        _ => new SymbolStyle { FillColor = "#FFFFFCE8", StrokeColor = "#FF9C7A2C" }
    };
}