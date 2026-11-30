namespace ModelioClone.Core.Model;

public sealed class ModelAttribute
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "attribute";
    public string TypeName { get; set; } = "string";
    public VisibilityKind Visibility { get; set; } = VisibilityKind.Private;
    public string DefaultValue { get; set; } = string.Empty;
    public bool IsStatic { get; set; }

    public ModelAttribute Clone() => new()
    {
        Id = Guid.NewGuid(),
        Name = Name,
        TypeName = TypeName,
        Visibility = Visibility,
        DefaultValue = DefaultValue,
        IsStatic = IsStatic
    };

    public string FormatSignature()
    {
        var vis = Visibility switch
        {
            VisibilityKind.Public => "+",
            VisibilityKind.Private => "-",
            VisibilityKind.Protected => "#",
            _ => "~"
        };
        var def = string.IsNullOrWhiteSpace(DefaultValue) ? string.Empty : $" = {DefaultValue}";
        return $"{vis} {Name}: {TypeName}{def}";
    }
}

public sealed class ModelParameter
{
    public string Name { get; set; } = "arg";
    public string TypeName { get; set; } = "object";

    public ModelParameter Clone() => new()
    {
        Name = Name,
        TypeName = TypeName
    };
}

public sealed class ModelOperation
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "operation";
    public string ReturnType { get; set; } = "void";
    public VisibilityKind Visibility { get; set; } = VisibilityKind.Public;
    public bool IsStatic { get; set; }
    public bool IsAbstract { get; set; }
    public List<ModelParameter> Parameters { get; set; } = [];

    public ModelOperation Clone() => new()
    {
        Id = Guid.NewGuid(),
        Name = Name,
        ReturnType = ReturnType,
        Visibility = Visibility,
        IsStatic = IsStatic,
        IsAbstract = IsAbstract,
        Parameters = Parameters.Select(p => p.Clone()).ToList()
    };

    public string FormatSignature()
    {
        var vis = Visibility switch
        {
            VisibilityKind.Public => "+",
            VisibilityKind.Private => "-",
            VisibilityKind.Protected => "#",
            _ => "~"
        };
        var args = string.Join(", ", Parameters.Select(p => $"{p.Name}: {p.TypeName}"));
        return $"{vis} {Name}({args}): {ReturnType}";
    }
}