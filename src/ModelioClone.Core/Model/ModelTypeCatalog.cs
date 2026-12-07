using ModelioClone.Core.Project;

namespace ModelioClone.Core.Model;

public static class ModelTypeCatalog
{
    public static readonly string[] BuiltInTypes =
    [
        "int",
        "long",
        "double",
        "decimal",
        "bool",
        "string",
        "DateTime",
        "Guid",
        "void"
    ];

    public static IReadOnlyList<string> GetAvailableTypes(ProjectModel? project, bool includeVoid = false)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);

        foreach (var t in BuiltInTypes)
        {
            if (!includeVoid && t == "void")
                continue;
            set.Add(t);
        }

        if (project is not null)
        {
            foreach (var elem in project.GetAllElements())
            {
                if (elem.ElementType is "uml:Class" or "uml:Interface" or "uml:Enum" or "uml:DataType" &&
                    !string.IsNullOrWhiteSpace(elem.Name))
                {
                    set.Add(elem.Name.Trim());
                }
            }
        }

        return set.ToList();
    }

    public static bool IsValidType(ProjectModel? project, string? typeName, bool allowVoid = false, bool allowEmpty = false)
    {
        var candidate = (typeName ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(candidate))
            return allowEmpty;

        if (!allowVoid && string.Equals(candidate, "void", StringComparison.OrdinalIgnoreCase))
            return false;

        return GetAvailableTypes(project, includeVoid: allowVoid)
            .Any(t => string.Equals(t, candidate, StringComparison.Ordinal));
    }
}