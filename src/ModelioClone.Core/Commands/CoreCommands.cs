using ModelioClone.Core.Diagrams;
using ModelioClone.Core.Model;
using ModelioClone.Core.Project;

namespace ModelioClone.Core.Commands;

public sealed class AddElementCommand(ProjectModel project, Guid parentId, ModelElement element) : IModelCommand
{
    public string Description => $"Add {element.Name}";

    public void Execute() => project.AddElement(parentId, element);

    public void Undo() => project.RemoveElement(element.Id);
}

public sealed class RemoveElementCommand : IModelCommand
{
    private readonly ProjectModel _project;
    private readonly Guid _elementId;
    private ModelElement? _element;
    private Guid _parentId;
    private int _childIndex;
    private List<ModelRelation> _removedRelations = [];
    private List<(Diagram Diagram, List<DiagramNode> Nodes, List<DiagramEdge> Edges)> _removedViews = [];
    private List<Diagram> _removedDiagrams = [];

    public string Description => $"Remove {_element?.Name ?? "Element"}";

    public RemoveElementCommand(ProjectModel project, Guid elementId)
    {
        _project = project;
        _elementId = elementId;
    }

    public void Execute()
    {
        var parent = _project.FindParent(_elementId);
        if (parent is null)
            return;

        _parentId = parent.Id;
        _childIndex = parent.Children.FindIndex(c => c.Id == _elementId);
        _element = parent.Children[_childIndex];

        var subtreeIds = ProjectModel.CollectSubtreeIds(_element);
        _removedRelations = _project.Relations
            .Where(r => subtreeIds.Contains(r.SourceId) || subtreeIds.Contains(r.TargetId))
            .ToList();

        _removedDiagrams = _project.Diagrams
            .Where(d => subtreeIds.Contains(d.OwnerElementId))
            .ToList();

        _removedViews = [];
        foreach (var diagram in _project.Diagrams.Where(d => !_removedDiagrams.Contains(d)))
        {
            var nodes = diagram.Nodes.Where(n => subtreeIds.Contains(n.ElementId)).ToList();
            var nodeIds = nodes.Select(n => n.Id).ToHashSet();
            var relIds = _removedRelations.Select(r => r.Id).ToHashSet();
            var edges = diagram.Edges
                .Where(e => nodeIds.Contains(e.SourceNodeId) || nodeIds.Contains(e.TargetNodeId) || relIds.Contains(e.RelationId))
                .ToList();

            if (nodes.Count > 0 || edges.Count > 0)
                _removedViews.Add((diagram, nodes, edges));
        }

        _project.RemoveElement(_elementId);
    }

    public void Undo()
    {
        if (_element is null)
            return;

        var parent = _project.FindElement(_parentId);
        if (parent is null)
            return;

        var index = Math.Clamp(_childIndex, 0, parent.Children.Count);
        parent.Children.Insert(index, _element);
        _project.Relations.AddRange(_removedRelations);
        _project.Diagrams.AddRange(_removedDiagrams);

        foreach (var (diagram, nodes, edges) in _removedViews)
        {
            diagram.Nodes.AddRange(nodes);
            diagram.Edges.AddRange(edges);
        }
    }
}

public sealed class RenameElementCommand(ModelElement element, string newName) : IModelCommand
{
    private readonly string _oldName = element.Name;

    public string Description => $"Rename {_oldName} to {newName}";

    public void Execute() => element.Name = newName;

    public void Undo() => element.Name = _oldName;
}

public sealed class ChangeElementTypeCommand(
    ModelElement element,
    string newElementType,
    SymbolStyle? newStyle = null,
    IReadOnlyList<DiagramNode>? linkedNodes = null) : IModelCommand
{
    private readonly string _oldType = element.ElementType;
    private readonly List<(DiagramNode Node, SymbolStyle OldStyle)> _oldStyles =
        linkedNodes?.Select(n => (n, n.Style.Clone())).ToList() ?? [];

    public string Description => $"Convert {element.Name} to {newElementType}";

    public void Execute()
    {
        element.ElementType = newElementType;
        if (newStyle is not null)
        {
            foreach (var (node, _) in _oldStyles)
                node.Style = newStyle.Clone();
        }
    }

    public void Undo()
    {
        element.ElementType = _oldType;
        foreach (var (node, oldStyle) in _oldStyles)
            node.Style = oldStyle.Clone();
    }
}

public sealed class AddNodeCommand(Diagram diagram, DiagramNode node) : IModelCommand
{
    public string Description => "Add Diagram Node";

    public void Execute() => diagram.Nodes.Add(node);

    public void Undo() => diagram.Nodes.Remove(node);
}

public sealed class MoveNodeCommand(DiagramNode node, double newX, double newY) : IModelCommand
{
    private readonly double _oldX = node.X;
    private readonly double _oldY = node.Y;

    public string Description => "Move Node";

    public void Execute()
    {
        node.X = newX;
        node.Y = newY;
    }

    public void Undo()
    {
        node.X = _oldX;
        node.Y = _oldY;
    }
}

public sealed class ResizeNodeCommand(DiagramNode node, double newWidth, double newHeight) : IModelCommand
{
    private readonly double _oldWidth = node.Width;
    private readonly double _oldHeight = node.Height;

    public string Description => "Resize Node";

    public void Execute()
    {
        node.Width = newWidth;
        node.Height = newHeight;
    }

    public void Undo()
    {
        node.Width = _oldWidth;
        node.Height = _oldHeight;
    }
}

public sealed class AddRelationCommand(
    ProjectModel project,
    ModelRelation relation,
    Diagram? diagram = null,
    DiagramEdge? edge = null) : IModelCommand
{
    public string Description => $"Add {relation.RelationType}";

    public void Execute()
    {
        project.Relations.Add(relation);
        if (diagram is not null && edge is not null)
            diagram.Edges.Add(edge);
    }

    public void Undo()
    {
        project.Relations.Remove(relation);
        if (diagram is not null && edge is not null)
            diagram.Edges.Remove(edge);
    }
}