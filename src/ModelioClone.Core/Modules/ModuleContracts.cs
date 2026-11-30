using ModelioClone.Core.Diagrams;
using ModelioClone.Core.Project;

namespace ModelioClone.Core.Modules;

public enum AuditSeverity
{
    Info,
    Warning,
    Error
}

public sealed record AuditIssue(
    string RuleId,
    AuditSeverity Severity,
    string Message,
    Guid? ElementId = null);

public interface IAuditRule
{
    string RuleId { get; }
    string Name { get; }
    IEnumerable<AuditIssue> Evaluate(ProjectModel project);
}

public sealed record PaletteItem(
    string Id,
    string Label,
    string Category,
    string TargetType,
    bool IsRelation,
    string IconGlyph);

public sealed record DiagramDefinition(
    string DiagramType,
    string DisplayName,
    string ModuleId,
    IReadOnlyList<PaletteItem> Palette);

public interface IModelingModule
{
    string Id { get; }
    string Name { get; }
    string Version { get; }
    IReadOnlyList<string> ElementTypes { get; }
    IReadOnlyList<string> RelationTypes { get; }
    IReadOnlyList<DiagramDefinition> Diagrams { get; }
    IReadOnlyList<IAuditRule> AuditRules { get; }
    SymbolStyle GetDefaultStyle(string elementType);
}