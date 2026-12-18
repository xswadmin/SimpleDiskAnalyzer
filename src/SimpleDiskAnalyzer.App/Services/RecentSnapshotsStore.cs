using System.IO;
using System.Text.Json;

namespace SimpleDiskAnalyzer.App.Services;

public sealed class RecentSnapshotEntry
{
    public string FilePath { get; set; } = string.Empty;
    public string RootPath { get; set; } = string.Empty;
    public DateTime ScannedAtUtc { get; set; }
    public long TotalBytes { get; set; }
}

public static class RecentSnapshotsStore
{
    private static readonly string StorePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "SimpleDiskAnalyzer",
        "recent.json");

    public static List<RecentSnapshotEntry> Load()
    {
        try
        {
            if (!File.Exists(StorePath))
            {
                return [];
            }

            string json = File.ReadAllText(StorePath);
            var list = JsonSerializer.Deserialize<List<RecentSnapshotEntry>>(json) ?? [];
            return list.Where(e => !string.IsNullOrWhiteSpace(e.FilePath) && File.Exists(e.FilePath)).Take(10).ToList();
        }
        catch
        {
            return [];
        }
    }

    public static void AddOrUpdate(RecentSnapshotEntry entry)
    {
        try
        {
            var list = Load();
            list.RemoveAll(e => string.Equals(e.FilePath, entry.FilePath, StringComparison.OrdinalIgnoreCase));
            list.Insert(0, entry);
            if (list.Count > 10)
            {
                list.RemoveRange(10, list.Count - 10);
            }

            string? dir = Path.GetDirectoryName(StorePath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            string json = JsonSerializer.Serialize(list, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(StorePath, json);
        }
        catch
        {
            // Non-critical persistence
        }
    }
}
