namespace ModelioClone.Core.Model;

public sealed class ModelElement
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "Element";
    public string ElementType { get; set; } = "core:Package";
    public string Stereotype { get; set; } = string.Empty;
    public string Documentation { get; set; } = string.Empty;
    public VisibilityKind Visibility { get; set; } = VisibilityKind.Public;
    public bool IsAbstract { get; set; }
    public Guid? ParentId { get; set; }
    public List<ModelElement> Children { get; set; } = [];
    public List<ModelAttribute> Attributes { get; set; } = [];
    public List<ModelOperation> Operations { get; set; } = [];
    public Dictionary<string, string> Properties { get; set; } = [];

    public ModelElement Clone(bool deep = true)
    {
        var copy = new ModelElement
        {
            Id = Guid.NewGuid(),
            Name = Name,
            ElementType = ElementType,
            Stereotype = Stereotype,
            Documentation = Documentation,
            Visibility = Visibility,
            IsAbstract = IsAbstract,
            ParentId = ParentId,
            Attributes = Attributes.Select(a => a.Clone()).ToList(),
            Operations = Operations.Select(o => o.Clone()).ToList(),
            Properties = new Dictionary<string, string>(Properties)
        };

        if (deep)
        {
            foreach (var child in Children)
            {
                var childCopy = child.Clone(true);
                childCopy.ParentId = copy.Id;
                copy.Children.Add(childCopy);
            }
        }

        return copy;
    }
}