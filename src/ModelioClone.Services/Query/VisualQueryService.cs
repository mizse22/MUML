using System.Text.RegularExpressions;
using ModelioClone.Core.Model;
using ModelioClone.Core.Project;

namespace ModelioClone.Services.Query;

public sealed class VisualQueryFilter
{
    public string? ElementType { get; set; }
    public string? NamePattern { get; set; }
    public bool UseRegex { get; set; }
    public string? Stereotype { get; set; }
    public string? PropertyKey { get; set; }
    public string? PropertyValue { get; set; }
    public string? RelationType { get; set; }
    public int? MinAttributes { get; set; }
    public int? MinOperations { get; set; }
}

public sealed class VisualQueryService
{
    public IReadOnlyList<ModelElement> Execute(ProjectModel project, VisualQueryFilter filter)
    {
        Regex? regex = null;
        if (filter.UseRegex && !string.IsNullOrWhiteSpace(filter.NamePattern))
            regex = new Regex(filter.NamePattern, RegexOptions.IgnoreCase | RegexOptions.Compiled);

        return project.GetAllElements().Where(e => Matches(project, e, filter, regex)).ToList();
    }

    private static bool Matches(ProjectModel project, ModelElement e, VisualQueryFilter f, Regex? regex)
    {
        if (!string.IsNullOrWhiteSpace(f.ElementType) &&
            !e.ElementType.Contains(f.ElementType, StringComparison.OrdinalIgnoreCase))
            return false;

        if (!string.IsNullOrWhiteSpace(f.NamePattern))
        {
            if (regex is not null)
            {
                if (!regex.IsMatch(e.Name))
                    return false;
            }
            else if (!e.Name.Contains(f.NamePattern, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        if (!string.IsNullOrWhiteSpace(f.Stereotype) &&
            !e.Stereotype.Contains(f.Stereotype, StringComparison.OrdinalIgnoreCase))
            return false;

        if (!string.IsNullOrWhiteSpace(f.PropertyKey))
        {
            if (!e.Properties.TryGetValue(f.PropertyKey, out var val))
                return false;
            if (!string.IsNullOrWhiteSpace(f.PropertyValue) &&
                !val.Contains(f.PropertyValue, StringComparison.OrdinalIgnoreCase))
                return false;
        }

        if (!string.IsNullOrWhiteSpace(f.RelationType))
        {
            var hasRel = project.GetRelationsFor(e.Id)
                .Any(r => r.RelationType.Contains(f.RelationType, StringComparison.OrdinalIgnoreCase));
            if (!hasRel)
                return false;
        }

        if (f.MinAttributes.HasValue && e.Attributes.Count < f.MinAttributes.Value)
            return false;

        if (f.MinOperations.HasValue && e.Operations.Count < f.MinOperations.Value)
            return false;

        return true;
    }
}