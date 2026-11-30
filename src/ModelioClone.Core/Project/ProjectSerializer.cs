using System.IO.Compression;
using System.Text.Json;

namespace ModelioClone.Core.Project;

public static class ProjectSerializer
{
    private const string EntryName = "project.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public static void Save(ProjectModel project, string filePath)
    {
        project.ModifiedUtc = DateTime.UtcNow;

        if (filePath.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
        {
            var json = JsonSerializer.Serialize(project, JsonOptions);
            File.WriteAllText(filePath, json);
            return;
        }

        using var stream = File.Create(filePath);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Create);
        var entry = archive.CreateEntry(EntryName, CompressionLevel.Optimal);
        using var entryStream = entry.Open();
        JsonSerializer.Serialize(entryStream, project, JsonOptions);
    }

    public static ProjectModel Load(string filePath)
    {
        if (filePath.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
        {
            var json = File.ReadAllText(filePath);
            return JsonSerializer.Deserialize<ProjectModel>(json, JsonOptions)
                ?? throw new InvalidDataException("Invalid project JSON.");
        }

        using var stream = File.OpenRead(filePath);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
        var entry = archive.GetEntry(EntryName)
            ?? throw new InvalidDataException("Missing project.json in archive.");
        using var entryStream = entry.Open();
        return JsonSerializer.Deserialize<ProjectModel>(entryStream, JsonOptions)
            ?? throw new InvalidDataException("Invalid project data.");
    }
}