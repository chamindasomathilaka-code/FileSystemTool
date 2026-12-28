using System.Text.Json;

namespace FileSystemTool.Sync;

/// <summary>
/// Keeps all configured pairs in sync in the background: soon after a local change, and at
/// the pair's interval, which is also how remote changes and a returning computer are noticed
/// (change notifications are unreliable over network shares).
/// </summary>
public sealed class SyncService
{
    private readonly string _dataFolder;
    private readonly Action<Action> _onUi;
    private readonly Dictionary<string, Worker> _workers = new();
    private readonly CancellationTokenSource _stop = new();

    public List<SyncPair> Pairs { get; } = new();

    /// <summary>Raised on the UI thread with a line for the activity log.</summary>
    public event Action<string>? Logged;

    /// <summary>Set if the saved pairs could not be read.</summary>
    public string? LoadProblem { get; }

    public static string DefaultDataFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create),
        "FileSystemTool");

    /// <param name="onUi">Runs an action on the UI thread; pair properties are only changed there.</param>
    public SyncService(string dataFolder, Action<Action> onUi)
    {
        _dataFolder = dataFolder;
        _onUi = onUi;
        try
        {
            if (File.Exists(PairsFile))
                Pairs = JsonSerializer.Deserialize<List<SyncPair>>(File.ReadAllText(PairsFile)) ?? new();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            LoadProblem = $"Could not read the saved sync folders: {ex.Message}";
            try { File.Copy(PairsFile, PairsFile + ".damaged", overwrite: true); } catch (IOException) { }
        }
    }

    private string PairsFile => Path.Combine(_dataFolder, "sync-pairs.json");
    private string BaselineFile(SyncPair pair) => Path.Combine(_dataFolder, "sync-state", pair.Id + ".json");

    public void Start() { foreach (var pair in Pairs) StartWorker(pair); }

    private void StartWorker(SyncPair pair)
    {
        var worker = new Worker(this, pair, _stop.Token);
        _workers[pair.Id] = worker;
        worker.Loop = Task.Run(worker.RunLoop);
    }

    public void Save() =>
        AtomicFile.WriteAllText(PairsFile, JsonSerializer.Serialize(Pairs, new JsonSerializerOptions { WriteIndented = true }));

    /// <summary>Explains why a new pair cannot be used, or returns null if it can.</summary>
    public string? Validate(string local, string remote)
    {
        if (!Directory.Exists(local)) return "The folder on this computer was not found.";
        if (!Path.IsPathFullyQualified(local)) return "Enter the full path of the folder on this computer.";
        if (remote == "") return "Enter the folder on the other computer.";
        try
        {
            if (RemoteLocation.ParseShare(remote) == null)
            {
                if (!Path.IsPathFullyQualified(remote)) return "Enter the full path or network address of the other folder.";
                if (Overlaps(local, remote)) return "The two folders must be separate; one cannot be inside the other.";
            }
        }
        catch (FormatException ex) { return ex.Message; }
        if (Pairs.Any(p => Overlaps(p.LocalPath, local)))
            return "This folder, or one inside or around it, is already being synced.";
        return null;
    }

    private static bool Overlaps(string a, string b)
    {
        static string Norm(string p) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(p)) + Path.DirectorySeparatorChar;
        a = Norm(a); b = Norm(b);
        return a.StartsWith(b, StringComparison.OrdinalIgnoreCase) || b.StartsWith(a, StringComparison.OrdinalIgnoreCase);
    }

    public void Add(SyncPair pair)
    {
        Pairs.Add(pair);
        Save();
        StartWorker(pair);
    }

    /// <summary>Stops syncing the pair. The files on both sides stay where they are.</summary>
    public async Task RemoveAsync(SyncPair pair)
    {
        Pairs.Remove(pair);
        Save();
        if (_workers.Remove(pair.Id, out var worker)) await worker.StopAsync();
        try { File.Delete(BaselineFile(pair)); } catch (IOException) { }
    }

    public void SetEnabled(SyncPair pair, bool enabled)
    {
        pair.Enabled = enabled;
        Save();
        if (!_workers.TryGetValue(pair.Id, out var worker)) return;
        if (enabled) worker.Wake(); else worker.CancelRun();
    }

    public void SyncNow(SyncPair pair, bool allowManyDeletes = false, bool startOver = false)
    {
        if (_workers.TryGetValue(pair.Id, out var worker)) worker.RequestRun(allowManyDeletes, startOver);
    }

    public Task StopAsync()
    {
        _stop.Cancel();
        return Task.WhenAll(_workers.Values.Select(w => w.Loop));
    }

    private sealed class Worker
    {
        private readonly SyncService _service;
        private readonly SyncPair _pair;
        private readonly CancellationTokenSource _stop;
        private readonly SemaphoreSlim _wake = new(0);
        private readonly RemoteLocation _remote;
        private readonly object _gate = new();
        private CancellationTokenSource? _run;
        private (bool Manual, bool ManyDeletes, bool StartOver) _request;
        private FileSystemWatcher? _watcher;
        private string _lastProblems = "";

        public Task Loop { get; set; } = Task.CompletedTask;

        public Worker(SyncService service, SyncPair pair, CancellationToken stop)
        {
            _service = service;
            _pair = pair;
            _remote = new RemoteLocation(pair.RemotePath);
            _stop = CancellationTokenSource.CreateLinkedTokenSource(stop);
        }

        public void Wake() => _wake.Release();

        public void RequestRun(bool manyDeletes, bool startOver)
        {
            lock (_gate) _request = (true, _request.ManyDeletes | manyDeletes, _request.StartOver | startOver);
            Wake();
        }

        public void CancelRun() { lock (_gate) _run?.Cancel(); }

        public async Task StopAsync() { _stop.Cancel(); await Loop; }

        public async Task RunLoop()
        {
            try
            {
                while (true)
                {
                    (bool Manual, bool ManyDeletes, bool StartOver) request;
                    lock (_gate) { request = _request; _request = default; }
                    if (_pair.Enabled || request.Manual) await RunOnce(request);

                    var woken = await _wake.WaitAsync(TimeSpan.FromSeconds(Math.Max(5, _pair.IntervalSeconds)), _stop.Token);
                    bool manual;
                    lock (_gate) manual = _request.Manual;
                    // Let a burst of local changes finish before syncing.
                    if (woken && !manual) await Task.Delay(TimeSpan.FromSeconds(2), _stop.Token);
                    while (_wake.Wait(0)) { }
                }
            }
            catch (OperationCanceledException) { }
            finally { _watcher?.Dispose(); }
        }

        private async Task RunOnce((bool Manual, bool ManyDeletes, bool StartOver) request)
        {
            CancellationTokenSource run;
            lock (_gate) run = _run = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
            SyncOutcome outcome;
            try
            {
                if (request.Manual) SetStatus("Syncing…");
                WatchLocal();
                var remote = await _remote.ResolveAsync(retryLogin: request.Manual, run.Token);
                if (remote == null)
                    outcome = new SyncOutcome { State = SyncState.Offline, Message = "The other computer is not available right now." };
                else
                {
                    if (request.StartOver) File.Delete(_service.BaselineFile(_pair));
                    outcome = new SyncEngine(_pair.LocalPath, remote, _service.BaselineFile(_pair), _pair.Exclude,
                                             "this computer", "other computer").Run(request.ManyDeletes, run.Token);
                }
            }
            catch (OperationCanceledException)
            {
                _stop.Token.ThrowIfCancellationRequested();
                return; // paused
            }
            catch (Exception ex)
            {
                // A failure in one run must not end background syncing for good.
                outcome = new SyncOutcome { State = SyncState.Failed, Message = ex.Message };
            }
            finally
            {
                lock (_gate) _run = null;
                run.Dispose();
            }
            Report(outcome);
        }

        private void WatchLocal()
        {
            if (_watcher != null || !Directory.Exists(_pair.LocalPath)) return;
            try
            {
                var watcher = new FileSystemWatcher(_pair.LocalPath) { IncludeSubdirectories = true };
                void Notice(string? name)
                {
                    if (name?.StartsWith(SyncEngine.MetaFolder) != true) Wake();
                }
                watcher.Changed += (_, e) => Notice(e.Name);
                watcher.Created += (_, e) => Notice(e.Name);
                watcher.Deleted += (_, e) => Notice(e.Name);
                watcher.Renamed += (_, e) => Notice(e.Name);
                // Recreate it on the next run (e.g. the folder was on a disk that was unplugged).
                watcher.Error += (_, _) => { Interlocked.CompareExchange(ref _watcher, null, watcher); watcher.Dispose(); Wake(); };
                _watcher = watcher;
                watcher.EnableRaisingEvents = true;
            }
            catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
            {
                _watcher = null; // the interval still catches changes
            }
        }

        private void SetStatus(string status) => _service._onUi(() => _pair.Status = status);

        private void Report(SyncOutcome o)
        {
            var status = o.State switch
            {
                SyncState.Ok when o.Problems.Count > 0 => $"Synced, {o.Problems.Count} file(s) skipped",
                SyncState.Ok => "Up to date",
                SyncState.Offline => "Waiting for the other computer",
                SyncState.Busy => "Waiting for another sync",
                SyncState.FolderReplaced or SyncState.ConfirmDeletes => "Needs your attention — click Sync Now",
                _ => "Failed: " + o.Message
            };

            var lines = new List<string>(o.Actions);
            // The same problem comes back on every run; only log it when something changed.
            var problems = string.Join('\n', o.Problems.Prepend(o.Message).Where(p => p != ""));
            if (problems != _lastProblems && problems != "") lines.AddRange(problems.Split('\n'));
            _lastProblems = problems;

            _service._onUi(() =>
            {
                _pair.State = o.State;
                _pair.StateMessage = o.Message;
                _pair.Status = status;
                if (o.State == SyncState.Ok) _pair.LastSynced = DateTime.Now;
                if (o.Actions.Count > 0) _service.TrySave();
                foreach (var line in lines) _service.Logged?.Invoke($"{DateTime.Now:HH:mm:ss}  {line}");
            });
        }
    }

    private void TrySave()
    {
        try { Save(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Logged?.Invoke($"Could not save settings: {ex.Message}");
        }
    }
}
