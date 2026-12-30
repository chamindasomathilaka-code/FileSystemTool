using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Platform;
using Avalonia.Threading;
using FileSystemTool.Sync;

namespace FileSystemTool;

public partial class App : Application
{
    private SyncService? _sync;
    private MainWindow? _window;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            _sync = new SyncService(SyncService.DefaultDataFolder, action => Dispatcher.UIThread.Post(action));
            _window = new MainWindow();
            _window.SyncTabView.Attach(_sync);

            // Closing the window keeps syncing in the background; quitting is in the tray menu
            // (or the application menu on macOS). With nothing to sync, closing quits.
            _window.Closing += (_, e) =>
            {
                if (e.CloseReason != WindowCloseReason.WindowClosing) return;
                if (_sync.Pairs.Any(p => p.Enabled)) { e.Cancel = true; _window.Hide(); }
                else Dispatcher.UIThread.Post(() => desktop.Shutdown());
            };
            desktop.MainWindow = _window;
            desktop.Exit += (_, _) => _sync.StopAsync().Wait(TimeSpan.FromSeconds(5));

            AddTrayIcon(desktop);
            SingleInstance.ShowRequested += () => Dispatcher.UIThread.Post(ShowWindow);
            if (this.TryGetFeature<IActivatableLifetime>() is { } activatable)
                activatable.Activated += (_, e) => { if (e.Kind == ActivationKind.Reopen) ShowWindow(); };

            _sync.Start();
        }
        base.OnFrameworkInitializationCompleted();
    }

    private void ShowWindow()
    {
        if (_window == null) return;
        _window.Show();
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        _window.Activate();
    }

    private void AddTrayIcon(IClassicDesktopStyleApplicationLifetime desktop)
    {
        var open = new NativeMenuItem("Open File System Tool");
        open.Click += (_, _) => ShowWindow();
        var sync = new NativeMenuItem("Sync All Now");
        sync.Click += (_, _) => { foreach (var pair in _sync!.Pairs.Where(p => p.Enabled)) _sync.SyncNow(pair); };
        var quit = new NativeMenuItem("Quit");
        quit.Click += (_, _) => desktop.Shutdown();

        var icon = new TrayIcon
        {
            Icon = new WindowIcon(AssetLoader.Open(new Uri("avares://FileSystemTool/icon.png"))),
            ToolTipText = "File System Tool",
            Menu = new NativeMenu { Items = { open, sync, new NativeMenuItemSeparator(), quit } }
        };
        icon.Clicked += (_, _) => ShowWindow();
        TrayIcon.SetIcons(this, new TrayIcons { icon });
    }
}
