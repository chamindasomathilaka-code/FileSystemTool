using System.Text;
using FileSystemTool.Sync;

namespace FileSystemTool.Tests;

public sealed class SyncEngineTests : IDisposable
{
    private readonly TempFolder _temp = new();
    private readonly string _left, _right, _state;
    private string? _exclude;
    private DateTime _clock = new(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    public SyncEngineTests()
    {
        _left = _temp.Sub("left");
        _right = _temp.Sub("right");
        _state = Path.Combine(_temp.Root, "state", "pair.json");
    }

    public void Dispose() => _temp.Dispose();

    private SyncOutcome Sync(bool allowManyDeletes = false) =>
        new SyncEngine(_left, _right, _state, _exclude).Run(allowManyDeletes, CancellationToken.None);

    private SyncOutcome SyncOk()
    {
        var outcome = Sync();
        Assert.Equal(SyncState.Ok, outcome.State);
        Assert.Empty(outcome.Problems);
        return outcome;
    }

    private void Write(string root, string rel, string text)
    {
        var path = Path.Combine(root, rel);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        File.SetLastWriteTimeUtc(path, _clock = _clock.AddMinutes(1)); // every write is distinctly later
    }

    private static string Read(string root, string rel) => File.ReadAllText(Path.Combine(root, rel));

    private static string[] Files(string root) => Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
        .Select(f => Path.GetRelativePath(root, f).Replace('\\', '/'))
        .Where(f => !f.StartsWith(SyncEngine.MetaFolder)).Order(StringComparer.Ordinal).ToArray();

    private static string[] Deleted(string root)
    {
        var folder = Path.Combine(root, SyncEngine.MetaFolder, "deleted");
        return Directory.Exists(folder)
            ? Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Select(f => Path.GetFileName(f)!).ToArray()
            : Array.Empty<string>();
    }

    [Fact]
    public void First_sync_merges_both_sides_without_deleting()
    {
        Write(_left, "a.txt", "A");
        Write(_right, "sub/b.txt", "B");
        Assert.Equal(2, SyncOk().Copied);
        Assert.Equal(new[] { "a.txt", "sub/b.txt" }, Files(_left));
        Assert.Equal(Files(_left), Files(_right));
        Assert.Equal(File.GetLastWriteTimeUtc(Path.Combine(_left, "a.txt")), File.GetLastWriteTimeUtc(Path.Combine(_right, "a.txt")));
    }

    [Fact]
    public void Second_sync_with_no_changes_does_nothing()
    {
        Write(_left, "a.txt", "A");
        SyncOk();
        Assert.Empty(SyncOk().Actions);
    }

    [Fact]
    public void Edits_travel_in_both_directions()
    {
        Write(_left, "a.txt", "A");
        Write(_left, "b.txt", "B");
        SyncOk();
        Write(_left, "a.txt", "A2");
        Write(_right, "b.txt", "B2");
        SyncOk();
        Assert.Equal("A2", Read(_right, "a.txt"));
        Assert.Equal("B2", Read(_left, "b.txt"));
    }

    [Fact]
    public void An_edit_travels_even_if_its_modified_time_is_older()
    {
        Write(_left, "a.txt", "new");
        SyncOk();
        File.WriteAllText(Path.Combine(_right, "a.txt"), "restored old version");
        File.SetLastWriteTimeUtc(Path.Combine(_right, "a.txt"), new DateTime(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        SyncOk();
        Assert.Equal("restored old version", Read(_left, "a.txt"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Deletions_travel_and_the_file_is_kept_aside(bool deleteOnLeft)
    {
        Write(_left, "keep.txt", "K");
        Write(_left, "dir/inner/gone.txt", "G");
        SyncOk();
        var (from, other) = deleteOnLeft ? (_left, _right) : (_right, _left);
        Directory.Delete(Path.Combine(from, "dir"), recursive: true);

        Assert.Equal(1, SyncOk().Deleted);
        Assert.Equal(new[] { "keep.txt" }, Files(other));
        Assert.False(Directory.Exists(Path.Combine(other, "dir")));
        Assert.Equal(new[] { "gone.txt" }, Deleted(other));
        Assert.Empty(SyncOk().Actions);
    }

    [Fact]
    public void An_edit_beats_a_deletion()
    {
        Write(_left, "a.txt", "A");
        SyncOk();
        File.Delete(Path.Combine(_left, "a.txt"));
        Write(_right, "a.txt", "edited");
        SyncOk();
        Assert.Equal("edited", Read(_left, "a.txt"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Conflicting_edits_keep_both_versions_on_both_sides(bool knownBefore)
    {
        if (knownBefore) { Write(_left, "doc.txt", "original"); SyncOk(); }
        Write(_left, "doc.txt", "from left");
        Write(_right, "doc.txt", "from right, newer");

        Assert.Equal(1, SyncOk().Conflicts);
        Assert.Equal("from right, newer", Read(_left, "doc.txt"));
        Assert.Equal(Files(_left), Files(_right));
        var copy = Assert.Single(Files(_left), f => f.Contains("conflict from left"));
        Assert.EndsWith(".txt", copy);
        Assert.Equal("from left", Read(_left, copy));
        Assert.Equal("from left", Read(_right, copy));
        Assert.Empty(SyncOk().Actions);
    }

    [Fact]
    public void Same_content_with_different_times_is_not_a_conflict()
    {
        Write(_left, "a.txt", "same");
        Write(_right, "a.txt", "same");
        Assert.Empty(SyncOk().Actions);
        // and the pair is now known, so a deletion travels
        File.Delete(Path.Combine(_left, "a.txt"));
        Assert.Equal(1, SyncOk().Deleted);
    }

    [Fact]
    public void A_missing_folder_means_offline_not_deleted()
    {
        Write(_left, "a.txt", "A");
        SyncOk();
        Directory.Move(_right, _right + "-away");
        Assert.Equal(SyncState.Offline, Sync().State);
        Assert.Equal(new[] { "a.txt" }, Files(_left));

        Write(_left, "b.txt", "B");
        Directory.Move(_right + "-away", _right);
        SyncOk();
        Assert.Equal(new[] { "a.txt", "b.txt" }, Files(_right));
    }

    [Fact]
    public void An_empty_mount_point_does_not_wipe_the_other_side()
    {
        Write(_left, "a.txt", "A");
        SyncOk();
        Directory.Move(_right, _right + "-away");
        Directory.CreateDirectory(_right);

        Assert.Equal(SyncState.FolderReplaced, Sync().State);
        Assert.Equal(new[] { "a.txt" }, Files(_left));
        Assert.Empty(Directory.EnumerateFileSystemEntries(_right));

        // Starting over merges.
        File.Delete(_state);
        SyncOk();
        Assert.Equal(new[] { "a.txt" }, Files(_right));
    }

    [Fact]
    public void Many_deletions_need_confirmation()
    {
        for (var i = 0; i < 10; i++) Write(_left, $"f{i}.txt", "x" + i);
        SyncOk();
        for (var i = 0; i < 8; i++) File.Delete(Path.Combine(_left, $"f{i}.txt"));

        Assert.Equal(SyncState.ConfirmDeletes, Sync().State);
        Assert.Equal(10, Files(_right).Length);
        Assert.Equal(SyncState.Ok, Sync(allowManyDeletes: true).State);
        Assert.Equal(2, Files(_right).Length);
        Assert.Equal(8, Deleted(_right).Length);
    }

    [Fact]
    public void Losing_the_remembered_state_never_deletes()
    {
        Write(_left, "a.txt", "A");
        Write(_left, "b.txt", "B");
        SyncOk();
        File.WriteAllText(_state, "{ damaged");
        File.Delete(Path.Combine(_left, "a.txt"));
        SyncOk();
        Assert.Equal(new[] { "a.txt", "b.txt" }, Files(_left));
    }

    [Fact]
    public void Clutter_and_excluded_files_stay_put()
    {
        _exclude = "*.tmp, node_modules";
        Write(_left, ".DS_Store", "x");
        Write(_left, "a.tmp", "x");
        Write(_left, "node_modules/lib.js", "x");
        Write(_left, "a.txt", "A");
        SyncOk();
        Assert.Equal(new[] { "a.txt" }, Files(_right));
    }

    [Fact]
    public void Excluding_an_already_synced_file_does_not_delete_it()
    {
        Write(_left, "a.log", "A");
        SyncOk();
        _exclude = "*.log";
        File.Delete(Path.Combine(_left, "a.log"));
        SyncOk();
        Assert.Equal(new[] { "a.log" }, Files(_right));
    }

    [Fact]
    public void Accented_names_in_mac_and_windows_form_are_the_same_file()
    {
        Write(_left, "Résumé".Normalize(NormalizationForm.FormD) + ".txt", "same");
        Write(_right, "Résumé".Normalize(NormalizationForm.FormC) + ".txt", "same");
        Assert.Empty(SyncOk().Actions);
        Assert.Single(Files(_left));
        Assert.Single(Files(_right));
    }

    [Fact]
    public void Syncing_a_folder_with_itself_is_refused()
    {
        Write(_left, "a.txt", "A");
        var outcome = new SyncEngine(_left, _left, _state).Run(false, CancellationToken.None);
        Assert.Equal(SyncState.Failed, outcome.State);
        Assert.Contains("same folder", outcome.Message);
    }

    [Fact]
    public void A_folder_already_being_synced_is_left_alone()
    {
        Write(_left, "a.txt", "A");
        SyncOk();
        using var held = new FileStream(Path.Combine(_right, SyncEngine.MetaFolder, "lock"),
            FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        Assert.Equal(SyncState.Busy, Sync().State);
    }

    [Fact]
    public void A_file_blocked_on_one_side_is_reported_and_not_deleted()
    {
        if (OperatingSystem.IsWindows()) return; // needs symlinks and names Windows forbids
        Write(_left, "a.txt", "A");
        Write(_left, "folder/b.txt", "B");
        SyncOk();
        // Replace synced items by links, and add a name Windows cannot hold.
        File.Delete(Path.Combine(_left, "a.txt"));
        File.CreateSymbolicLink(Path.Combine(_left, "a.txt"), "/etc/hosts");
        Directory.Delete(Path.Combine(_left, "folder"), true);
        Directory.CreateSymbolicLink(Path.Combine(_left, "folder"), "/etc");
        Write(_left, "what?.txt", "Q");

        var outcome = Sync();
        Assert.Equal(SyncState.Ok, outcome.State);
        Assert.Equal(3, outcome.Problems.Count);
        Assert.Equal(new[] { "a.txt", "folder/b.txt" }, Files(_right));
    }

    [Fact]
    public void Old_deleted_files_are_purged()
    {
        Write(_left, "a.txt", "A");
        SyncOk();
        var deleted = Path.Combine(_left, SyncEngine.MetaFolder, "deleted");
        var old = Directory.CreateDirectory(Path.Combine(deleted, DateTime.Now.AddDays(-31).ToString("yyyyMMdd-HHmmss"))).FullName;
        var recent = Directory.CreateDirectory(Path.Combine(deleted, DateTime.Now.AddDays(-29).ToString("yyyyMMdd-HHmmss"))).FullName;
        SyncOk();
        Assert.False(Directory.Exists(old));
        Assert.True(Directory.Exists(recent));
    }

    [Fact]
    public void Random_changes_always_end_with_equal_folders_and_no_lost_edits()
    {
        var random = new Random(12345);
        for (var round = 0; round < 60; round++)
        {
            var written = new List<string>();
            for (var i = random.Next(1, 8); i > 0; i--)
            {
                var root = random.Next(2) == 0 ? _left : _right;
                var rel = $"d{random.Next(3)}/f{random.Next(6)}.txt";
                if (random.Next(3) > 0)
                {
                    var text = $"round {round} edit {i}";
                    Write(root, rel, text);
                    written.RemoveAll(w => w.StartsWith(root + rel + "|"));
                    written.Add($"{root}{rel}|{text}");
                }
                else if (File.Exists(Path.Combine(root, rel)))
                {
                    File.Delete(Path.Combine(root, rel));
                    written.RemoveAll(w => w.StartsWith(root + rel + "|"));
                }
            }
            Assert.Equal(SyncState.Ok, Sync(allowManyDeletes: true).State);
            Assert.Equal(Files(_left), Files(_right));
            var contents = Files(_left).Select(f => Read(_left, f)).ToHashSet();
            Assert.Equal(contents, Files(_right).Select(f => Read(_right, f)).ToHashSet());
            Assert.All(written, w => Assert.Contains(w.Split('|')[1], contents));
        }
    }
}
