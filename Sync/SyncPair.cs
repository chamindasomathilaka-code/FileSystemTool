using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;

namespace FileSystemTool.Sync;

/// <summary>A configured pair of folders plus its live status for the UI.</summary>
public sealed class SyncPair : INotifyPropertyChanged
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string LocalPath { get; set; } = "";
    /// <summary>A path or network address; see <see cref="RemoteLocation"/>.</summary>
    public string RemotePath { get; set; } = "";
    public string Exclude { get; set; } = "";
    public int IntervalSeconds { get; set; } = 60;

    private bool _enabled = true;
    public bool Enabled { get => _enabled; set { _enabled = value; Changed(); Changed(nameof(StatusDisplay)); } }

    private DateTime? _lastSynced;
    public DateTime? LastSynced { get => _lastSynced; set { _lastSynced = value; Changed(); Changed(nameof(LastSyncedDisplay)); } }

    private string _status = "Waiting…";
    [JsonIgnore]
    public string Status { get => _status; set { _status = value; Changed(); Changed(nameof(StatusDisplay)); } }

    [JsonIgnore] public SyncState State { get; set; }
    [JsonIgnore] public string StateMessage { get; set; } = "";
    [JsonIgnore] public string StatusDisplay => Enabled ? Status : "Paused";
    [JsonIgnore] public string LastSyncedDisplay => LastSynced?.ToString("yyyy-MM-dd  HH:mm:ss") ?? "never";

    public event PropertyChangedEventHandler? PropertyChanged;
    private void Changed([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
