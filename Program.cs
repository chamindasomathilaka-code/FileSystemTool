using Avalonia;
using FileSystemTool.Sync;

namespace FileSystemTool;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log("Unhandled exception", e.ExceptionObject);
        TaskScheduler.UnobservedTaskException += (_, e) => { Log("Unobserved task exception", e.Exception); e.SetObserved(); };

        // The app keeps running in the background, so starting it again just shows its window.
        if (!SingleInstance.TryBecomeFirst()) return 0;
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont().LogToTrace();

    // Not next to the program: that may be read-only, and would break a signed macOS app.
    private static void Log(string title, object? error)
    {
        try
        {
            Directory.CreateDirectory(SyncService.DefaultDataFolder);
            File.AppendAllText(Path.Combine(SyncService.DefaultDataFolder, "error.log"), $"[{DateTime.Now:O}] {title}: {error}\n");
        }
        catch { }
    }
}
