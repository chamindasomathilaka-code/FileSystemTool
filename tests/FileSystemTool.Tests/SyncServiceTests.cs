using System.Diagnostics;
using FileSystemTool.Sync;

namespace FileSystemTool.Tests;

public sealed class SyncServiceTests
{
    [Fact]
    public async Task Syncs_in_the_background_and_resumes_when_the_other_side_returns()
    {
        using var temp = new TempFolder();
        string local = temp.Sub("local"), remote = temp.Sub("remote"), data = temp.Sub("data");
        var service = new SyncService(data, a => a());
        Assert.Null(service.Validate(local, remote));
        File.WriteAllText(Path.Combine(remote, "from-remote.txt"), "R");
        var pair = new SyncPair { LocalPath = local, RemotePath = remote, IntervalSeconds = 5 };
        service.Add(pair);
        await Until(() => File.Exists(Path.Combine(local, "from-remote.txt")));

        Directory.Move(remote, remote + "-away");
        service.SyncNow(pair);
        await Until(() => pair.State == SyncState.Offline);
        File.WriteAllText(Path.Combine(local, "made-offline.txt"), "L");
        Directory.Move(remote + "-away", remote);
        await Until(() => File.Exists(Path.Combine(remote, "made-offline.txt")));

        await service.StopAsync();
        var reloaded = Assert.Single(new SyncService(data, a => a()).Pairs);
        Assert.Equal(local, reloaded.LocalPath);
    }

    [Fact]
    public void Unusable_pairs_are_refused()
    {
        using var temp = new TempFolder();
        var local = temp.Sub("local");
        var service = new SyncService(temp.Sub("data"), a => a());
        Assert.NotNull(service.Validate(Path.Combine(local, "missing"), temp.Sub("r")));
        Assert.NotNull(service.Validate(local, Path.Combine(local, "inside")));
        Assert.NotNull(service.Validate(local, temp.Root));
        Assert.NotNull(service.Validate(local, "relative"));
        Assert.NotNull(service.Validate(local, "smb://pc"));
        Assert.Null(service.Validate(local, "smb://pc/Share"));
    }

    private static async Task Until(Func<bool> condition)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(30), "timed out");
            await Task.Delay(50);
        }
    }
}

public sealed class RemoteLocationTests
{
    [Theory]
    [InlineData(@"\\my-pc\Shared Docs\Work")]
    [InlineData("smb://my-pc/Shared%20Docs/Work")]
    [InlineData("smb://my-pc/Shared Docs/Work/")]
    public void Both_address_styles_mean_the_same(string text)
    {
        var share = RemoteLocation.ParseShare(text)!;
        Assert.Equal(@"\\my-pc\Shared Docs\Work", share.Unc);
        Assert.Equal("smb://my-pc/Shared%20Docs", share.MountUrl);
    }

    [Fact]
    public void User_name_is_kept_for_connecting() =>
        Assert.Equal("smb://jo@192.168.1.5/Data", RemoteLocation.ParseShare("smb://jo@192.168.1.5/Data")!.MountUrl);

    [Theory]
    [InlineData("smb://pc")]
    [InlineData("smb://jo:secret@pc/Data")]
    [InlineData("smb://pc/Data/../Other")]
    [InlineData("smb://p c/Data")]
    public void Bad_addresses_are_refused(string text) =>
        Assert.Throws<FormatException>(() => RemoteLocation.ParseShare(text));

    [Fact]
    public void Plain_paths_are_not_shares() => Assert.Null(RemoteLocation.ParseShare("/Volumes/Data"));

    [Fact]
    public void Finds_the_mounted_share()
    {
        const string mounts = """
            /dev/disk3s1s1 on / (apfs, sealed, local, read-only, journaled)
            //jo@other/Shared%20Docs on /Volumes/Other (smbfs, nodev, nosuid, mounted by jo)
            //jo@MY-PC/Shared%20Docs on /Volumes/Shared Docs-1 (smbfs, nodev, nosuid, mounted by jo)
            """;
        var share = RemoteLocation.ParseShare("smb://my-pc/Shared Docs/Work")!;
        Assert.Equal(Path.Combine("/Volumes/Shared Docs-1", "Work"), RemoteLocation.FindMounted(share, mounts));
        Assert.Null(RemoteLocation.FindMounted(share with { Name = "Nope" }, mounts));
    }
}

/// <summary>
/// Runs against a real SMB share when FST_TEST_SHARE is set to its address and
/// FST_TEST_SHARE_FOLDER to the shared folder itself, as CI does on Windows and macOS.
/// </summary>
public sealed class RealShareTests
{
    [Fact]
    public async Task Syncs_both_ways_over_smb()
    {
        var address = Environment.GetEnvironmentVariable("FST_TEST_SHARE");
        var shared = Environment.GetEnvironmentVariable("FST_TEST_SHARE_FOLDER");
        if (string.IsNullOrEmpty(address) || string.IsNullOrEmpty(shared)) return;

        var path = await new RemoteLocation(address).ResolveAsync(false, CancellationToken.None);
        Assert.NotNull(path);
        using var temp = new TempFolder();
        var local = temp.Sub("local");
        SyncOutcome Sync()
        {
            var o = new SyncEngine(local, path, Path.Combine(temp.Root, "state.json")).Run(false, CancellationToken.None);
            Assert.True(o.State == SyncState.Ok && o.Problems.Count == 0, $"{o.State} {o.Message} {string.Join("; ", o.Problems)}");
            return o;
        }

        File.WriteAllText(Path.Combine(local, "Résumé.txt"), "from here");
        Directory.CreateDirectory(Path.Combine(shared, "sub"));
        File.WriteAllText(Path.Combine(shared, "sub", "b.txt"), "from there");
        Assert.Equal(2, Sync().Copied);
        Assert.Equal("from here", File.ReadAllText(Path.Combine(shared, "Résumé.txt")));
        Assert.Equal("from there", File.ReadAllText(Path.Combine(local, "sub", "b.txt")));
        Assert.Empty(Sync().Actions);

        File.WriteAllText(Path.Combine(local, "sub", "b.txt"), "edited here");
        Assert.Equal(1, Sync().Copied);
        Assert.Equal("edited here", File.ReadAllText(Path.Combine(shared, "sub", "b.txt")));

        File.Delete(Path.Combine(local, "sub", "b.txt"));
        Directory.Delete(Path.Combine(local, "sub"));
        Assert.Equal(1, Sync().Deleted);
        Assert.False(File.Exists(Path.Combine(shared, "sub", "b.txt")));
        Assert.Empty(Sync().Actions);
    }
}
