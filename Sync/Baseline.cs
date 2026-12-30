using System.Text.Json;

namespace FileSystemTool.Sync;

/// <summary>What a file looked like on each side when both sides last matched.</summary>
public sealed record BaselineEntry(FileStamp Left, FileStamp Right);

/// <summary>
/// The remembered result of the last sync. Without it a file present on one side only is
/// ambiguous: new there, or deleted here? With no baseline the engine always assumes "new".
/// </summary>
public sealed class Baseline
{
    public string LeftId { get; set; } = "";
    public string RightId { get; set; } = "";
    public Dictionary<string, BaselineEntry> Files { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Returns null if there is none, or it is damaged (which safely restarts as a merge).</summary>
    public static Baseline? Load(string path)
    {
        try
        {
            var loaded = JsonSerializer.Deserialize<Baseline>(File.ReadAllText(path));
            if (loaded == null || loaded.LeftId == "" || loaded.RightId == "") return null;
            loaded.Files = new(loaded.Files, StringComparer.OrdinalIgnoreCase);
            return loaded;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException or JsonException or ArgumentException)
        {
            return null;
        }
    }

    public void Save(string path) => AtomicFile.WriteAllText(path, JsonSerializer.Serialize(this));
}

internal static class AtomicFile
{
    public static void WriteAllText(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path + ".tmp", text);
        File.Move(path + ".tmp", path, overwrite: true);
    }
}
