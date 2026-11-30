namespace ModelioClone.Core.Model;

public enum NavigabilityKind
{
    None,
    SourceToTarget,
    TargetToSource,
    Bidirectional
}

public sealed class ModelRelation
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;
    public string RelationType { get; set; } = "uml:Association";
    public Guid SourceId { get; set; }
    public Guid TargetId { get; set; }
    public string SourceRole { get; set; } = string.Empty;
    public string TargetRole { get; set; } = string.Empty;
    public VisibilityKind SourceVisibility { get; set; } = VisibilityKind.Public;
    public VisibilityKind TargetVisibility { get; set; } = VisibilityKind.Public;
    public string SourceMultiplicity { get; set; } = string.Empty;
    public string TargetMultiplicity { get; set; } = string.Empty;
    public NavigabilityKind Navigability { get; set; } = NavigabilityKind.SourceToTarget;
    public string Stereotype { get; set; } = string.Empty;
    public Dictionary<string, string> Properties { get; set; } = [];
}