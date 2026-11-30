using ModelioClone.Core.Diagrams;
using ModelioClone.Core.Modules;

namespace ModelioClone.Modules.Bpmn;

public sealed class BpmnModule : IModelingModule
{
    public string Id => "bpmn";
    public string Name => "BPMN2 Process Modeler";
    public string Version => "6.2.0";

    public IReadOnlyList<string> ElementTypes { get; } =
    [
        "bpmn:Pool", "bpmn:Lane",
        "bpmn:StartEvent", "bpmn:EndEvent",
        "bpmn:Task", "bpmn:UserTask", "bpmn:ServiceTask",
        "bpmn:ExclusiveGateway", "bpmn:ParallelGateway",
        "bpmn:DataObject"
    ];

    public IReadOnlyList<string> RelationTypes { get; } =
    [
        "bpmn:SequenceFlow", "bpmn:MessageFlow", "bpmn:DataAssociation"
    ];

    public IReadOnlyList<DiagramDefinition> Diagrams { get; } =
    [
        new DiagramDefinition(
            "bpmn:ProcessDiagram",
            "BPMN Process Diagram",
            "bpmn",
            [
                new PaletteItem("pool", "Pool", "Containers", "bpmn:Pool", false, "▭"),
                new PaletteItem("lane", "Lane", "Containers", "bpmn:Lane", false, "═"),
                new PaletteItem("start", "Start Event", "Events", "bpmn:StartEvent", false, "○"),
                new PaletteItem("end", "End Event", "Events", "bpmn:EndEvent", false, "◉"),
                new PaletteItem("task", "Task", "Activities", "bpmn:Task", false, "T"),
                new PaletteItem("utask", "User Task", "Activities", "bpmn:UserTask", false, "U"),
                new PaletteItem("stask", "Service Task", "Activities", "bpmn:ServiceTask", false, "⚙"),
                new PaletteItem("xor", "XOR Gateway", "Gateways", "bpmn:ExclusiveGateway", false, "✕"),
                new PaletteItem("and", "AND Gateway", "Gateways", "bpmn:ParallelGateway", false, "+"),
                new PaletteItem("data", "Data Object", "Artifacts", "bpmn:DataObject", false, "D"),
                new PaletteItem("seq", "Sequence Flow", "Flows", "bpmn:SequenceFlow", true, "→"),
                new PaletteItem("msg", "Message Flow", "Flows", "bpmn:MessageFlow", true, "⇢"),
                new PaletteItem("dassoc", "Data Assoc", "Flows", "bpmn:DataAssociation", true, "⋯")
            ])
    ];

    public IReadOnlyList<IAuditRule> AuditRules { get; } =
    [
        new BpmnDisconnectedFlowNodeRule()
    ];

    public SymbolStyle GetDefaultStyle(string elementType) => elementType switch
    {
        "bpmn:StartEvent" => new SymbolStyle { FillColor = "#FFE8F5E9", StrokeColor = "#FF2E7D32" },
        "bpmn:EndEvent" => new SymbolStyle { FillColor = "#FFFFEBEE", StrokeColor = "#FFC62828", StrokeThickness = 2.5 },
        "bpmn:Task" or "bpmn:UserTask" or "bpmn:ServiceTask" => new SymbolStyle { FillColor = "#FFE3F2FD", StrokeColor = "#FF1565C0" },
        "bpmn:ExclusiveGateway" or "bpmn:ParallelGateway" => new SymbolStyle { FillColor = "#FFFFF8E1", StrokeColor = "#FFEF6C00" },
        "bpmn:Pool" or "bpmn:Lane" => new SymbolStyle { FillColor = "#FFF8F9FA", StrokeColor = "#FF455A64" },
        _ => new SymbolStyle { FillColor = "#FFFFFFFF", StrokeColor = "#FF455A64" }
    };
}