using System.Globalization;
using FileSystemTool.Services;

namespace FileSystemTool.Sync;

public enum SyncState
{
    Ok,
    /// <summary>One of the folders cannot be reached right now. Normal when away from home.</summary>
    Offline,
    /// <summary>Another copy of the app is syncing one of these folders.</summary>
    Busy,
    /// <summary>A folder is not the one synced before (e.g. an empty mount point).</summary>
    FolderReplaced,
    /// <summary>An unusually large part of the folder would be deleted.</summary>
    ConfirmDeletes,
    Failed
}

public sealed class SyncOutcome
{
    public SyncState State { get; set; } = SyncState.Ok;
    public string Message { get; set; } = "";
    public int Copied { get; set; }
    public int Deleted { get; set; }
    public int Conflicts { get; set; }
    /// <summary>What was changed, for the activity log.</summary>
    public List<string> Actions { get; } = new();
    /// <summary>Files that were skipped or failed; retried on the next run.</summary>
    public List<string> Problems { get; } = new();
}

/// <summary>
/// Two-way sync of two folders, one of which is normally a network share.
///
/// Each side is compared with a <see cref="Baseline"/> from the last run to tell edits from
/// deletions. Nothing is destroyed: deleted files move to a "deleted" folder for 30 days and
/// when both sides edited a file, the older edit is kept as a conflict copy.
/// </summary>
public sealed class SyncEngine
{
    /// <summary>Kept in both roots; holds the folder's identity, partial copies and deleted files.</summary>
    public const string MetaFolder = ".filesystemtool-sync";
    public const int KeepDeletedDays = 30;
    private const string DeletedStampFormat = "yyyyMMdd-HHmmss";

    private readonly Side _left, _right;
    private readonly string _baselinePath;
    private readonly Func<string, bool> _isExcluded;
    private Baseline _baseline = new();
    private SyncOutcome _outcome = new();

    public SyncEngine(string leftRoot, string rightRoot, string baselinePath, string? excludePatterns = null,
                      string leftName = "left", string rightName = "right")
    {
        _left = new Side(leftRoot, leftName);
        _right = new Side(rightRoot, rightName);
        _baselinePath = baselinePath;
        _isExcluded = FolderScan.Excluder(excludePatterns);
    }

    private sealed class Side
    {
        public Side(string root, string name)
        {
            Root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
            Name = name;
        }

        public string Root { get; }
        public string Name { get; }
        public string Id { get; set; } = "";
        public FolderScan Scan { get; set; } = new();
        public string Meta => Path.Combine(Root, MetaFolder);
        public string IdFile => Path.Combine(Meta, "id");
        public string Temp => Path.Combine(Meta, "tmp");

        public string Full(string relativePath) =>
            FileOperations.ResolveInside(Root, relativePath)
            ?? throw new IOException("the path points outside the synced folder");

        public string? ReadId()
        {
            try { return File.ReadAllText(IdFile).Trim(); }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return null; }
        }

        /// <summary>
        /// Whether the real folder is still there. When a share drops, files simply look
        /// missing, so this is checked before believing that anything was deleted.
        /// </summary>
        public bool StillThere()
        {
            try { return Id != "" && ReadId() == Id; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
        }
    }

    private sealed class WentOfflineException : Exception { }

    /// <param name="allowManyDeletes">The user has approved a <see cref="SyncState.ConfirmDeletes"/>.</param>
    public SyncOutcome Run(bool allowManyDeletes, CancellationToken token)
    {
        _outcome = new SyncOutcome();
        try
        {
            foreach (var side in new[] { _left, _right })
                if (!Directory.Exists(side.Root))
                    return Stop(SyncState.Offline, $"The {side.Name} folder is not available right now.");

            if (!OpenPair()) return _outcome;

            using var leftLock = TryLock(_left);
            using var rightLock = leftLock == null ? null : TryLock(_right);
            if (leftLock == null || rightLock == null)
                return Stop(SyncState.Busy, "Another sync is using one of these folders.");

            foreach (var side in new[] { _left, _right }) CleanUp(side);

            // A conflict leaves an extra file on one side; the second pass carries it across.
            if (Pass(allowManyDeletes, token) && _outcome.Conflicts > 0) Pass(allowManyDeletes, token);
            return _outcome;
        }
        catch (WentOfflineException)
        {
            return Stop(SyncState.Offline, "A folder became unavailable during the sync. It will continue when it is back.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Stop(SyncState.Failed, ex.Message);
        }
    }

    private SyncOutcome Stop(SyncState state, string message)
    {
        _outcome.State = state;
        _outcome.Message = message;
        return _outcome;
    }

    /// <summary>Checks that both folders are the ones synced last time, or adopts them on the first run.</summary>
    private bool OpenPair()
    {
        var known = Baseline.Load(_baselinePath);
        _left.Id = _left.ReadId() ?? "";
        _right.Id = _right.ReadId() ?? "";

        if (known != null)
        {
            foreach (var (side, expected) in new[] { (_left, known.LeftId), (_right, known.RightId) })
                if (side.Id != expected)
                {
                    Stop(SyncState.FolderReplaced,
                        $"The {side.Name} folder is not the one that was synced before. " +
                        "It may have been emptied, replaced or not connected properly.");
                    return false;
                }
        }
        else
        {
            foreach (var side in new[] { _left, _right })
            {
                // Read again: if both paths lead to the same folder, the first round just made its id.
                side.Id = side.ReadId() ?? "";
                if (side.Id != "") continue;
                var meta = Directory.CreateDirectory(side.Meta);
                if (OperatingSystem.IsWindows()) meta.Attributes |= FileAttributes.Hidden;
                var id = Guid.NewGuid().ToString("N");
                File.WriteAllText(side.IdFile, id);
                side.Id = id;
            }
        }

        if (_left.Id == _right.Id)
        {
            Stop(SyncState.Failed,
                "Both locations are the same folder. (If one is a manual copy of the other, " +
                $"delete the hidden {MetaFolder} folder inside the copy.)");
            return false;
        }

        _baseline = known ?? new Baseline { LeftId = _left.Id, RightId = _right.Id };
        return true;
    }

    private static FileStream? TryLock(Side side)
    {
        var path = Path.Combine(side.Meta, "lock");
        try { return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
        catch (IOException) when (side.StillThere()) { return null; }
    }

    private static void CleanUp(Side side)
    {
        if (Directory.Exists(side.Temp)) Directory.Delete(side.Temp, recursive: true);
        Directory.CreateDirectory(side.Temp);

        var deleted = new DirectoryInfo(Path.Combine(side.Meta, "deleted"));
        if (!deleted.Exists) return;
        foreach (var batch in deleted.EnumerateDirectories())
        {
            if (!DateTime.TryParseExact(batch.Name, DeletedStampFormat, CultureInfo.InvariantCulture,
                                        DateTimeStyles.None, out var when)
                || when > DateTime.Now.AddDays(-KeepDeletedDays)) continue;
            try { batch.Delete(recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* next time */ }
        }
    }

    // ---------------------------------------------------------------------
    //  Planning
    // ---------------------------------------------------------------------

    private enum Step { CopyToRight, CopyToLeft, DeleteRight, DeleteLeft, Conflict }

    private bool Pass(bool allowManyDeletes, CancellationToken token)
    {
        _left.Scan = FolderScan.Read(_left.Root, _isExcluded, token);
        _right.Scan = FolderScan.Read(_right.Root, _isExcluded, token);
        // If a share dropped mid-scan its files look deleted. Do not trust such a scan.
        ThrowIfOffline();

        _outcome.Problems.Clear();
        _outcome.Problems.AddRange(_left.Scan.Warnings.Select(w => $"{w} ({_left.Name})"));
        _outcome.Problems.AddRange(_right.Scan.Warnings.Select(w => $"{w} ({_right.Name})"));

        try
        {
            var plan = MakePlan(token);
            var deletes = plan.Where(p => p.Step is Step.DeleteLeft or Step.DeleteRight).ToList();
            if (!allowManyDeletes && deletes.Count >= 5 && deletes.Count * 2 > _baseline.Files.Count)
            {
                Stop(SyncState.ConfirmDeletes,
                    $"{deletes.Count} of {_baseline.Files.Count} files have disappeared from one side. " +
                    "Nothing was changed. Confirm if you really deleted them.");
                return false;
            }

            var sinceSave = 0;
            foreach (var (key, step) in plan.OrderBy(p => p.Step is Step.DeleteLeft or Step.DeleteRight))
            {
                token.ThrowIfCancellationRequested();
                try { Execute(key, step, token); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    ThrowIfOffline();
                    _outcome.Problems.Add($"{key}: {ex.Message}");
                }
                if (++sinceSave % 200 == 0) _baseline.Save(_baselinePath);
            }
            RemoveEmptiedFolders(deletes.Where(d => !_baseline.Files.ContainsKey(d.Key)));
            return true;
        }
        finally
        {
            _baseline.Save(_baselinePath);
        }
    }

    private void ThrowIfOffline()
    {
        if (!_left.StillThere() || !_right.StillThere()) throw new WentOfflineException();
    }

    private List<(string Key, Step Step)> MakePlan(CancellationToken token)
    {
        // Files the user has since excluded are forgotten, not deleted.
        foreach (var key in _baseline.Files.Keys.Where(k => k.Split('/').Any(_isExcluded)).ToList())
            _baseline.Files.Remove(key);

        var keys = new HashSet<string>(_baseline.Files.Keys, StringComparer.OrdinalIgnoreCase);
        keys.UnionWith(_left.Scan.Files.Keys);
        keys.UnionWith(_right.Scan.Files.Keys);

        var plan = new List<(string, Step)>();
        foreach (var key in keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase))
        {
            token.ThrowIfCancellationRequested();
            if (_left.Scan.IsBlocked(key) || _right.Scan.IsBlocked(key)) continue;

            var left = _left.Scan.Files.GetValueOrDefault(key);
            var right = _right.Scan.Files.GetValueOrDefault(key);
            var last = _baseline.Files.GetValueOrDefault(key);

            if (left == null && right == null) { _baseline.Files.Remove(key); continue; }

            var leftChanged = left != null && left.Stamp != last?.Left;
            var rightChanged = right != null && right.Stamp != last?.Right;

            if (left == null || right == null)
            {
                var onLeft = right == null;
                // Present on one side: it was deleted on the other only if we knew it and it
                // has not been edited since. Otherwise it is new, or the edit wins.
                var wasDeleted = last != null && !(onLeft ? leftChanged : rightChanged);
                plan.Add((key, (onLeft, wasDeleted) switch
                {
                    (true, true)   => Step.DeleteLeft,
                    (true, false)  => Step.CopyToRight,
                    (false, true)  => Step.DeleteRight,
                    (false, false) => Step.CopyToLeft
                }));
                continue;
            }

            if (!leftChanged && !rightChanged) continue;

            if (SameContent(left, right))
                _baseline.Files[key] = new BaselineEntry(left.Stamp, right.Stamp);
            else
                plan.Add((key, leftChanged && rightChanged ? Step.Conflict
                             : leftChanged ? Step.CopyToRight : Step.CopyToLeft));
        }
        return plan;
    }

    private bool SameContent(ScannedFile left, ScannedFile right)
    {
        if (left.Stamp.Size != right.Stamp.Size) return false;
        try { return FileOperations.FilesAreIdentical(_left.Full(left.RelativePath), _right.Full(right.RelativePath)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ThrowIfOffline();
            return false; // the copy step will report the real problem
        }
    }

    // ---------------------------------------------------------------------
    //  Executing
    // ---------------------------------------------------------------------

    private void Execute(string key, Step step, CancellationToken token)
    {
        switch (step)
        {
            case Step.CopyToRight: Copy(key, _left, _right, token); break;
            case Step.CopyToLeft:  Copy(key, _right, _left, token); break;
            case Step.DeleteLeft:  Delete(key, _left, _right); break;
            case Step.DeleteRight: Delete(key, _right, _left); break;
            case Step.Conflict:
                var leftWins = _left.Scan.Files[key].Stamp.MtimeTicks >= _right.Scan.Files[key].Stamp.MtimeTicks;
                var (winner, loser) = leftWins ? (_left, _right) : (_right, _left);
                Copy(key, winner, loser, token, keepOldAsConflict: true);
                break;
        }
    }

    private void Copy(string key, Side from, Side to, CancellationToken token, bool keepOldAsConflict = false)
    {
        var source = from.Scan.Files[key];
        var existing = to.Scan.Files.GetValueOrDefault(key);
        var sourcePath = from.Full(source.RelativePath);
        var targetRelative = existing?.RelativePath ?? to.Scan.PathForNew(source.RelativePath);
        var targetPath = to.Full(targetRelative);

        // Copy under a temporary name first so an interrupted copy never leaves half a file.
        var temp = Path.Combine(to.Temp, Guid.NewGuid().ToString("N"));
        try
        {
            CopyContent(sourcePath, temp, token);
            if (FileStamp.Of(sourcePath) != source.Stamp || new FileInfo(temp).Length != source.Stamp.Size)
                throw new IOException("the file is still being changed; it will be synced next time");
            if (existing != null && !OperatingSystem.IsWindows()) KeepPermissions(targetPath, temp);
            File.SetLastWriteTimeUtc(temp, new DateTime(source.Stamp.MtimeTicks, DateTimeKind.Utc));

            if (FileStamp.Of(targetPath) != existing?.Stamp)
                throw new IOException($"the file was just changed on the {to.Name} side; it will be synced next time");

            Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
            var overwrite = existing != null;
            if (keepOldAsConflict)
            {
                var conflictPath = ConflictPath(targetPath, to.Name);
                File.Move(targetPath, conflictPath);
                overwrite = false;
                _outcome.Conflicts++;
                _outcome.Actions.Add($"Conflict: {key} was edited on both sides. Kept the newer one; " +
                                     $"the other is now \"{Path.GetFileName(conflictPath)}\"");
            }
            File.Move(temp, targetPath, overwrite);
        }
        finally
        {
            try { File.Delete(temp); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* CleanUp gets it */ }
        }

        // Read the stamp back: network shares may round the modified time.
        var written = FileStamp.Of(targetPath) ?? throw new IOException("the copy disappeared after it was written");
        _baseline.Files[key] = from == _left
            ? new BaselineEntry(source.Stamp, written)
            : new BaselineEntry(written, source.Stamp);
        _outcome.Copied++;
        _outcome.Actions.Add($"{(existing == null ? "Added" : "Updated")} on {to.Name}: {key}");
    }

    private static void CopyContent(string from, string to, CancellationToken token)
    {
        using var input = new FileStream(from, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var output = new FileStream(to, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        var buffer = new byte[1 << 20];
        int read;
        while ((read = input.Read(buffer)) > 0)
        {
            token.ThrowIfCancellationRequested();
            output.Write(buffer, 0, read);
        }
    }

    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    private static void KeepPermissions(string existing, string replacement)
    {
        try { File.SetUnixFileMode(replacement, File.GetUnixFileMode(existing)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* not supported by the share */ }
    }

    private static string ConflictPath(string path, string side)
    {
        var stem = Path.Combine(Path.GetDirectoryName(path)!,
            $"{Path.GetFileNameWithoutExtension(path)} (conflict from {side} {DateTime.Now:yyyy-MM-dd HHmmss}");
        var candidate = $"{stem}){Path.GetExtension(path)}";
        for (var n = 2; File.Exists(candidate); n++) candidate = $"{stem} {n}){Path.GetExtension(path)}";
        return candidate;
    }

    private readonly string _deletedStamp = DateTime.Now.ToString(DeletedStampFormat, CultureInfo.InvariantCulture);

    /// <summary>Carries a deletion over to <paramref name="side"/> by moving the file aside.</summary>
    private void Delete(string key, Side side, Side deletedOn)
    {
        var file = side.Scan.Files[key];
        var path = side.Full(file.RelativePath);

        // The file must still be gone from a folder that is provably still connected.
        var lastKnown = deletedOn.Full(deletedOn.Scan.PathForNew(file.RelativePath));
        if (File.Exists(lastKnown)) throw new IOException("the file came back; it will be synced next time");
        ThrowIfOffline();
        if (FileStamp.Of(path) != file.Stamp)
            throw new IOException("the file was just changed; it will be synced next time");

        var keep = Path.Combine(side.Meta, "deleted", _deletedStamp, file.RelativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(keep)!);
        File.Move(path, keep, overwrite: true);

        _baseline.Files.Remove(key);
        _outcome.Deleted++;
        _outcome.Actions.Add($"Deleted on {side.Name}: {key} (kept for {KeepDeletedDays} days)");
    }

    /// <summary>After deletions, removes folders that are now empty and no longer exist on the other side.</summary>
    private void RemoveEmptiedFolders(IEnumerable<(string Key, Step Step)> deleted)
    {
        foreach (var (key, step) in deleted)
        {
            var (side, other) = step == Step.DeleteLeft ? (_left, _right) : (_right, _left);
            for (var folder = Parent(key); folder != ""; folder = Parent(folder))
            {
                if (other.Scan.Folders.ContainsKey(folder) || !side.Scan.Folders.TryGetValue(folder, out var actual)) break;
                try
                {
                    var info = new DirectoryInfo(side.Full(actual));
                    if (!info.Exists) continue;
                    if (info.EnumerateFileSystemInfos().Any(f => f is not FileInfo || !FolderScan.IsJunkFile(f.Name))) break;
                    info.Delete(recursive: true);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { break; }
            }
        }

        static string Parent(string key) => key.LastIndexOf('/') is var i and > 0 ? key[..i] : "";
    }
}
