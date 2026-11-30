using ModelioClone.Core.Diagrams;
using ModelioClone.Core.Project;

namespace ModelioClone.Core.Commands;

public sealed class RenameDiagramCommand(Diagram diagram, string newName) : IModelCommand
{
    private readonly string _oldName = diagram.Name;

    public string Description => $"Rename Diagram to {newName}";

    public void Execute() => diagram.Name = newName;

    public void Undo() => diagram.Name = _oldName;
}

public sealed class RemoveDiagramCommand(ProjectModel project, Diagram diagram) : IModelCommand
{
    private int _index = -1;

    public string Description => $"Delete Diagram {diagram.Name}";

    public void Execute()
    {
        _index = project.Diagrams.IndexOf(diagram);
        if (_index >= 0)
            project.Diagrams.RemoveAt(_index);
    }

    public void Undo()
    {
        if (_index < 0 || project.Diagrams.Contains(diagram))
            return;

        project.Diagrams.Insert(Math.Clamp(_index, 0, project.Diagrams.Count), diagram);
    }
}