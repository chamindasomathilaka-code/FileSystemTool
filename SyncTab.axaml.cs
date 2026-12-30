using System.Collections.ObjectModel;
using Avalonia.Controls;
using Avalonia.Interactivity;
using FileSystemTool.Services;
using FileSystemTool.Sync;

namespace FileSystemTool;

public partial class SyncTab : UserControl
{
    private const int MaxLogLines = 500;

    private readonly ObservableCollection<SyncPair> _pairs = new();
    private readonly ObservableCollection<string> _log = new();
    private SyncService? _service;

    public SyncTab()
    {
        InitializeComponent();
        PairsGrid.ItemsSource = _pairs;
        LogList.ItemsSource = _log;
        RemotePathBox.Watermark = OperatingSystem.IsWindows()
            ? @"\\my-mac\Shared\Folder"
            : "smb://user@my-pc/Shared/Folder";
        Dialogs.AcceptFolderDrops(LocalPathBox);
        Dialogs.AcceptFolderDrops(RemotePathBox);
    }

    internal void Attach(SyncService service)
    {
        _service = service;
        service.Logged += Log;
        foreach (var pair in service.Pairs) _pairs.Add(pair);
        if (service.LoadProblem != null) Log(service.LoadProblem);
        if (_pairs.Count > 0) PairsGrid.SelectedIndex = 0;
    }

    private void Log(string line)
    {
        _log.Insert(0, line); // newest first
        if (_log.Count > MaxLogLines) _log.RemoveAt(MaxLogLines);
    }

    private Window Owner => (Window)TopLevel.GetTopLevel(this)!;
    private SyncPair? Selected => PairsGrid.SelectedItem as SyncPair;

    private async void BrowseLocal_Click(object? sender, RoutedEventArgs e) => await Dialogs.BrowseInto(this, LocalPathBox);
    private async void BrowseRemote_Click(object? sender, RoutedEventArgs e) => await Dialogs.BrowseInto(this, RemotePathBox);

    private async void Add_Click(object? sender, RoutedEventArgs e)
    {
        if (_service == null) return;
        var local = (LocalPathBox.Text ?? "").Trim();
        var remote = (RemotePathBox.Text ?? "").Trim();

        var problem = _service.Validate(local, remote);
        if (!int.TryParse(IntervalBox.Text, out var interval) || interval is < 5 or > 86400)
            problem ??= "Check every: enter a number of seconds from 5 to 86400.";
        if (problem != null)
        {
            await Dialogs.Show(Owner, "Cannot Sync", problem);
            return;
        }

        if (!await Dialogs.Confirm(Owner, "Start Syncing",
                $"This computer:   {local}\nOther computer:  {remote}\n\n" +
                "The first sync combines both folders and deletes nothing.\n\n" +
                "After that, adding, changing or deleting a file on one side does the same on the other. " +
                "Deleted files are kept for 30 days, and if a file was edited on both sides you keep both versions.",
                "Start Syncing", "Cancel")) return;

        var pair = new SyncPair { LocalPath = local, RemotePath = remote, IntervalSeconds = interval, Exclude = (ExcludeBox.Text ?? "").Trim() };
        try { _service.Add(pair); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _service.Pairs.Remove(pair);
            await Dialogs.Show(Owner, "Cannot Sync", $"Could not save the settings:\n{ex.Message}");
            return;
        }
        _pairs.Add(pair);
        PairsGrid.SelectedItem = pair;
        LocalPathBox.Text = RemotePathBox.Text = ExcludeBox.Text = "";
    }

    private async void SyncNow_Click(object? sender, RoutedEventArgs e)
    {
        if (_service == null || Selected is not { } pair) return;
        switch (pair.State)
        {
            case SyncState.ConfirmDeletes:
                if (await Dialogs.Confirm(Owner, "Delete Many Files?",
                        $"{pair.StateMessage}\n\nIf you continue they are also removed from the other side, and kept there for 30 days.",
                        "Delete Them", "Cancel"))
                    _service.SyncNow(pair, allowManyDeletes: true);
                break;
            case SyncState.FolderReplaced:
                if (await Dialogs.Confirm(Owner, "Folder Changed",
                        $"{pair.StateMessage}\n\nYou can start over with the folders as they are now. " +
                        "This combines both folders and deletes nothing.",
                        "Start Over", "Cancel"))
                    _service.SyncNow(pair, startOver: true);
                break;
            default:
                _service.SyncNow(pair);
                break;
        }
    }

    private void Pause_Click(object? sender, RoutedEventArgs e)
    {
        if (Selected is not { } pair) return;
        _service?.SetEnabled(pair, !pair.Enabled);
        UpdateButtons();
    }

    private async void ShowDeleted_Click(object? sender, RoutedEventArgs e)
    {
        if (Selected is not { } pair) return;
        var folder = Path.Combine(pair.LocalPath, SyncEngine.MetaFolder, "deleted");
        if (Directory.Exists(folder)) Shell.Reveal(folder);
        else await Dialogs.Show(Owner, "Deleted Files", "Nothing has been deleted on this computer by syncing.");
    }

    private async void Remove_Click(object? sender, RoutedEventArgs e)
    {
        if (_service == null || Selected is not { } pair) return;
        if (!await Dialogs.Confirm(Owner, "Stop Syncing",
                "Stop syncing these folders?\n\nAll files stay where they are on both computers.",
                "Stop Syncing", "Cancel")) return;
        _pairs.Remove(pair);
        await _service.RemoveAsync(pair);
    }

    private void PairsGrid_SelectionChanged(object? sender, SelectionChangedEventArgs e) => UpdateButtons();

    private void UpdateButtons()
    {
        var pair = Selected;
        SyncNowButton.IsEnabled = PauseButton.IsEnabled = DeletedButton.IsEnabled = RemoveButton.IsEnabled = pair != null;
        PauseButton.Content = pair is { Enabled: false } ? "Resume" : "Pause";
    }
}
