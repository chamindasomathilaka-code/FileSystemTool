using System.IO.Enumeration;
using System.Text;

namespace FileSystemTool.Sync;

/// <summary>Size and modified time, which together tell us whether a file was edited.</summary>
public readonly record struct FileStamp(long Size, long MtimeTicks)
{
    /// <summary>Returns null when there is no regular file at the path.</summary>
    public static FileStamp? Of(string path)
    {
        var info = new FileInfo(path);
        return info.Exists ? new FileStamp(info.Length, info.LastWriteTimeUtc.Ticks) : null;
    }
}

public sealed record ScannedFile(string RelativePath, FileStamp Stamp);

/// <summary>
/// A snapshot of one side. Paths use '/' and are keyed ignoring case and Unicode form, because
/// macOS and Windows disagree on both ("é" may be one character or two).
/// </summary>
public sealed class FolderScan
{
    public Dictionary<string, ScannedFile> Files { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Folder key to its actual relative path on this side.</summary>
    public Dictionary<string, string> Folders { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Files or folders that exist but cannot be synced or read. They must never be mistaken
    /// for deleted ones, so the engine leaves everything at or below these keys alone.
    /// </summary>
    public HashSet<string> Blocked { get; } = new(StringComparer.OrdinalIgnoreCase);

    public List<string> Warnings { get; } = new();

    public static string Key(string relativePath) => relativePath.Normalize(NormalizationForm.FormC);

    public static FolderScan Read(string root, Func<string, bool> isExcluded, CancellationToken token)
    {
        var scan = new FolderScan();
        scan.ReadFolder(new DirectoryInfo(root), "", isExcluded, token);
        return scan;
    }

    private void ReadFolder(DirectoryInfo folder, string prefix, Func<string, bool> isExcluded, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();

        List<FileSystemInfo> children;
        try { children = folder.EnumerateFileSystemInfos().ToList(); }
        catch (Exception ex) when (prefix != "" && ex is IOException or UnauthorizedAccessException)
        {
            Block(prefix.TrimEnd('/'), $"cannot read folder ({ex.Message})");
            return;
        }

        foreach (var child in children)
        {
            if (isExcluded(child.Name)) continue;
            var rel = prefix + child.Name;
            var key = Key(rel);

            if (PortableNameProblem(child.Name) is { } problem) { Block(rel, problem); continue; }

            try
            {
                // Links are not followed: they could point outside the folder or loop.
                if (child.LinkTarget != null) { Block(rel, "links are not synced"); continue; }

                if (child is DirectoryInfo sub)
                {
                    Folders.TryAdd(key, rel);
                    ReadFolder(sub, rel + "/", isExcluded, token);
                }
                else if (child is FileInfo file)
                {
                    var stamp = new FileStamp(file.Length, file.LastWriteTimeUtc.Ticks);
                    if (!Files.TryAdd(key, new ScannedFile(rel, stamp)))
                        Block(rel, "another file has the same name apart from upper/lower case");
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Block(rel, ex.Message);
            }
        }
    }

    private void Block(string rel, string reason)
    {
        Blocked.Add(Key(rel));
        Warnings.Add($"Skipped {rel}: {reason}");
    }

    /// <summary>True if the key or any folder above it is blocked.</summary>
    public bool IsBlocked(string key)
    {
        if (Blocked.Count == 0) return false;
        while (true)
        {
            if (Blocked.Contains(key)) return true;
            var slash = key.LastIndexOf('/');
            if (slash < 0) return false;
            key = key[..slash];
        }
    }

    /// <summary>Where a new file should go on this side, reusing the spelling of existing folders.</summary>
    public string PathForNew(string relativePath)
    {
        var key = Key(relativePath);
        var slash = key.LastIndexOf('/');
        if (slash < 0) return key;
        var parent = key[..slash];
        return (Folders.TryGetValue(parent, out var actual) ? actual : PathForNew(parent)) + key[slash..];
    }

    private static readonly HashSet<string> _reserved = new(
        new[] { "CON", "PRN", "AUX", "NUL" }
            .Concat(Enumerable.Range(1, 9).SelectMany(n => new[] { $"COM{n}", $"LPT{n}" })),
        StringComparer.OrdinalIgnoreCase);

    /// <summary>Why a name cannot exist on Windows, or null if it can.</summary>
    public static string? PortableNameProblem(string name)
    {
        if (name.Any(c => c < 32 || "<>:\"/\\|?*".Contains(c))) return "the name has characters Windows does not allow";
        if (name.EndsWith('.') || name.EndsWith(' ')) return "Windows does not allow names ending in a dot or space";
        if (_reserved.Contains(name.Split('.')[0])) return "the name is reserved by Windows";
        return null;
    }

    // Per-machine clutter that would only cause noise on the other side.
    private static readonly string[] _junkFiles =
        { ".DS_Store", "._*", "Icon\r", "Thumbs.db", "ehthumbs.db", "desktop.ini", ".localized" };
    private static readonly string[] _alwaysExcluded =
        _junkFiles.Concat(new[]
        {
            SyncEngine.MetaFolder, "~$*", ".Spotlight-V100", ".Trashes", ".fseventsd", ".TemporaryItems",
            ".DocumentRevisions-V100", ".AppleDouble", "$RECYCLE.BIN", "System Volume Information"
        }).ToArray();

    public static bool IsJunkFile(string name) => Matches(_junkFiles, name);

    public static Func<string, bool> Excluder(string? userPatterns)
    {
        var extra = (userPatterns ?? "").Split(new[] { ',', ';' },
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return name => Matches(_alwaysExcluded, name) || Matches(extra, name);
    }

    private static bool Matches(string[] patterns, string name) =>
        patterns.Any(p => FileSystemName.MatchesSimpleExpression(p, name, ignoreCase: true));
}
