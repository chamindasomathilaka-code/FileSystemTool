using System.Diagnostics;

namespace FileSystemTool.Services;

/// <summary>Hands files over to the operating system's file manager and default apps.</summary>
public static class Shell
{
    public static string RevealLabel =>
        OperatingSystem.IsWindows() ? "Reveal in Explorer" :
        OperatingSystem.IsMacOS()   ? "Reveal in Finder" : "Show in File Manager";

    // SEV-1 FIX: Use ArgumentList instead of a hand-built argument string so that
    // file paths containing quotes or special characters cannot break out of the
    // argument boundary (argument-injection prevention).
    public static void Reveal(string path)
    {
        var fullPath = Path.GetFullPath(path);
        var isFile = File.Exists(fullPath);
        if (!isFile && !Directory.Exists(fullPath)) return;

        if (OperatingSystem.IsWindows())
        {
            if (isFile) Run("explorer.exe", "/select,", fullPath);
            else Run("explorer.exe", fullPath);
        }
        else if (OperatingSystem.IsMacOS())
        {
            if (isFile) Run("/usr/bin/open", "-R", fullPath);
            else Run("/usr/bin/open", fullPath);
        }
        else
        {
            Run("xdg-open", isFile ? Path.GetDirectoryName(fullPath)! : fullPath);
        }
    }

    // SEV-2 FIX: Only open files whose extension is on a known safe list of
    // document/text types so we never silently execute .bat/.cmd/.exe etc.
    private static readonly HashSet<string> _safeOpenExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".txt", ".log", ".csv", ".xml", ".json", ".yaml", ".yml",
        ".html", ".htm", ".md", ".ini", ".cfg", ".cs", ".vb",
        ".ts", ".js", ".py", ".java", ".cpp", ".c", ".h",
        ".css", ".scss", ".sql", ".sh", ".ps1", ".toml",
        ".rtf", ".pdf", ".docx", ".xlsx", ".pptx"
    };

    /// <summary>Opens a file in its default app. Returns a message if it was not opened.</summary>
    public static string? OpenFile(string filePath)
    {
        if (!File.Exists(filePath)) return "The file no longer exists.";
        var ext = Path.GetExtension(filePath);
        if (!_safeOpenExtensions.Contains(ext))
            return $"Opening files with extension '{ext}' is not permitted for safety reasons.";
        try
        {
            Process.Start(new ProcessStartInfo(filePath) { UseShellExecute = true })?.Dispose();
            return null;
        }
        catch (Exception ex) { return ex.Message; }
    }

    private static void Run(string program, params string[] arguments)
    {
        var psi = new ProcessStartInfo(program) { UseShellExecute = false };
        foreach (var a in arguments) psi.ArgumentList.Add(a);
        try { Process.Start(psi)?.Dispose(); }
        catch (System.ComponentModel.Win32Exception) { /* no file manager available */ }
    }
}
