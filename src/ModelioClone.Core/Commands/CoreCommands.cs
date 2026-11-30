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

    public string Description => $"Delete {_element?.Name ?? "Element"}";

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

public sealed class RemoveNodeCommand(Diagram diagram, DiagramNode node) : IModelCommand
{
    private List<DiagramEdge> _removedEdges = [];

    public string Description => "Mask Node from Diagram";

    public void Execute()
    {
        _removedEdges = diagram.Edges
            .Where(e => e.SourceNodeId == node.Id || e.TargetNodeId == node.Id)
            .ToList();
        diagram.Edges.RemoveAll(e => _removedEdges.Contains(e));
        diagram.Nodes.Remove(node);
    }

    public void Undo()
    {
        if (!diagram.Nodes.Contains(node))
            diagram.Nodes.Add(node);
        foreach (var edge in _removedEdges)
        {
            if (!diagram.Edges.Contains(edge))
                diagram.Edges.Add(edge);
        }
    }
}

public sealed class RemoveEdgeCommand(Diagram diagram, DiagramEdge edge) : IModelCommand
{
    public string Description => "Mask Link from Diagram";

    public void Execute() => diagram.Edges.Remove(edge);

    public void Undo()
    {
        if (!diagram.Edges.Contains(edge))
            diagram.Edges.Add(edge);
    }
}

public sealed class RemoveRelationCommand(ProjectModel project, ModelRelation relation) : IModelCommand
{
    private List<(Diagram Diagram, List<DiagramEdge> Edges)> _removedEdges = [];

    public string Description => $"Delete {relation.RelationType}";

    public void Execute()
    {
        _removedEdges = [];
        foreach (var diagram in project.Diagrams)
        {
            var matches = diagram.Edges.Where(e => e.RelationId == relation.Id).ToList();
            if (matches.Count > 0)
            {
                _removedEdges.Add((diagram, matches));
                diagram.Edges.RemoveAll(e => matches.Contains(e));
            }
        }
        project.Relations.Remove(relation);
    }

    public void Undo()
    {
        if (!project.Relations.Contains(relation))
            project.Relations.Add(relation);

        foreach (var (diagram, edges) in _removedEdges)
        {
            foreach (var edge in edges)
            {
                if (!diagram.Edges.Contains(edge))
                    diagram.Edges.Add(edge);
            }
        }
    }
}

public sealed class UpdateRelationCommand(
    ModelRelation relation,
    string name,
    string stereotype,
    string sourceRole,
    string sourceMultiplicity,
    VisibilityKind sourceVisibility,
    string targetRole,
    string targetMultiplicity,
    VisibilityKind targetVisibility,
    NavigabilityKind navigability) : IModelCommand
{
    private readonly string _oldName = relation.Name;
    private readonly string _oldStereo = relation.Stereotype;
    private readonly string _oldSrcRole = relation.SourceRole;
    private readonly string _oldSrcMult = relation.SourceMultiplicity;
    private readonly VisibilityKind _oldSrcVis = relation.SourceVisibility;
    private readonly string _oldDstRole = relation.TargetRole;
    private readonly string _oldDstMult = relation.TargetMultiplicity;
    private readonly VisibilityKind _oldDstVis = relation.TargetVisibility;
    private readonly NavigabilityKind _oldNav = relation.Navigability;

    public string Description => "Update Relation";

    public void Execute()
    {
        relation.Name = name;
        relation.Stereotype = stereotype;
        relation.SourceRole = sourceRole;
        relation.SourceMultiplicity = sourceMultiplicity;
        relation.SourceVisibility = sourceVisibility;
        relation.TargetRole = targetRole;
        relation.TargetMultiplicity = targetMultiplicity;
        relation.TargetVisibility = targetVisibility;
        relation.Navigability = navigability;
    }

    public void Undo()
    {
        relation.Name = _oldName;
        relation.Stereotype = _oldStereo;
        relation.SourceRole = _oldSrcRole;
        relation.SourceMultiplicity = _oldSrcMult;
        relation.SourceVisibility = _oldSrcVis;
        relation.TargetRole = _oldDstRole;
        relation.TargetMultiplicity = _oldDstMult;
        relation.TargetVisibility = _oldDstVis;
        relation.Navigability = _oldNav;
    }
}

public sealed class UpdateEdgeRoutingCommand(
    DiagramEdge edge,
    bool isOrthogonal,
    List<DiagramPoint> newWaypoints) : IModelCommand
{
    private readonly bool _oldOrthogonal = edge.IsOrthogonal;
    private readonly List<DiagramPoint> _oldWaypoints = edge.Waypoints.Select(p => p.Clone()).ToList();
    private readonly List<DiagramPoint> _newWaypoints = newWaypoints.Select(p => p.Clone()).ToList();

    public string Description => "Update Link Routing";

    public void Execute()
    {
        edge.IsOrthogonal = isOrthogonal;
        edge.Waypoints = _newWaypoints.Select(p => p.Clone()).ToList();
    }

    public void Undo()
    {
        edge.IsOrthogonal = _oldOrthogonal;
        edge.Waypoints = _oldWaypoints.Select(p => p.Clone()).ToList();
    }
}

public sealed class AddDiagramCommand(ProjectModel project, Diagram diagram) : IModelCommand
{
    public string Description => $"Create Diagram {diagram.Name}";

    public void Execute() => project.Diagrams.Add(diagram);

    public void Undo() => project.Diagrams.Remove(diagram);
}

public sealed class RenameElementCommand(ModelElement element, string newName) : IModelCommand
{
    private readonly string _oldName = element.Name;

    public string Description => $"Rename {_oldName} to {newName}";

    public void Execute() => element.Name = newName;

    public void Undo() => element.Name = _oldName;
}

public sealed class UpdateMetadataCommand(
    ModelElement element,
    string stereotype,
    bool isAbstract,
    string documentation) : IModelCommand
{
    private readonly string _oldStereotype = element.Stereotype;
    private readonly bool _oldIsAbstract = element.IsAbstract;
    private readonly string _oldDocumentation = element.Documentation;

    public string Description => $"Update {element.Name} metadata";

    public void Execute()
    {
        element.Stereotype = stereotype;
        element.IsAbstract = isAbstract;
        element.Documentation = documentation;
    }

    public void Undo()
    {
        element.Stereotype = _oldStereotype;
        element.IsAbstract = _oldIsAbstract;
        element.Documentation = _oldDocumentation;
    }
}

public sealed class AddAttributeCommand(ModelElement element, ModelAttribute attribute) : IModelCommand
{
    public string Description => $"Add attribute {attribute.Name}";

    public void Execute() => element.Attributes.Add(attribute);

    public void Undo() => element.Attributes.Remove(attribute);
}

public sealed class UpdateAttributeCommand(
    ModelAttribute target,
    string name,
    string typeName,
    VisibilityKind visibility,
    string multiplicity,
    bool isStatic) : IModelCommand
{
    private readonly string _oldName = target.Name;
    private readonly string _oldType = target.TypeName;
    private readonly VisibilityKind _oldVis = target.Visibility;
    private readonly string _oldMult = target.Multiplicity;
    private readonly bool _oldStatic = target.IsStatic;

    public string Description => $"Update attribute {name}";

    public void Execute()
    {
        target.Name = name;
        target.TypeName = typeName;
        target.Visibility = visibility;
        target.Multiplicity = multiplicity;
        target.IsStatic = isStatic;
    }

    public void Undo()
    {
        target.Name = _oldName;
        target.TypeName = _oldType;
        target.Visibility = _oldVis;
        target.Multiplicity = _oldMult;
        target.IsStatic = _oldStatic;
    }
}

public sealed class RemoveAttributeCommand(ModelElement element, ModelAttribute attribute) : IModelCommand
{
    private int _index;

    public string Description => $"Remove attribute {attribute.Name}";

    public void Execute()
    {
        _index = element.Attributes.IndexOf(attribute);
        if (_index >= 0)
            element.Attributes.RemoveAt(_index);
    }

    public void Undo()
    {
        if (!element.Attributes.Contains(attribute))
            element.Attributes.Insert(Math.Clamp(_index, 0, element.Attributes.Count), attribute);
    }
}

public sealed class AddOperationCommand(ModelElement element, ModelOperation operation) : IModelCommand
{
    public string Description => $"Add operation {operation.Name}";

    public void Execute() => element.Operations.Add(operation);

    public void Undo() => element.Operations.Remove(operation);
}

public sealed class UpdateOperationCommand(
    ModelOperation target,
    string name,
    string returnType,
    VisibilityKind visibility,
    List<ModelParameter> parameters,
    bool isStatic,
    bool isAbstract) : IModelCommand
{
    private readonly string _oldName = target.Name;
    private readonly string _oldRet = target.ReturnType;
    private readonly VisibilityKind _oldVis = target.Visibility;
    private readonly List<ModelParameter> _oldParams = target.Parameters.Select(p => p.Clone()).ToList();
    private readonly bool _oldStatic = target.IsStatic;
    private readonly bool _oldAbstract = target.IsAbstract;
    private readonly List<ModelParameter> _newParams = parameters.Select(p => p.Clone()).ToList();

    public string Description => $"Update operation {name}";

    public void Execute()
    {
        target.Name = name;
        target.ReturnType = returnType;
        target.Visibility = visibility;
        target.Parameters = _newParams.Select(p => p.Clone()).ToList();
        target.IsStatic = isStatic;
        target.IsAbstract = isAbstract;
    }

    public void Undo()
    {
        target.Name = _oldName;
        target.ReturnType = _oldRet;
        target.Visibility = _oldVis;
        target.Parameters = _oldParams.Select(p => p.Clone()).ToList();
        target.IsStatic = _oldStatic;
        target.IsAbstract = _oldAbstract;
    }
}

public sealed class RemoveOperationCommand(ModelElement element, ModelOperation operation) : IModelCommand
{
    private int _index;

    public string Description => $"Remove operation {operation.Name}";

    public void Execute()
    {
        _index = element.Operations.IndexOf(operation);
        if (_index >= 0)
            element.Operations.RemoveAt(_index);
    }

    public void Undo()
    {
        if (!element.Operations.Contains(operation))
            element.Operations.Insert(Math.Clamp(_index, 0, element.Operations.Count), operation);
    }
}

public sealed class UpdateSymbolStyleCommand(DiagramNode node, SymbolStyle newStyle) : IModelCommand
{
    private readonly SymbolStyle _oldStyle = node.Style.Clone();
    private readonly SymbolStyle _newStyle = newStyle.Clone();

    public string Description => "Update Symbol Style";

    public void Execute() => node.Style = _newStyle.Clone();

    public void Undo() => node.Style = _oldStyle.Clone();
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