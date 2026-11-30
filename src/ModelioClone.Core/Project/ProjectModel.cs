using ModelioClone.Core.Diagrams;
using ModelioClone.Core.Model;

namespace ModelioClone.Core.Project;

public sealed class ProjectModel
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "NewProject";
    public string Description { get; set; } = string.Empty;
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public DateTime ModifiedUtc { get; set; } = DateTime.UtcNow;
    public List<string> EnabledModules { get; set; } = ["uml", "bpmn", "archimate"];
    public ModelElement RootPackage { get; set; } = new()
    {
        Name = "Model",
        ElementType = "uml:Package"
    };
    public List<ModelRelation> Relations { get; set; } = [];
    public List<Diagram> Diagrams { get; set; } = [];

    public IEnumerable<ModelElement> GetAllElements()
    {
        var stack = new Stack<ModelElement>();
        stack.Push(RootPackage);
        while (stack.Count > 0)
        {
            var current = stack.Pop();
            yield return current;
            for (int i = current.Children.Count - 1; i >= 0; i--)
                stack.Push(current.Children[i]);
        }
    }

    public ModelElement? FindElement(Guid id) =>
        GetAllElements().FirstOrDefault(e => e.Id == id);

    public ModelElement? FindParent(Guid elementId) =>
        GetAllElements().FirstOrDefault(e => e.Children.Any(c => c.Id == elementId));

    public ModelRelation? FindRelation(Guid id) =>
        Relations.FirstOrDefault(r => r.Id == id);

    public IEnumerable<ModelRelation> GetRelationsFor(Guid elementId) =>
        Relations.Where(r => r.SourceId == elementId || r.TargetId == elementId);

    public Diagram? FindDiagram(Guid id) =>
        Diagrams.FirstOrDefault(d => d.Id == id);

    public void AddElement(Guid parentId, ModelElement element)
    {
        var parent = FindElement(parentId) ?? RootPackage;
        element.ParentId = parent.Id;
        parent.Children.Add(element);
        ModifiedUtc = DateTime.UtcNow;
    }

    public bool RemoveElement(Guid elementId)
    {
        if (elementId == RootPackage.Id)
            return false;

        var parent = FindParent(elementId);
        if (parent is null)
            return false;

        var target = parent.Children.First(c => c.Id == elementId);
        var removedIds = CollectSubtreeIds(target);

        parent.Children.Remove(target);
        Relations.RemoveAll(r => removedIds.Contains(r.SourceId) || removedIds.Contains(r.TargetId));

        foreach (var diagram in Diagrams)
        {
            var removedNodeIds = diagram.Nodes
                .Where(n => removedIds.Contains(n.ElementId))
                .Select(n => n.Id)
                .ToHashSet();

            diagram.Nodes.RemoveAll(n => removedNodeIds.Contains(n.Id));
            diagram.Edges.RemoveAll(e =>
                removedNodeIds.Contains(e.SourceNodeId) ||
                removedNodeIds.Contains(e.TargetNodeId) ||
                Relations.All(r => r.Id != e.RelationId));
        }

        Diagrams.RemoveAll(d => removedIds.Contains(d.OwnerElementId));
        ModifiedUtc = DateTime.UtcNow;
        return true;
    }

    public ModelElement CreateSibling(Guid elementId)
    {
        var source = FindElement(elementId) ?? throw new InvalidOperationException("Element not found.");
        var parent = FindParent(elementId) ?? RootPackage;
        var baseName = StripTrailingDigits(source.Name);
        var count = parent.Children.Count(c => c.ElementType == source.ElementType);
        var sibling = new ModelElement
        {
            Name = $"{baseName}{count + 1}",
            ElementType = source.ElementType,
            Stereotype = source.Stereotype,
            ParentId = parent.Id
        };
        parent.Children.Add(sibling);
        ModifiedUtc = DateTime.UtcNow;
        return sibling;
    }

    public ModelElement CloneElement(Guid elementId)
    {
        var source = FindElement(elementId) ?? throw new InvalidOperationException("Element not found.");
        var parent = FindParent(elementId) ?? RootPackage;
        var clone = source.Clone(true);
        clone.ParentId = parent.Id;
        parent.Children.Add(clone);
        ModifiedUtc = DateTime.UtcNow;
        return clone;
    }

    public static HashSet<Guid> CollectSubtreeIds(ModelElement root)
    {
        var ids = new HashSet<Guid>();
        var stack = new Stack<ModelElement>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var item = stack.Pop();
            ids.Add(item.Id);
            foreach (var child in item.Children)
                stack.Push(child);
        }
        return ids;
    }

    private static string StripTrailingDigits(string value)
    {
        var trimmed = value.TrimEnd("0123456789".ToCharArray());
        return string.IsNullOrEmpty(trimmed) ? value : trimmed;
    }
}