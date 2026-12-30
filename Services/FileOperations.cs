using System.Text;
using FileSystemTool.Models;

namespace FileSystemTool.Services;

/// <summary>UI-independent search, compare and copy logic.</summary>
public static class FileOperations
{
    public static void Search(
        string folder, string keyword, string extensions,
        StringComparison comparison, bool wholeWord,
        CancellationToken token, IProgress<SearchResult> progress)
    {
        foreach (var file in GetFilePaths(folder, extensions, SearchOption.AllDirectories))
        {
            token.ThrowIfCancellationRequested();
            if (IsBinaryFile(file)) continue;

            try
            {
                int lineNum = 0;
                foreach (var line in File.ReadLines(file))
                {
                    lineNum++;
                    token.ThrowIfCancellationRequested();

                    bool matched = wholeWord
                        ? ContainsWholeWord(line, keyword, comparison)
                        : line.IndexOf(keyword, comparison) >= 0;

                    if (matched)
                    {
                        var content = line.Trim();
                        if (content.Length > 300) content = content[..300] + "…";

                        progress.Report(new SearchResult
                        {
                            FilePath = file,
                            RelativePath = Path.GetRelativePath(folder, file),
                            LineNumber = lineNum,
                            LineContent = content
                        });
                    }
                }
            }
            catch { /* skip unreadable files */ }
        }
    }

    public static List<CompareResult> Compare(
        string leftFolder, string rightFolder,
        SearchOption searchOption, bool showIdentical,
        CancellationToken token)
    {
        var leftMap = EnumerateWithoutSyncData(leftFolder, searchOption)
            .ToDictionary(
                f => Path.GetRelativePath(leftFolder, f).Normalize(NormalizationForm.FormC),
                f => f,
                StringComparer.OrdinalIgnoreCase);

        var rightMap = EnumerateWithoutSyncData(rightFolder, searchOption)
            .ToDictionary(
                f => Path.GetRelativePath(rightFolder, f).Normalize(NormalizationForm.FormC),
                f => f,
                StringComparer.OrdinalIgnoreCase);

        var results = new List<CompareResult>();

        foreach (var key in leftMap.Keys.Union(rightMap.Keys).OrderBy(k => k))
        {
            token.ThrowIfCancellationRequested();

            bool inLeft  = leftMap.ContainsKey(key);
            bool inRight = rightMap.ContainsKey(key);

            var leftInfo  = inLeft  ? new FileInfo(leftMap[key])  : null;
            var rightInfo = inRight ? new FileInfo(rightMap[key]) : null;

            var result = new CompareResult
            {
                RelativePath  = key,
                LeftPath      = inLeft  ? leftMap[key]  : string.Empty,
                RightPath     = inRight ? rightMap[key] : string.Empty,
                LeftModified  = leftInfo?.LastWriteTime,
                RightModified = rightInfo?.LastWriteTime,
                LeftSize      = leftInfo?.Length  ?? -1,
                RightSize     = rightInfo?.Length ?? -1,
            };

            if (inLeft && inRight)
            {
                bool identical = FilesAreIdentical(leftMap[key], rightMap[key]);
                if (identical && !showIdentical) continue;

                result.Status = identical ? "Identical" : "Different";

                result.NewerSide = leftInfo!.LastWriteTime > rightInfo!.LastWriteTime ? "← Left"
                                 : rightInfo.LastWriteTime > leftInfo.LastWriteTime   ? "Right →"
                                 : "Same";
            }
            else if (inLeft)
            {
                result.Status = "Only in Left";
            }
            else
            {
                result.Status = "Only in Right";
            }

            result.TooltipText = BuildTooltip(result);
            results.Add(result);
        }

        return results;
    }

    public static string BuildTooltip(CompareResult r)
    {
        static string FmtSize(long bytes) =>
            bytes < 0          ? "N/A" :
            bytes < 1024       ? $"{bytes} B" :
            bytes < 1_048_576  ? $"{bytes / 1024.0:F1} KB" :
                                 $"{bytes / 1_048_576.0:F2} MB";

        static string FmtDate(DateTime? dt) =>
            dt.HasValue ? dt.Value.ToString("yyyy-MM-dd  HH:mm:ss") : "N/A";

        return r.Status switch
        {
            "Only in Left"  =>
                $"Only in Left\nSize: {FmtSize(r.LeftSize)}\nModified: {FmtDate(r.LeftModified)}",

            "Only in Right" =>
                $"Only in Right\nSize: {FmtSize(r.RightSize)}\nModified: {FmtDate(r.RightModified)}",

            "Identical"     =>
                $"Identical — contents match\n" +
                $"Size: {FmtSize(r.LeftSize)}\n" +
                $"Left Modified:   {FmtDate(r.LeftModified)}\n" +
                $"Right Modified:  {FmtDate(r.RightModified)}",

            "Different"     =>
                $"Different\n" +
                $"Left:   Size = {FmtSize(r.LeftSize)},  Modified = {FmtDate(r.LeftModified)}\n" +
                $"Right:  Size = {FmtSize(r.RightSize)},  Modified = {FmtDate(r.RightModified)}\n" +
                $"Newer side: {(r.NewerSide == "← Left" ? "Left" : r.NewerSide == "Right →" ? "Right" : "Same / tied")}",

            _ => string.Empty
        };
    }

    public static void FindFiles(
        string folder, string extensions, SearchOption searchOption,
        long? minSizeBytes, long? maxSizeBytes,
        DateTime? modifiedFrom, DateTime? modifiedTo,
        DateTime? createdFrom,  DateTime? createdTo,
        CancellationToken token, IProgress<CopyFileItem> progress)
    {
        foreach (var file in GetFilePaths(folder, extensions, searchOption))
        {
            token.ThrowIfCancellationRequested();
            FileInfo info;
            try { info = new FileInfo(file); }
            catch { continue; }

            if (minSizeBytes.HasValue && info.Length < minSizeBytes.Value) continue;
            if (maxSizeBytes.HasValue && info.Length > maxSizeBytes.Value) continue;
            if (modifiedFrom.HasValue && info.LastWriteTime < modifiedFrom.Value) continue;
            if (modifiedTo.HasValue   && info.LastWriteTime > modifiedTo.Value)   continue;
            if (createdFrom.HasValue  && info.CreationTime  < createdFrom.Value)  continue;
            if (createdTo.HasValue    && info.CreationTime  > createdTo.Value)    continue;

            progress.Report(new CopyFileItem
            {
                FilePath     = file,
                FileName     = info.Name,
                RelativePath = Path.GetRelativePath(folder, file),
                Size         = info.Length,
                Modified     = info.LastWriteTime,
                Created      = info.CreationTime,
                IsSelected   = true
            });
        }
    }

    public static IEnumerable<string> GetFilePaths(
        string folder, string extensions, SearchOption option)
    {
        if (string.IsNullOrWhiteSpace(extensions) || extensions == "*.*")
            return Enumerate(folder, "*.*", option);

        return extensions
            .Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Trim())
            .Where(p => !string.IsNullOrEmpty(p) && IsValidGlobPattern(p))
            .SelectMany(pattern =>
            {
                try { return Enumerate(folder, pattern, option); }
                catch { return Enumerable.Empty<string>(); }
            });
    }

    public static bool IsBinaryFile(string filePath)
    {
        try
        {
            using var fs = File.OpenRead(filePath);
            var buffer = new byte[8192];
            int read = fs.Read(buffer, 0, buffer.Length);
            // A file with a null byte in the first 8 KB is almost certainly binary
            return Array.IndexOf(buffer, (byte)0, 0, read) >= 0;
        }
        catch { return true; }
    }

    public static bool ContainsWholeWord(string text, string word, StringComparison comp)
    {
        int idx = 0;
        while ((idx = text.IndexOf(word, idx, comp)) >= 0)
        {
            bool leftOk  = idx == 0 ||
                           (!char.IsLetterOrDigit(text[idx - 1]) && text[idx - 1] != '_');
            bool rightOk = idx + word.Length >= text.Length ||
                           (!char.IsLetterOrDigit(text[idx + word.Length]) &&
                            text[idx + word.Length] != '_');
            if (leftOk && rightOk) return true;
            idx += word.Length;
        }
        return false;
    }

    // SEV-4 FIX: Track the number of bytes read from each stream independently;
    // if a concurrent writer grows one file the diverging read counts mean
    // we correctly report the files as different rather than ignoring tail bytes.
    public static bool FilesAreIdentical(string path1, string path2)
    {
        var info1 = new FileInfo(path1);
        var info2 = new FileInfo(path2);
        if (info1.Length != info2.Length) return false;

        using var fs1 = new FileStream(path1, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var fs2 = new FileStream(path2, FileMode.Open, FileAccess.Read, FileShare.Read);

        var buf1 = new byte[65536];
        var buf2 = new byte[65536];
        int read1;
        while ((read1 = fs1.ReadAtLeast(buf1, buf1.Length, throwOnEndOfStream: false)) > 0)
        {
            int read2 = fs2.ReadAtLeast(buf2, buf2.Length, throwOnEndOfStream: false);
            if (read1 != read2) return false; // concurrent size change
            for (int i = 0; i < read1; i++)
                if (buf1[i] != buf2[i]) return false;
        }
        return true;
    }

    // SEV-3 FIX: Reject any glob pattern containing a path separator so a
    // user-supplied pattern like "../../secret*" cannot traverse outside the
    // chosen root folder (path-traversal prevention).
    private static bool IsValidGlobPattern(string pattern) =>
        !pattern.Contains('/') && !pattern.Contains('\\');

    // Folders the user cannot read (common under a macOS home folder) are skipped rather
    // than failing the whole scan, and symlinks are not followed so link loops cannot hang it.
    // On Windows ReparsePoint also marks OneDrive files, so nothing is skipped there.
    private static IEnumerable<string> Enumerate(string folder, string pattern, SearchOption option) =>
        Directory.EnumerateFiles(folder, pattern, new EnumerationOptions
        {
            RecurseSubdirectories = option == SearchOption.AllDirectories,
            IgnoreInaccessible = true,
            MatchType = MatchType.Win32,
            AttributesToSkip = OperatingSystem.IsWindows() ? 0 : FileAttributes.ReparsePoint
        }).Where(f => !IsSyncData(folder, f));

    // Compare must not hide unreadable folders: that would misreport files as missing.
    private static IEnumerable<string> EnumerateWithoutSyncData(string folder, SearchOption option) =>
        Directory.EnumerateFiles(folder, "*.*", option).Where(f => !IsSyncData(folder, f));

    private static bool IsSyncData(string root, string file) =>
        Path.GetRelativePath(root, file).Split(Path.DirectorySeparatorChar)[0] == Sync.SyncEngine.MetaFolder;

    /// <summary>
    /// Combines a root and a relative path, returning null if the result would fall outside
    /// the root (path-traversal guard).
    /// </summary>
    public static string? ResolveInside(string root, string relativePath)
    {
        var fullRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        var full = Path.GetFullPath(Path.Combine(fullRoot, relativePath));
        var prefix = Path.EndsInDirectorySeparator(fullRoot) ? fullRoot : fullRoot + Path.DirectorySeparatorChar;
        return full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? full : null;
    }
}
