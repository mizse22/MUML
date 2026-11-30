using ModelioClone.Core.Modules;
using ModelioClone.Core.Project;

namespace ModelioClone.Modules.Bpmn;

public sealed class BpmnDisconnectedFlowNodeRule : IAuditRule
{
    public string RuleId => "BPMN001";
    public string Name => "Disconnected BPMN flow node";

    public IEnumerable<AuditIssue> Evaluate(ProjectModel project)
    {
        foreach (var elem in project.GetAllElements().Where(e => e.ElementType.StartsWith("bpmn:")))
        {
            if (elem.ElementType is "bpmn:Pool" or "bpmn:Lane")
                continue;

            var incoming = project.Relations.Count(r => r.TargetId == elem.Id);
            var outgoing = project.Relations.Count(r => r.SourceId == elem.Id);

            if (elem.ElementType == "bpmn:StartEvent" && outgoing == 0)
            {
                yield return new AuditIssue(
                    RuleId,
                    AuditSeverity.Warning,
                    $"BPMN StartEvent '{elem.Name}' has no outgoing flow.",
                    elem.Id);
            }
            else if (elem.ElementType == "bpmn:EndEvent" && incoming == 0)
            {
                yield return new AuditIssue(
                    RuleId,
                    AuditSeverity.Warning,
                    $"BPMN EndEvent '{elem.Name}' has no incoming flow.",
                    elem.Id);
            }
            else if (elem.ElementType is "bpmn:Task" or "bpmn:UserTask" or "bpmn:ServiceTask" or "bpmn:ExclusiveGateway" or "bpmn:ParallelGateway"
                     && (incoming == 0 || outgoing == 0))
            {
                yield return new AuditIssue(
                    RuleId,
                    AuditSeverity.Warning,
                    $"BPMN node '{elem.Name}' should have both incoming and outgoing flows.",
                    elem.Id);
            }
        }
    }
}