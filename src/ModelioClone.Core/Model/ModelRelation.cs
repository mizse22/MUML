namespace ModelioClone.Core.Model;

public sealed class ModelRelation
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;
    public string RelationType { get; set; } = "uml:Association";
    public Guid SourceId { get; set; }
    public Guid TargetId { get; set; }
    public string SourceMultiplicity { get; set; } = string.Empty;
    public string TargetMultiplicity { get; set; } = string.Empty;
    public string Stereotype { get; set; } = string.Empty;
    public Dictionary<string, string> Properties { get; set; } = [];
}