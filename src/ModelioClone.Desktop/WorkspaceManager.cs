using System.Text.Json;

namespace ModelioClone.Desktop;

public sealed class WorkspaceProjectEntry
{
    public string Name { get; set; } = string.Empty;
    public string FilePath { get; set; } = string.Empty;
    public DateTime LastOpenedUtc { get; set; } = DateTime.UtcNow;
}

internal sealed class WorkspaceState
{
    public string WorkspaceFolder { get; set; } = string.Empty;
    public List<WorkspaceProjectEntry> Projects { get; set; } = [];
}

public sealed class WorkspaceManager
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly string _configPath;
    private WorkspaceState _state = new();

    public string WorkspaceFolder => _state.WorkspaceFolder;
    public IReadOnlyList<WorkspaceProjectEntry> Projects => _state.Projects;

    public WorkspaceManager()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        _configPath = Path.Combine(appData, "ModelioClone", "workspace.json");
        _state.WorkspaceFolder = GetDefaultWorkspaceFolder();
    }

    private static string GetDefaultWorkspaceFolder()
    {
        var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        return Path.Combine(docs, "ModelioCloneWorkspace");
    }

    public void Load()
    {
        try
        {
            if (File.Exists(_configPath))
            {
                var json = File.ReadAllText(_configPath);
                var loaded = JsonSerializer.Deserialize<WorkspaceState>(json, JsonOptions);
                if (loaded is not null)
                    _state = loaded;
            }
        }
        catch
        {
            _state = new WorkspaceState();
        }

        if (string.IsNullOrWhiteSpace(_state.WorkspaceFolder))
            _state.WorkspaceFolder = GetDefaultWorkspaceFolder();

        try
        {
            Directory.CreateDirectory(_state.WorkspaceFolder);
        }
        catch
        {
        }

        Refresh();
    }

    public void Refresh()
    {
        _state.Projects = _state.Projects
            .Where(p => !string.IsNullOrWhiteSpace(p.FilePath) && File.Exists(p.FilePath))
            .GroupBy(p => Path.GetFullPath(p.FilePath), StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .ToList();

        if (Directory.Exists(_state.WorkspaceFolder))
        {
            var knownPaths = new HashSet<string>(
                _state.Projects.Select(p => Path.GetFullPath(p.FilePath)),
                StringComparer.OrdinalIgnoreCase);

            IEnumerable<string> discovered = [];
            try
            {
                discovered = Directory.EnumerateFiles(_state.WorkspaceFolder, "*.mproj", SearchOption.TopDirectoryOnly)
                    .Concat(Directory.EnumerateFiles(_state.WorkspaceFolder, "*.json", SearchOption.TopDirectoryOnly));
            }
            catch
            {
            }

            foreach (var file in discovered)
            {
                var full = Path.GetFullPath(file);
                if (knownPaths.Add(full))
                {
                    _state.Projects.Add(new WorkspaceProjectEntry
                    {
                        Name = Path.GetFileNameWithoutExtension(full),
                        FilePath = full,
                        LastOpenedUtc = File.GetLastWriteTimeUtc(full)
                    });
                }
            }
        }

        _state.Projects = _state.Projects
            .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        Save();
    }

    public void RegisterProject(string name, string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return;

        var full = Path.GetFullPath(filePath);
        var displayName = string.IsNullOrWhiteSpace(name)
            ? Path.GetFileNameWithoutExtension(full)
            : name.Trim();

        var existing = _state.Projects.FirstOrDefault(p =>
            string.Equals(Path.GetFullPath(p.FilePath), full, StringComparison.OrdinalIgnoreCase));

        if (existing is not null)
        {
            existing.Name = displayName;
            existing.FilePath = full;
            existing.LastOpenedUtc = DateTime.UtcNow;
        }
        else
        {
            _state.Projects.Add(new WorkspaceProjectEntry
            {
                Name = displayName,
                FilePath = full,
                LastOpenedUtc = DateTime.UtcNow
            });
        }

        _state.Projects = _state.Projects
            .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        Save();
    }

    public void RemoveProject(string filePath, bool deleteFile)
    {
        var full = Path.GetFullPath(filePath);
        _state.Projects.RemoveAll(p =>
            string.Equals(Path.GetFullPath(p.FilePath), full, StringComparison.OrdinalIgnoreCase));

        if (deleteFile && File.Exists(full))
            File.Delete(full);

        Save();
    }

    private void Save()
    {
        try
        {
            var dir = Path.GetDirectoryName(_configPath);
            if (!string.IsNullOrWhiteSpace(dir))
                Directory.CreateDirectory(dir);

            File.WriteAllText(_configPath, JsonSerializer.Serialize(_state, JsonOptions));
        }
        catch
        {
        }
    }
}