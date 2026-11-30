using ModelioClone.Core.Diagrams;

namespace ModelioClone.Core.Modules;

public sealed class ModuleRegistry
{
    private readonly Dictionary<string, IModelingModule> _modules = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyCollection<IModelingModule> Modules => _modules.Values;

    public void Register(IModelingModule module) => _modules[module.Id] = module;

    public IModelingModule? GetModule(string id) =>
        _modules.TryGetValue(id, out var module) ? module : null;

    public IEnumerable<DiagramDefinition> GetDiagrams(IEnumerable<string> enabledModuleIds)
    {
        var enabled = enabledModuleIds.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return _modules.Values
            .Where(m => enabled.Contains(m.Id))
            .SelectMany(m => m.Diagrams);
    }

    public DiagramDefinition? FindDiagramDefinition(string diagramType) =>
        _modules.Values
            .SelectMany(m => m.Diagrams)
            .FirstOrDefault(d => string.Equals(d.DiagramType, diagramType, StringComparison.OrdinalIgnoreCase));

    public IEnumerable<IAuditRule> GetAuditRules(IEnumerable<string> enabledModuleIds)
    {
        var enabled = enabledModuleIds.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return _modules.Values
            .Where(m => enabled.Contains(m.Id))
            .SelectMany(m => m.AuditRules);
    }

    public SymbolStyle GetDefaultStyle(string elementType)
    {
        foreach (var module in _modules.Values)
        {
            if (module.ElementTypes.Contains(elementType, StringComparer.OrdinalIgnoreCase))
                return module.GetDefaultStyle(elementType);
        }
        return new SymbolStyle();
    }
}