using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FileSystemTool.Services;
using FileSystemTool.Sync;
using FileSystemTool.Tests;

[assembly: AvaloniaTestApplication(typeof(TestAppBuilder))]

namespace FileSystemTool.Tests;

public static class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UseSkia()
        .WithInterFont()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}

/// <summary>Clicks through every tab. Set FST_SCREENSHOTS to a folder to save pictures.</summary>
public sealed class UiTests
{
    [AvaloniaFact]
    public async Task Every_tab_works()
    {
        using var temp = new TempFolder();
        string left = temp.Sub("Mac"), right = temp.Sub("PC"), dest = temp.Sub("Dest");
        File.WriteAllText(Path.Combine(left, "notes.txt"), "one\nneedle here\n");
        File.WriteAllText(Path.Combine(right, "notes.txt"), "different");
        File.WriteAllText(Path.Combine(left, "left.txt"), "L");
        File.WriteAllText(Path.Combine(right, "right.txt"), "R");

        var window = new MainWindow();
        window.Show();
        var tabs = window.GetVisualDescendants().OfType<TabControl>().First();

        window.SearchFolderPath.Text = left;
        window.SearchKeyword.Text = "needle";
        Click(window.SearchButton);
        await Until(() => window.SearchStatusText.Text!.StartsWith("Done — 1 match"));
        Picture(window, "search");

        tabs.SelectedIndex = 1;
        window.LeftFolderPath.Text = left;
        window.RightFolderPath.Text = right;
        Click(window.CompareButton);
        await Until(() => window.CompareStatusText.Text!.StartsWith("Total: 3"));
        Picture(window, "compare");

        tabs.SelectedIndex = 2;
        window.CopySourcePath.Text = left;
        window.CopyDestPath.Text = dest;
        Click(window.FindCopyFilesButton);
        await Until(() => window.CopyStatusText.Text!.StartsWith("2 file(s) found"));
        Picture(window, "copy");
        Click(window.CopyFilesButton);
        await Until(() => window.OwnedWindows.Count == 1);
        Picture(window.OwnedWindows[0], "dialog");
        Click(window.OwnedWindows[0].GetVisualDescendants().OfType<Button>().Single(b => b.IsDefault));
        await Until(() => File.Exists(Path.Combine(dest, "left.txt")) && window.OwnedWindows.Count == 1);
        window.OwnedWindows[0].Close();

        tabs.SelectedIndex = 3;
        var service = new SyncService(temp.Sub("data"), a => Dispatcher.UIThread.Post(a));
        window.SyncTabView.Attach(service);
        Dispatcher.UIThread.RunJobs();
        window.SyncTabView.LocalPathBox.Text = left;
        window.SyncTabView.RemotePathBox.Text = right;
        Click(window.SyncTabView.GetVisualDescendants().OfType<Button>().Single(b => b.Content is "Start Syncing"));
        await Until(() => window.OwnedWindows.Count == 1);
        Click(window.OwnedWindows[0].GetVisualDescendants().OfType<Button>().Single(b => b.IsDefault));
        await Until(() => service.Pairs.SingleOrDefault()?.Status == "Up to date");
        Assert.True(File.Exists(Path.Combine(right, "left.txt")));
        Assert.True(File.Exists(Path.Combine(left, "right.txt")));
        Assert.True(window.SyncTabView.SyncNowButton.IsEnabled);
        Picture(window, "sync");
        await service.StopAsync();
        window.Close();
    }

    [Fact]
    public void Paths_cannot_escape_the_root()
    {
        var root = Path.GetTempPath(); // ends in a separator, as macOS folder pickers may return
        Assert.NotNull(FileOperations.ResolveInside(root, "a/b.txt"));
        Assert.Null(FileOperations.ResolveInside(root, "../b.txt"));
    }

    private static void Click(Button button)
    {
        Assert.True(button.IsEffectivelyEnabled);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    private static async Task Until(Func<bool> condition)
    {
        for (var i = 0; !condition(); i++)
        {
            Assert.True(i < 600, "timed out");
            await Task.Delay(50);
        }
    }

    private static void Picture(Window window, string name)
    {
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        var frame = window.CaptureRenderedFrame();
        if (Environment.GetEnvironmentVariable("FST_SCREENSHOTS") is { Length: > 0 } folder)
            frame!.Save(Path.Combine(folder, name + ".png"));
    }
}
