using System.Text;
using IronPython.Hosting;
using Microsoft.Scripting.Hosting;
using ModelioClone.Core.Commands;
using ModelioClone.Core.Model;
using ModelioClone.Core.Modules;
using ModelioClone.Core.Project;
using ModelioClone.Services.Layout;

namespace ModelioClone.Services.Scripting;

public sealed record ScriptResult(bool Success, string Output, string Error);

public sealed class ModelingScriptApi(
    ProjectModel project,
    CommandManager commands,
    ModuleRegistry registry,
    AutoLayoutService layoutService)
{
    public ProjectModel Project => project;

    public List<ModelElement> find_by_type(string elementType) =>
        project.GetAllElements()
            .Where(e => e.ElementType.Contains(elementType, StringComparison.OrdinalIgnoreCase))
            .ToList();

    public ModelElement? find_by_name(string name) =>
        project.GetAllElements()
            .FirstOrDefault(e => string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase));

    public ModelElement create_element(string name, string elementType = "uml:Class", ModelElement? parent = null)
    {
        var elem = new ModelElement { Name = name, ElementType = elementType };
        var parentId = parent?.Id ?? project.RootPackage.Id;
        commands.Execute(new AddElementCommand(project, parentId, elem));
        return elem;
    }

    public void rename(ModelElement element, string newName) =>
        commands.Execute(new RenameElementCommand(element, newName));

    public void auto_layout(string diagramName)
    {
        var diagram = project.Diagrams.FirstOrDefault(d =>
            string.Equals(d.Name, diagramName, StringComparison.OrdinalIgnoreCase));
        if (diagram is not null)
            commands.Execute(layoutService.CreateLayoutCommand(diagram, LayoutMode.HierarchicalTree));
    }

    public List<string> list_modules() =>
        registry.Modules.Select(m => $"{m.Id} ({m.Name})").ToList();
}

public sealed class PythonScriptingService
{
    private readonly ScriptEngine _engine = Python.CreateEngine();

    public ScriptResult Execute(
        string code,
        ProjectModel project,
        CommandManager commands,
        ModuleRegistry registry,
        AutoLayoutService layoutService)
    {
        using var outStream = new MemoryStream();
        using var errStream = new MemoryStream();
        _engine.Runtime.IO.SetOutput(outStream, Encoding.UTF8);
        _engine.Runtime.IO.SetErrorOutput(errStream, Encoding.UTF8);

        var scope = _engine.CreateScope();
        var api = new ModelingScriptApi(project, commands, registry, layoutService);
        scope.SetVariable("model", api);
        scope.SetVariable("project", project);

        try
        {
            _engine.Execute(code, scope);
            var output = Encoding.UTF8.GetString(outStream.ToArray());
            var error = Encoding.UTF8.GetString(errStream.ToArray());
            return new ScriptResult(string.IsNullOrEmpty(error), output, error);
        }
        catch (Exception ex)
        {
            var output = Encoding.UTF8.GetString(outStream.ToArray());
            return new ScriptResult(false, output, ex.Message);
        }
    }
}