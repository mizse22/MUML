namespace ModelioClone.Core.Model;

public sealed class ModelAttribute
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "attribute";
    public string TypeName { get; set; } = "string";
    public VisibilityKind Visibility { get; set; } = VisibilityKind.Private;
    public string Multiplicity { get; set; } = string.Empty;
    public string DefaultValue { get; set; } = string.Empty;
    public bool IsStatic { get; set; }

    public ModelAttribute Clone() => new()
    {
        Id = Guid.NewGuid(),
        Name = Name,
        TypeName = TypeName,
        Visibility = Visibility,
        Multiplicity = Multiplicity,
        DefaultValue = DefaultValue,
        IsStatic = IsStatic
    };

    public string FormatSignature()
    {
        var vis = FormatVisibility(Visibility);
        var mult = string.IsNullOrWhiteSpace(Multiplicity) ? string.Empty : $" [{Multiplicity}]";
        var def = string.IsNullOrWhiteSpace(DefaultValue) ? string.Empty : $" = {DefaultValue}";
        return $"{vis} {Name}: {TypeName}{mult}{def}";
    }

    public static string FormatVisibility(VisibilityKind v) => v switch
    {
        VisibilityKind.Public => "+",
        VisibilityKind.Private => "-",
        VisibilityKind.Protected => "#",
        _ => "~"
    };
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

    public string FormatParameters() =>
        string.Join(", ", Parameters.Select(p => $"{p.Name}: {p.TypeName}"));

    public string FormatSignature()
    {
        var vis = ModelAttribute.FormatVisibility(Visibility);
        return $"{vis} {Name}({FormatParameters()}): {ReturnType}";
    }

    public static List<ModelParameter> ParseParameters(string? raw)
    {
        var list = new List<ModelParameter>();
        if (string.IsNullOrWhiteSpace(raw))
            return list;

        foreach (var token in raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = token.Split(':', StringSplitOptions.TrimEntries);
            if (parts.Length >= 2)
                list.Add(new ModelParameter { Name = parts[0], TypeName = parts[1] });
            else if (parts.Length == 1 && !string.IsNullOrWhiteSpace(parts[0]))
                list.Add(new ModelParameter { Name = parts[0], TypeName = "object" });
        }

        return list;
    }
}