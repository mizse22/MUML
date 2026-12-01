using System.Text.Json;

namespace ModelioClone.Desktop;

public sealed class WorkspaceProjectEntry
{
    public string Name { get; set; } = string.Empty;
    public string FolderPath { get; set; } = string.Empty;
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
    public const string ProjectFileName = "project.mproj";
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

    public static string? FindProjectFileInFolder(string folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
            return null;

        var standard = Path.Combine(folderPath, ProjectFileName);
        if (File.Exists(standard))
            return Path.GetFullPath(standard);

        try
        {
            var mprojFiles = Directory.GetFiles(folderPath, "*.mproj", SearchOption.TopDirectoryOnly);
            if (mprojFiles.Length == 1)
                return Path.GetFullPath(mprojFiles[0]);

            var jsonFiles = Directory.GetFiles(folderPath, "*.json", SearchOption.TopDirectoryOnly)
                .Where(f => !string.Equals(Path.GetFileName(f), "workspace.json", StringComparison.OrdinalIgnoreCase))
                .ToArray();
            if (jsonFiles.Length == 1)
                return Path.GetFullPath(jsonFiles[0]);
        }
        catch
        {
        }

        return null;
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

    public int ImportProjectsFromFolder(string folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
            return 0;

        var found = ScanFolderForProjects(folderPath);
        if (found.Count == 0)
            return 0;

        _state.WorkspaceFolder = Path.GetFullPath(folderPath);
        foreach (var (name, filePath) in found)
            RegisterProjectInternal(name, filePath);

        SortAndSave();
        return found.Count;
    }

    public void Refresh()
    {
        foreach (var entry in _state.Projects)
        {
            if (string.IsNullOrWhiteSpace(entry.FolderPath) && !string.IsNullOrWhiteSpace(entry.FilePath))
                entry.FolderPath = Path.GetDirectoryName(entry.FilePath) ?? string.Empty;
        }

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

            foreach (var (name, filePath) in ScanFolderForProjects(_state.WorkspaceFolder))
            {
                var full = Path.GetFullPath(filePath);
                if (knownPaths.Add(full))
                {
                    _state.Projects.Add(new WorkspaceProjectEntry
                    {
                        Name = name,
                        FolderPath = Path.GetDirectoryName(full) ?? string.Empty,
                        FilePath = full,
                        LastOpenedUtc = File.GetLastWriteTimeUtc(full)
                    });
                }
            }
        }

        SortAndSave();
    }

    private static List<(string Name, string FilePath)> ScanFolderForProjects(string rootFolder)
    {
        var results = new List<(string Name, string FilePath)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        try
        {
            foreach (var subDir in Directory.EnumerateDirectories(rootFolder, "*", SearchOption.TopDirectoryOnly))
            {
                var projFile = FindProjectFileInFolder(subDir);
                if (projFile is not null && seen.Add(projFile))
                {
                    var folderName = Path.GetFileName(subDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                    results.Add((folderName, projFile));
                }
            }

            var directFiles = Directory.EnumerateFiles(rootFolder, "*.mproj", SearchOption.TopDirectoryOnly)
                .Concat(Directory.EnumerateFiles(rootFolder, "*.json", SearchOption.TopDirectoryOnly)
                    .Where(f => !string.Equals(Path.GetFileName(f), "workspace.json", StringComparison.OrdinalIgnoreCase)));

            foreach (var file in directFiles)
            {
                var full = Path.GetFullPath(file);
                if (seen.Add(full))
                    results.Add((Path.GetFileNameWithoutExtension(full), full));
            }
        }
        catch
        {
        }

        return results;
    }

    public void RegisterProject(string name, string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return;
        RegisterProjectInternal(name, filePath);
        SortAndSave();
    }

    private void RegisterProjectInternal(string name, string filePath)
    {
        var full = Path.GetFullPath(filePath);
        var folder = Path.GetDirectoryName(full) ?? string.Empty;
        var fallbackName = string.Equals(Path.GetFileName(full), ProjectFileName, StringComparison.OrdinalIgnoreCase)
            ? Path.GetFileName(folder)
            : Path.GetFileNameWithoutExtension(full);
        var displayName = string.IsNullOrWhiteSpace(name) ? fallbackName : name.Trim();

        var existing = _state.Projects.FirstOrDefault(p =>
            string.Equals(Path.GetFullPath(p.FilePath), full, StringComparison.OrdinalIgnoreCase));

        if (existing is not null)
        {
            existing.Name = displayName;
            existing.FolderPath = folder;
            existing.FilePath = full;
            existing.LastOpenedUtc = DateTime.UtcNow;
        }
        else
        {
            _state.Projects.Add(new WorkspaceProjectEntry
            {
                Name = displayName,
                FolderPath = folder,
                FilePath = full,
                LastOpenedUtc = DateTime.UtcNow
            });
        }
    }

    public void RemoveProject(WorkspaceProjectEntry entry, bool deleteFromDisk)
    {
        var fullFile = Path.GetFullPath(entry.FilePath);
        var fullFolder = !string.IsNullOrWhiteSpace(entry.FolderPath)
            ? Path.GetFullPath(entry.FolderPath)
            : Path.GetDirectoryName(fullFile) ?? string.Empty;

        _state.Projects.RemoveAll(p =>
            string.Equals(Path.GetFullPath(p.FilePath), fullFile, StringComparison.OrdinalIgnoreCase));

        if (deleteFromDisk)
        {
            var isDedicatedProjectFolder =
                !string.IsNullOrWhiteSpace(fullFolder) &&
                !string.Equals(fullFolder, Path.GetFullPath(_state.WorkspaceFolder), StringComparison.OrdinalIgnoreCase) &&
                string.Equals(Path.GetFileName(fullFile), ProjectFileName, StringComparison.OrdinalIgnoreCase);

            if (isDedicatedProjectFolder && Directory.Exists(fullFolder))
                Directory.Delete(fullFolder, recursive: true);
            else if (File.Exists(fullFile))
                File.Delete(fullFile);
        }

        Save();
    }

    private void SortAndSave()
    {
        _state.Projects = _state.Projects
            .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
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