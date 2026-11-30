using ModelioClone.Core.Model;
using ModelioClone.Core.Modules;
using ModelioClone.Core.Project;

namespace ModelioClone.Modules.Uml;

public sealed class DuplicateSiblingNameRule : IAuditRule
{
    public string RuleId => "UML001";
    public string Name => "Duplicate element name in same container";

    public IEnumerable<AuditIssue> Evaluate(ProjectModel project)
    {
        foreach (var container in project.GetAllElements())
        {
            var duplicates = container.Children
                .GroupBy(c => c.Name.Trim(), StringComparer.OrdinalIgnoreCase)
                .Where(g => !string.IsNullOrEmpty(g.Key) && g.Count() > 1);

            foreach (var group in duplicates)
            {
                foreach (var elem in group)
                {
                    yield return new AuditIssue(
                        RuleId,
                        AuditSeverity.Error,
                        $"Duplicate name '{elem.Name}' inside '{container.Name}'.",
                        elem.Id);
                }
            }
        }
    }
}

public sealed class CircularInheritanceRule : IAuditRule
{
    public string RuleId => "UML002";
    public string Name => "Circular inheritance detected";

    public IEnumerable<AuditIssue> Evaluate(ProjectModel project)
    {
        var inheritance = project.Relations
            .Where(r => r.RelationType is "uml:Generalization" or "uml:Realization")
            .GroupBy(r => r.SourceId)
            .ToDictionary(g => g.Key, g => g.Select(r => r.TargetId).ToList());

        var reported = new HashSet<Guid>();

        foreach (var startId in inheritance.Keys)
        {
            var visited = new HashSet<Guid>();
            var stack = new Stack<Guid>();
            stack.Push(startId);

            while (stack.Count > 0)
            {
                var current = stack.Pop();
                if (!inheritance.TryGetValue(current, out var parents))
                    continue;

                foreach (var parentId in parents)
                {
                    if (parentId == startId && reported.Add(startId))
                    {
                        var elem = project.FindElement(startId);
                        yield return new AuditIssue(
                            RuleId,
                            AuditSeverity.Error,
                            $"Circular inheritance involving '{elem?.Name ?? startId.ToString()}'.",
                            startId);
                        break;
                    }

                    if (visited.Add(parentId))
                        stack.Push(parentId);
                }
            }
        }
    }
}

public sealed class EmptyNameOrTypeRule : IAuditRule
{
    public string RuleId => "UML003";
    public string Name => "Missing name or member type";

    public IEnumerable<AuditIssue> Evaluate(ProjectModel project)
    {
        foreach (var elem in project.GetAllElements())
        {
            if (string.IsNullOrWhiteSpace(elem.Name))
            {
                yield return new AuditIssue(
                    RuleId,
                    AuditSeverity.Warning,
                    $"Element of type '{elem.ElementType}' has no name.",
                    elem.Id);
            }

            foreach (var attr in elem.Attributes.Where(a => string.IsNullOrWhiteSpace(a.TypeName)))
            {
                yield return new AuditIssue(
                    RuleId,
                    AuditSeverity.Warning,
                    $"Attribute '{attr.Name}' on '{elem.Name}' has no type.",
                    elem.Id);
            }

            foreach (var op in elem.Operations.Where(o => string.IsNullOrWhiteSpace(o.ReturnType)))
            {
                yield return new AuditIssue(
                    RuleId,
                    AuditSeverity.Warning,
                    $"Operation '{op.Name}' on '{elem.Name}' has no return type.",
                    elem.Id);
            }
        }
    }
}