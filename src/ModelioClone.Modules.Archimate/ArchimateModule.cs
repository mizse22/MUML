using ModelioClone.Core.Diagrams;
using ModelioClone.Core.Modules;

namespace ModelioClone.Modules.Archimate;

public sealed class ArchimateModule : IModelingModule
{
    public string Id => "archimate";
    public string Name => "ArchiMate Enterprise Architecture";
    public string Version => "6.2.0";

    public IReadOnlyList<string> ElementTypes { get; } =
    [
        "archimate:BusinessActor", "archimate:BusinessProcess", "archimate:BusinessService",
        "archimate:ApplicationComponent", "archimate:ApplicationService", "archimate:DataObject",
        "archimate:Node", "archimate:Device", "archimate:SystemSoftware"
    ];

    public IReadOnlyList<string> RelationTypes { get; } =
    [
        "archimate:Serving", "archimate:Realization", "archimate:Flow",
        "archimate:Assignment", "archimate:Triggering", "archimate:Association"
    ];

    public IReadOnlyList<DiagramDefinition> Diagrams { get; } =
    [
        new DiagramDefinition(
            "archimate:View",
            "ArchiMate Architecture View",
            "archimate",
            [
                new PaletteItem("ba", "Business Actor", "Business", "archimate:BusinessActor", false, "BA"),
                new PaletteItem("bp", "Business Process", "Business", "archimate:BusinessProcess", false, "BP"),
                new PaletteItem("bs", "Business Service", "Business", "archimate:BusinessService", false, "BS"),
                new PaletteItem("ac", "App Component", "Application", "archimate:ApplicationComponent", false, "AC"),
                new PaletteItem("as", "App Service", "Application", "archimate:ApplicationService", false, "AS"),
                new PaletteItem("do", "Data Object", "Application", "archimate:DataObject", false, "DO"),
                new PaletteItem("node", "Tech Node", "Technology", "archimate:Node", false, "TN"),
                new PaletteItem("dev", "Device", "Technology", "archimate:Device", false, "DV"),
                new PaletteItem("sw", "System Software", "Technology", "archimate:SystemSoftware", false, "SW"),
                new PaletteItem("srv", "Serving", "Links", "archimate:Serving", true, "→"),
                new PaletteItem("real", "Realization", "Links", "archimate:Realization", true, "⇢"),
                new PaletteItem("flow", "Flow", "Links", "archimate:Flow", true, "⇒"),
                new PaletteItem("trig", "Triggering", "Links", "archimate:Triggering", true, "▸"),
                new PaletteItem("asgn", "Assignment", "Links", "archimate:Assignment", true, "•→")
            ])
    ];

    public IReadOnlyList<IAuditRule> AuditRules { get; } =
    [
        new ArchimateIsolatedElementRule()
    ];

    public SymbolStyle GetDefaultStyle(string elementType)
    {
        if (elementType.StartsWith("archimate:Business"))
            return new SymbolStyle { FillColor = "#FFFFFFB5", StrokeColor = "#FF9E8C26" };
        if (elementType.StartsWith("archimate:Application") || elementType == "archimate:DataObject")
            return new SymbolStyle { FillColor = "#FFB5FFFF", StrokeColor = "#FF1976D2" };
        return new SymbolStyle { FillColor = "#FFC9E7B7", StrokeColor = "#FF388E3C" };
    }
}