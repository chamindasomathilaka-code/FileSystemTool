using System.Diagnostics;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace FileSystemTool.Sync;

/// <summary>
/// Turns what the user typed for the other computer's folder into a local path, connecting
/// the share on macOS when necessary. Accepts a plain path, \\pc\share\folder or
/// smb://user@pc/share/folder on either system.
/// </summary>
public sealed class RemoteLocation
{
    private readonly string _text;
    private bool _mountTried;

    public RemoteLocation(string text) => _text = text.Trim();

    public sealed record Share(string? User, string Host, string Name, string[] Folders)
    {
        public string Unc => $@"\\{Host}\{string.Join('\\', Folders.Prepend(Name))}";
        public string MountUrl =>
            $"smb://{(User == null ? "" : Uri.EscapeDataString(User) + "@")}{Host}/{Uri.EscapeDataString(Name)}";
    }

    /// <summary>Returns null for a plain path.</summary>
    /// <exception cref="FormatException">The address is incomplete or contains a password.</exception>
    public static Share? ParseShare(string text)
    {
        text = text.Trim();
        string? user = null;
        string rest;
        var isUrl = text.StartsWith("smb://", StringComparison.OrdinalIgnoreCase);
        if (isUrl) rest = text[6..];
        else if (text.StartsWith(@"\\") || text.StartsWith("//")) rest = text[2..].Replace('\\', '/');
        else return null;

        var parts = rest.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (isUrl) parts = parts.Select(Uri.UnescapeDataString).ToArray();
        if (parts.Length < 2)
            throw new FormatException("The network address needs a computer and a shared folder, e.g. smb://my-pc/Shared");

        var host = parts[0];
        var at = host.LastIndexOf('@');
        if (at >= 0 && isUrl)
        {
            user = host[..at];
            host = host[(at + 1)..];
            if (user.Contains(':'))
                throw new FormatException("Leave the password out of the address; macOS will ask for it and can remember it.");
        }
        if (!Regex.IsMatch(host, @"^[\w.\-]+$"))
            throw new FormatException($"'{host}' is not a valid computer name.");
        if (parts.Skip(1).Any(p => p is "." or ".."))
            throw new FormatException("The network address may not contain '..'.");
        return new Share(user, host, parts[1], parts[2..]);
    }

    /// <summary>Returns the folder's path, or null if it cannot be reached right now.</summary>
    /// <param name="retryLogin">Try to connect again even if an earlier attempt failed.</param>
    public async Task<string?> ResolveAsync(bool retryLogin, CancellationToken token)
    {
        var share = ParseShare(_text);
        if (share == null) return _text;

        // Ask quickly whether the computer is on; the system calls can hang for a minute.
        if (!await IsReachable(share.Host, token)) { _mountTried = false; return null; }
        if (OperatingSystem.IsWindows()) return share.Unc;
        if (!OperatingSystem.IsMacOS()) return null;

        if (FindMounted(share, await Capture("/sbin/mount", token)) is { } path) { _mountTried = false; return path; }

        // macOS may show a login window. Do not keep reopening it if the user dismissed it.
        if (_mountTried && !retryLogin) return null;
        _mountTried = true;
        await Capture("/usr/bin/osascript", token,
            "-e", "on run argv", "-e", "mount volume (item 1 of argv)", "-e", "end run", share.MountUrl);
        return FindMounted(share, await Capture("/sbin/mount", token));
    }

    private static readonly Regex _mountLine = new(
        @"^//(?:[^@/]*@)?(?<host>[^/]+)/(?<share>.+?) on (?<path>/.+) \(smbfs\b", RegexOptions.Multiline);

    /// <summary>Finds the share in the output of macOS's "mount" command.</summary>
    public static string? FindMounted(Share share, string mountOutput)
    {
        foreach (Match m in _mountLine.Matches(mountOutput))
            if (m.Groups["host"].Value.Equals(share.Host, StringComparison.OrdinalIgnoreCase) &&
                Uri.UnescapeDataString(m.Groups["share"].Value).Equals(share.Name, StringComparison.OrdinalIgnoreCase))
                return Path.Combine(share.Folders.Prepend(m.Groups["path"].Value).ToArray());
        return null;
    }

    private static async Task<bool> IsReachable(string host, CancellationToken token)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromSeconds(4));
        try
        {
            using var client = new TcpClient();
            await client.ConnectAsync(host, 445, limit.Token);
            return true;
        }
        catch (Exception ex) when (ex is SocketException or OperationCanceledException)
        {
            token.ThrowIfCancellationRequested();
            return false;
        }
    }

    private static async Task<string> Capture(string program, CancellationToken token, params string[] arguments)
    {
        var psi = new ProcessStartInfo(program) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in arguments) psi.ArgumentList.Add(a);
        using var process = Process.Start(psi)!;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromMinutes(2)); // long enough to type a password
        try
        {
            var error = process.StandardError.ReadToEndAsync(limit.Token);
            var output = await process.StandardOutput.ReadToEndAsync(limit.Token);
            await error;
            await process.WaitForExitAsync(limit.Token);
            return output;
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(); } catch (InvalidOperationException) { }
            token.ThrowIfCancellationRequested();
            return "";
        }
    }
}
