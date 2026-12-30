using System.IO.Pipes;
using FileSystemTool.Sync;

namespace FileSystemTool;

/// <summary>Lets only one copy run per user; later copies ask the first to show its window.</summary>
internal static class SingleInstance
{
    private static readonly string _pipeName = "FileSystemTool-" + Environment.UserName;
    private static FileStream? _lock;

    public static event Action? ShowRequested;

    public static bool TryBecomeFirst()
    {
        try
        {
            Directory.CreateDirectory(SyncService.DefaultDataFolder);
            _lock = new FileStream(Path.Combine(SyncService.DefaultDataFolder, "running.lock"),
                                   FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException)
        {
            try
            {
                using var pipe = new NamedPipeClientStream(".", _pipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly);
                pipe.Connect(2000);
            }
            catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException) { }
            return false;
        }
        _ = Task.Run(Listen);
        return true;
    }

    private static async Task Listen()
    {
        while (true)
        {
            try
            {
                using var pipe = new NamedPipeServerStream(_pipeName, PipeDirection.In, 1,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync();
                ShowRequested?.Invoke();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                await Task.Delay(TimeSpan.FromSeconds(5));
            }
        }
    }
}
