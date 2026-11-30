using ModelioClone.Core.Modules;
using ModelioClone.Core.Project;

namespace ModelioClone.Services.Audit;

public sealed class AuditService(ModuleRegistry registry)
{
    public IReadOnlyList<AuditIssue> RunAudit(ProjectModel project)
    {
        var issues = new List<AuditIssue>();
        foreach (var rule in registry.GetAuditRules(project.EnabledModules))
            issues.AddRange(rule.Evaluate(project));
        return issues;
    }
}
