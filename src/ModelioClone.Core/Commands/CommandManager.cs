namespace ModelioClone.Core.Commands;

public interface IModelCommand
{
    string Description { get; }
    void Execute();
    void Undo();
}

public sealed class CommandManager
{
    private readonly Stack<IModelCommand> _undoStack = new();
    private readonly Stack<IModelCommand> _redoStack = new();

    public bool CanUndo => _undoStack.Count > 0;
    public bool CanRedo => _redoStack.Count > 0;
    public string? NextUndoDescription => CanUndo ? _undoStack.Peek().Description : null;
    public string? NextRedoDescription => CanRedo ? _redoStack.Peek().Description : null;

    public event Action? StateChanged;

    public void Execute(IModelCommand command)
    {
        command.Execute();
        _undoStack.Push(command);
        _redoStack.Clear();
        StateChanged?.Invoke();
    }

    public void Undo()
    {
        if (!CanUndo)
            return;

        var cmd = _undoStack.Pop();
        cmd.Undo();
        _redoStack.Push(cmd);
        StateChanged?.Invoke();
    }

    public void Redo()
    {
        if (!CanRedo)
            return;

        var cmd = _redoStack.Pop();
        cmd.Execute();
        _undoStack.Push(cmd);
        StateChanged?.Invoke();
    }

    public void Clear()
    {
        _undoStack.Clear();
        _redoStack.Clear();
        StateChanged?.Invoke();
    }
}

public sealed class CompositeCommand : IModelCommand
{
    private readonly List<IModelCommand> _commands;

    public string Description { get; }

    public CompositeCommand(string description, IEnumerable<IModelCommand> commands)
    {
        Description = description;
        _commands = commands.ToList();
    }

    public void Execute()
    {
        var executed = 0;
        try
        {
            foreach (var cmd in _commands)
            {
                cmd.Execute();
                executed++;
            }
        }
        catch
        {
            for (int i = executed - 1; i >= 0; i--)
                _commands[i].Undo();
            throw;
        }
    }

    public void Undo()
    {
        for (int i = _commands.Count - 1; i >= 0; i--)
            _commands[i].Undo();
    }
}