using ModelioClone.Core.Modules;
using ModelioClone.Core.Project;

namespace ModelioClone.Modules.Archimate;

public sealed class ArchimateIsolatedElementRule : IAuditRule
{
    public string RuleId => "ARCHI001";
    public string Name => "Isolated ArchiMate element";

    public IEnumerable<AuditIssue> Evaluate(ProjectModel project)
    {
        foreach (var elem in project.GetAllElements().Where(e => e.ElementType.StartsWith("archimate:")))
        {
            if (!project.GetRelationsFor(elem.Id).Any())
            {
                yield return new AuditIssue(
                    RuleId,
                    AuditSeverity.Info,
                    $"ArchiMate element '{elem.Name}' has no relationships.",
                    elem.Id);
            }
        }
    }
}