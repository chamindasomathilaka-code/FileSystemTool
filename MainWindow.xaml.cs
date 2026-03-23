using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using FileSystemTool.Models;
using Microsoft.Win32;

namespace FileSystemTool;

public partial class MainWindow : Window
{
    private readonly ObservableCollection<SearchResult>  _searchResults  = new();
    private readonly ObservableCollection<CompareResult>  _compareResults = new();
    private readonly ObservableCollection<CopyFileItem>   _copyItems      = new();

    private CancellationTokenSource? _searchCts;
    private CancellationTokenSource? _compareCts;
    private CancellationTokenSource? _findCts;

    // Last successfully compared folders (used by sync operations)
    private string _lastLeftFolder  = string.Empty;
    private string _lastRightFolder = string.Empty;

    public MainWindow()
    {
        InitializeComponent();
        SearchResultsGrid.ItemsSource  = _searchResults;
        CompareResultsGrid.ItemsSource = _compareResults;
        CopyFilesGrid.ItemsSource      = _copyItems;
    }

    // =========================================================
    //  SHARED HELPERS
    // =========================================================

    // SEV-1 FIX: Use ArgumentList instead of a hand-built argument string so that
    // file paths containing quotes or special characters cannot break out of the
    // argument boundary (argument-injection prevention).
    private static void RevealInExplorer(string filePath)
    {
        var fullPath = Path.GetFullPath(filePath); // normalise / resolve any traversal
        if (File.Exists(fullPath))
        {
            var psi = new ProcessStartInfo("explorer.exe")
            {
                UseShellExecute = false
            };
            psi.ArgumentList.Add("/select,");
            psi.ArgumentList.Add(fullPath);
            Process.Start(psi);
        }
        else if (Directory.Exists(fullPath))
        {
            var psi = new ProcessStartInfo("explorer.exe")
            {
                UseShellExecute = false
            };
            psi.ArgumentList.Add(fullPath);
            Process.Start(psi);
        }
    }

    // SEV-2 FIX: Only open files whose extension is on a known safe list of
    // document/text types so we never silently execute .bat/.cmd/.exe etc.
    private static readonly HashSet<string> _safeOpenExtensions = new(
        StringComparer.OrdinalIgnoreCase)
    {
        ".txt", ".log", ".csv", ".xml", ".json", ".yaml", ".yml",
        ".html", ".htm", ".md", ".ini", ".cfg", ".cs", ".vb",
        ".ts", ".js", ".py", ".java", ".cpp", ".c", ".h",
        ".css", ".scss", ".sql", ".sh", ".ps1", ".toml",
        ".rtf", ".pdf", ".docx", ".xlsx", ".pptx"
    };

    private static void OpenFile(string filePath)
    {
        if (!File.Exists(filePath)) return;
        var ext = Path.GetExtension(filePath);
        if (!_safeOpenExtensions.Contains(ext))
        {
            MessageBox.Show(
                $"Opening files with extension '{ext}' is not permitted for safety reasons.",
                "Blocked", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        Process.Start(new ProcessStartInfo(filePath) { UseShellExecute = true });
    }

    /// <summary>Allow folder or file drops on any TextBox that has AllowDrop=True.</summary>
    private void FolderPath_PreviewDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop)
            ? DragDropEffects.Copy
            : DragDropEffects.None;
        e.Handled = true;
    }

    private static string? ExtractFolderFromDrop(DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return null;
        var paths = (string[])e.Data.GetData(DataFormats.FileDrop);
        var path = paths?.FirstOrDefault();
        if (path == null) return null;
        return Directory.Exists(path) ? path
             : File.Exists(path) ? Path.GetDirectoryName(path)
             : null;
    }

    /// <summary>
    /// Right-click on a DataGrid row should also select that row so that
    /// context-menu handlers can read SelectedItem reliably.
    /// </summary>
    private void DataGrid_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not DataGrid grid) return;
        var dep = e.OriginalSource as DependencyObject;
        while (dep != null && dep is not DataGridRow)
            dep = System.Windows.Media.VisualTreeHelper.GetParent(dep);
        if (dep is DataGridRow row)
            row.IsSelected = true;
    }

    // =========================================================
    //  SEARCH TAB
    // =========================================================

    private void BrowseSearchFolder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog();
        if (dialog.ShowDialog() == true)
            SearchFolderPath.Text = dialog.FolderName;
    }

    private void SearchFolderPath_Drop(object sender, DragEventArgs e)
    {
        var folder = ExtractFolderFromDrop(e);
        if (folder != null) SearchFolderPath.Text = folder;
    }

    private void SearchFolderPath_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) Search_Click(sender, e);
    }

    private void SearchKeyword_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) Search_Click(sender, e);
    }

    private async void Search_Click(object sender, RoutedEventArgs e)
    {
        var folder = SearchFolderPath.Text.Trim();
        var keyword = SearchKeyword.Text;

        if (string.IsNullOrWhiteSpace(folder))
        {
            MessageBox.Show("Please select or enter a folder to search.",
                            "Missing Folder", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (!Directory.Exists(folder))
        {
            MessageBox.Show($"Folder not found:\n{folder}",
                            "Folder Not Found", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (string.IsNullOrEmpty(keyword))
        {
            MessageBox.Show("Please enter a search keyword.",
                            "Missing Keyword", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        // Cancel any running search
        _searchCts?.Cancel();
        _searchCts = new CancellationTokenSource();
        var token = _searchCts.Token;

        _searchResults.Clear();
        SetSearchUiBusy(true);
        SearchStatusText.Text = "Searching…";
        SearchLiveCount.Text = string.Empty;

        var caseSensitive = CaseSensitiveCheck.IsChecked == true;
        var wholeWord = WholeWordCheck.IsChecked == true;
        var extensions = FileExtensionsBox.Text.Trim();
        var comparison = caseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

        int matchCount = 0;
        int fileCount = 0;

        var progress = new Progress<SearchResult>(result =>
        {
            _searchResults.Add(result);
            matchCount++;
            if (_searchResults.Count == 1 ||
                !_searchResults[^2].FilePath.Equals(result.FilePath, StringComparison.OrdinalIgnoreCase))
                fileCount++;
            SearchLiveCount.Text = $"{matchCount} match(es) in {fileCount} file(s)…";
        });

        try
        {
            await Task.Run(() =>
                SearchCore(folder, keyword, extensions, comparison, wholeWord, token, progress),
                token);

            SearchStatusText.Text = matchCount == 0
                ? "No matches found."
                : $"Done — {matchCount} match(es) in {fileCount} file(s).";
        }
        catch (OperationCanceledException)
        {
            SearchStatusText.Text = $"Search cancelled — {matchCount} match(es) found so far.";
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Search error:\n{ex.Message}", "Error",
                            MessageBoxButton.OK, MessageBoxImage.Error);
            SearchStatusText.Text = "Search failed.";
        }
        finally
        {
            SetSearchUiBusy(false);
        }
    }

    private void SearchCore(
        string folder, string keyword, string extensions,
        StringComparison comparison, bool wholeWord,
        CancellationToken token, IProgress<SearchResult> progress)
    {
        foreach (var file in GetFilePaths(folder, extensions, SearchOption.AllDirectories))
        {
            token.ThrowIfCancellationRequested();
            if (IsBinaryFile(file)) continue;

            try
            {
                int lineNum = 0;
                foreach (var line in File.ReadLines(file))
                {
                    lineNum++;
                    token.ThrowIfCancellationRequested();

                    bool matched = wholeWord
                        ? ContainsWholeWord(line, keyword, comparison)
                        : line.IndexOf(keyword, comparison) >= 0;

                    if (matched)
                    {
                        var content = line.Trim();
                        if (content.Length > 300) content = content[..300] + "…";

                        progress.Report(new SearchResult
                        {
                            FilePath = file,
                            RelativePath = Path.GetRelativePath(folder, file),
                            LineNumber = lineNum,
                            LineContent = content
                        });
                    }
                }
            }
            catch { /* skip unreadable files */ }
        }
    }

    private void CancelSearch_Click(object sender, RoutedEventArgs e) => _searchCts?.Cancel();

    private void ClearSearchResults_Click(object sender, RoutedEventArgs e)
    {
        _searchResults.Clear();
        SearchStatusText.Text = "Results cleared.";
        SearchLiveCount.Text = string.Empty;
    }

    private void SearchResultsGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (SearchResultsGrid.SelectedItem is SearchResult r) RevealInExplorer(r.FilePath);
    }

    private void RevealFile_Click(object sender, RoutedEventArgs e)
    {
        if (SearchResultsGrid.SelectedItem is SearchResult r) RevealInExplorer(r.FilePath);
    }

    private void OpenFile_Click(object sender, RoutedEventArgs e)
    {
        if (SearchResultsGrid.SelectedItem is SearchResult r) OpenFile(r.FilePath);
    }

    private void CopyFilePath_Click(object sender, RoutedEventArgs e)
    {
        if (SearchResultsGrid.SelectedItem is SearchResult r)
            Clipboard.SetText(r.FilePath);
    }

    private void CopyLineContent_Click(object sender, RoutedEventArgs e)
    {
        if (SearchResultsGrid.SelectedItem is SearchResult r)
            Clipboard.SetText(r.LineContent);
    }

    private void SetSearchUiBusy(bool busy)
    {
        SearchButton.IsEnabled = !busy;
        CancelSearchButton.IsEnabled = busy;
        SearchProgress.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
    }

    // =========================================================
    //  COMPARE TAB
    // =========================================================

    private void BrowseLeftFolder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog();
        if (dialog.ShowDialog() == true)
            LeftFolderPath.Text = dialog.FolderName;
    }

    private void BrowseRightFolder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog();
        if (dialog.ShowDialog() == true)
            RightFolderPath.Text = dialog.FolderName;
    }

    private void LeftFolderPath_Drop(object sender, DragEventArgs e)
    {
        var folder = ExtractFolderFromDrop(e);
        if (folder != null) LeftFolderPath.Text = folder;
    }

    private void RightFolderPath_Drop(object sender, DragEventArgs e)
    {
        var folder = ExtractFolderFromDrop(e);
        if (folder != null) RightFolderPath.Text = folder;
    }

    private async void Compare_Click(object sender, RoutedEventArgs e)
    {
        var leftFolder = LeftFolderPath.Text.Trim();
        var rightFolder = RightFolderPath.Text.Trim();

        if (!Directory.Exists(leftFolder))
        {
            MessageBox.Show("Left folder not found or not set.",
                            "Invalid Folder", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (!Directory.Exists(rightFolder))
        {
            MessageBox.Show("Right folder not found or not set.",
                            "Invalid Folder", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        _compareCts?.Cancel();
        _compareCts = new CancellationTokenSource();
        var token = _compareCts.Token;

        _compareResults.Clear();
        SetCompareUiBusy(true);
        CompareStatusText.Text = "Comparing…";

        var searchOption = CompareSubdirsCheck.IsChecked == true
            ? SearchOption.AllDirectories
            : SearchOption.TopDirectoryOnly;
        var showIdentical = ShowIdenticalCheck.IsChecked == true;

        try
        {
            var results = await Task.Run(
                () => CompareCore(leftFolder, rightFolder, searchOption, showIdentical, token),
                token);

            foreach (var r in results)
                _compareResults.Add(r);

            _lastLeftFolder  = leftFolder;
            _lastRightFolder = rightFolder;

            var diff     = results.Count(r => r.Status == "Different");
            var onlyLeft = results.Count(r => r.Status == "Only in Left");
            var onlyRight= results.Count(r => r.Status == "Only in Right");
            var identical= results.Count(r => r.Status == "Identical");

            CompareStatusText.Text =
                $"Total: {results.Count}   |   " +
                $"Different: {diff}   |   " +
                $"Only in Left: {onlyLeft}   |   " +
                $"Only in Right: {onlyRight}" +
                (showIdentical ? $"   |   Identical: {identical}" : string.Empty);

            SetSyncButtonsEnabled(results.Count > 0);
        }
        catch (OperationCanceledException)
        {
            CompareStatusText.Text = "Compare cancelled.";
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Compare error:\n{ex.Message}", "Error",
                            MessageBoxButton.OK, MessageBoxImage.Error);
            CompareStatusText.Text = "Compare failed.";
        }
        finally
        {
            SetCompareUiBusy(false);
        }
    }

    private static List<CompareResult> CompareCore(
        string leftFolder, string rightFolder,
        SearchOption searchOption, bool showIdentical,
        CancellationToken token)
    {
        var leftMap = Directory.EnumerateFiles(leftFolder, "*.*", searchOption)
            .ToDictionary(
                f => Path.GetRelativePath(leftFolder, f),
                f => f,
                StringComparer.OrdinalIgnoreCase);

        var rightMap = Directory.EnumerateFiles(rightFolder, "*.*", searchOption)
            .ToDictionary(
                f => Path.GetRelativePath(rightFolder, f),
                f => f,
                StringComparer.OrdinalIgnoreCase);

        var results = new List<CompareResult>();

        foreach (var key in leftMap.Keys.Union(rightMap.Keys).OrderBy(k => k))
        {
            token.ThrowIfCancellationRequested();

            bool inLeft  = leftMap.ContainsKey(key);
            bool inRight = rightMap.ContainsKey(key);

            var leftInfo  = inLeft  ? new FileInfo(leftMap[key])  : null;
            var rightInfo = inRight ? new FileInfo(rightMap[key]) : null;

            var result = new CompareResult
            {
                RelativePath  = key,
                LeftPath      = inLeft  ? leftMap[key]  : string.Empty,
                RightPath     = inRight ? rightMap[key] : string.Empty,
                LeftModified  = leftInfo?.LastWriteTime,
                RightModified = rightInfo?.LastWriteTime,
                LeftSize      = leftInfo?.Length  ?? -1,
                RightSize     = rightInfo?.Length ?? -1,
            };

            if (inLeft && inRight)
            {
                bool identical = FilesAreIdentical(leftMap[key], rightMap[key]);
                if (identical && !showIdentical) continue;

                result.Status = identical ? "Identical" : "Different";

                result.NewerSide = leftInfo!.LastWriteTime > rightInfo!.LastWriteTime ? "← Left"
                                 : rightInfo.LastWriteTime > leftInfo.LastWriteTime   ? "Right →"
                                 : "Same";
            }
            else if (inLeft)
            {
                result.Status = "Only in Left";
            }
            else
            {
                result.Status = "Only in Right";
            }

            result.TooltipText = BuildTooltip(result);
            results.Add(result);
        }

        return results;
    }

    private static string BuildTooltip(CompareResult r)
    {
        static string FmtSize(long bytes) =>
            bytes < 0          ? "N/A" :
            bytes < 1024       ? $"{bytes} B" :
            bytes < 1_048_576  ? $"{bytes / 1024.0:F1} KB" :
                                 $"{bytes / 1_048_576.0:F2} MB";

        static string FmtDate(DateTime? dt) =>
            dt.HasValue ? dt.Value.ToString("yyyy-MM-dd  HH:mm:ss") : "N/A";

        return r.Status switch
        {
            "Only in Left"  =>
                $"Only in Left\nSize: {FmtSize(r.LeftSize)}\nModified: {FmtDate(r.LeftModified)}",

            "Only in Right" =>
                $"Only in Right\nSize: {FmtSize(r.RightSize)}\nModified: {FmtDate(r.RightModified)}",

            "Identical"     =>
                $"Identical — contents match\n" +
                $"Size: {FmtSize(r.LeftSize)}\n" +
                $"Left Modified:   {FmtDate(r.LeftModified)}\n" +
                $"Right Modified:  {FmtDate(r.RightModified)}",

            "Different"     =>
                $"Different\n" +
                $"Left:   Size = {FmtSize(r.LeftSize)},  Modified = {FmtDate(r.LeftModified)}\n" +
                $"Right:  Size = {FmtSize(r.RightSize)},  Modified = {FmtDate(r.RightModified)}\n" +
                $"Newer side: {(r.NewerSide == "← Left" ? "Left" : r.NewerSide == "Right →" ? "Right" : "Same / tied")}",

            _ => string.Empty
        };
    }

    private void CancelCompare_Click(object sender, RoutedEventArgs e) => _compareCts?.Cancel();

    private void ClearCompareResults_Click(object sender, RoutedEventArgs e)
    {
        _compareResults.Clear();
        CompareStatusText.Text = "Results cleared.";
    }

    private void CompareResultsGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (CompareResultsGrid.SelectedItem is not CompareResult r) return;
        if (!string.IsNullOrEmpty(r.LeftPath))  RevealInExplorer(r.LeftPath);
        else if (!string.IsNullOrEmpty(r.RightPath)) RevealInExplorer(r.RightPath);
    }

    private void RevealLeftFile_Click(object sender, RoutedEventArgs e)
    {
        if (CompareResultsGrid.SelectedItem is CompareResult r && !string.IsNullOrEmpty(r.LeftPath))
            RevealInExplorer(r.LeftPath);
    }

    private void RevealRightFile_Click(object sender, RoutedEventArgs e)
    {
        if (CompareResultsGrid.SelectedItem is CompareResult r && !string.IsNullOrEmpty(r.RightPath))
            RevealInExplorer(r.RightPath);
    }

    private void CopyRelativePath_Click(object sender, RoutedEventArgs e)
    {
        if (CompareResultsGrid.SelectedItem is CompareResult r)
            Clipboard.SetText(r.RelativePath);
    }

    private void SetCompareUiBusy(bool busy)
    {
        CompareButton.IsEnabled = !busy;
        CancelCompareButton.IsEnabled = busy;
        CompareProgress.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        if (busy) SetSyncButtonsEnabled(false);
    }

    private void SetSyncButtonsEnabled(bool enabled)
    {
        SyncLeftToRightButton.IsEnabled  = enabled;
        SyncRightToLeftButton.IsEnabled  = enabled;
    }

    // -------------------------------------------------------------------------
    // SYNC — bulk copy (never deletes)
    // -------------------------------------------------------------------------

    private async void SyncLeftToRight_Click(object sender, RoutedEventArgs e)
        => await RunSync(sourceIsLeft: true);

    private async void SyncRightToLeft_Click(object sender, RoutedEventArgs e)
        => await RunSync(sourceIsLeft: false);

    private async Task RunSync(bool sourceIsLeft)
    {
        var srcFolder  = sourceIsLeft ? _lastLeftFolder  : _lastRightFolder;
        var destFolder = sourceIsLeft ? _lastRightFolder : _lastLeftFolder;
        var direction  = sourceIsLeft ? "Left → Right" : "Right → Left";
        var srcStatus  = sourceIsLeft ? "Only in Left"  : "Only in Right";

        if (string.IsNullOrEmpty(srcFolder) || string.IsNullOrEmpty(destFolder))
        {
            MessageBox.Show("Please run a comparison first.",
                            "No Comparison", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var toSync = _compareResults
            .Where(r => r.Status == srcStatus || r.Status == "Different")
            .ToList();

        if (toSync.Count == 0)
        {
            MessageBox.Show($"Nothing to sync — no files qualify for {direction}.",
                            "Nothing to Sync", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var msg = $"Sync  {direction}\n\n" +
                  $"This will copy {toSync.Count} file(s), overwriting any that already exist.\n" +
                  $"No files will be deleted.\n\n" +
                  $"Source:      {srcFolder}\n" +
                  $"Destination: {destFolder}\n\nProceed?";

        if (MessageBox.Show(msg, $"Confirm Sync {direction}",
                            MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        int done = 0, failed = 0;
        var errors = new List<string>();

        await Task.Run(() =>
        {
            foreach (var item in toSync)
            {
                var srcFile = sourceIsLeft ? item.LeftPath : item.RightPath;
                if (string.IsNullOrEmpty(srcFile) || !File.Exists(srcFile))
                {
                    failed++;
                    errors.Add($"{item.RelativePath}: source file missing");
                    continue;
                }

                try
                {
                    // Path-traversal guard: ensure resolved destination stays inside destFolder
                    var destFile = Path.GetFullPath(Path.Combine(destFolder, item.RelativePath));
                    var rootGuard = Path.GetFullPath(destFolder);
                    if (!destFile.StartsWith(rootGuard + Path.DirectorySeparatorChar,
                                              StringComparison.OrdinalIgnoreCase))
                    {
                        failed++;
                        errors.Add($"{item.RelativePath}: path rejected (traversal risk)");
                        continue;
                    }

                    Directory.CreateDirectory(Path.GetDirectoryName(destFile)!);
                    File.Copy(srcFile, destFile, overwrite: true);
                    done++;
                }
                catch (Exception ex)
                {
                    failed++;
                    errors.Add($"{item.RelativePath}: {ex.Message}");
                }
            }
        });

        var summary = $"Sync {direction} complete.\n{done} file(s) copied" +
                      (failed > 0 ? $", {failed} failed." : ".");
        if (errors.Count > 0)
            summary += "\n\nErrors:\n" + string.Join("\n", errors.Take(10));

        MessageBox.Show(summary, $"Sync {direction}",
                        MessageBoxButton.OK,
                        failed > 0 ? MessageBoxImage.Warning : MessageBoxImage.Information);

        if (done > 0)
            Compare_Click(this, new RoutedEventArgs()); // refresh results
    }

    // -------------------------------------------------------------------------
    // SYNC — single selected row (context menu)
    // -------------------------------------------------------------------------

    private void CopyToRight_Click(object sender, RoutedEventArgs e)
        => CopySingleItem(sourceIsLeft: true);

    private void CopyToLeft_Click(object sender, RoutedEventArgs e)
        => CopySingleItem(sourceIsLeft: false);

    private void CopySingleItem(bool sourceIsLeft)
    {
        if (CompareResultsGrid.SelectedItem is not CompareResult r) return;

        var srcFile    = sourceIsLeft ? r.LeftPath  : r.RightPath;
        var destFolder = sourceIsLeft ? _lastRightFolder : _lastLeftFolder;
        var direction  = sourceIsLeft ? "Left → Right" : "Right → Left";

        if (string.IsNullOrEmpty(srcFile) || !File.Exists(srcFile))
        {
            MessageBox.Show($"Source file does not exist on the {(sourceIsLeft ? "left" : "right")} side.",
                            "Copy Failed", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (string.IsNullOrEmpty(destFolder))
        {
            MessageBox.Show("Run a comparison first to establish the folder paths.",
                            "Copy Failed", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            var destFile  = Path.GetFullPath(Path.Combine(destFolder, r.RelativePath));
            var rootGuard = Path.GetFullPath(destFolder);
            if (!destFile.StartsWith(rootGuard + Path.DirectorySeparatorChar,
                                      StringComparison.OrdinalIgnoreCase))
            {
                MessageBox.Show("Copy rejected: path traversal risk detected.",
                                "Security", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(destFile)!);
            File.Copy(srcFile, destFile, overwrite: true);

            MessageBox.Show($"Copied ({direction}):\n{r.RelativePath}",
                            "Copied", MessageBoxButton.OK, MessageBoxImage.Information);

            Compare_Click(this, new RoutedEventArgs()); // refresh
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Copy failed: {ex.Message}",
                            "Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    // =========================================================
    //  STATIC UTILITIES
    // =========================================================

    // SEV-3 FIX: Reject any glob pattern containing a path separator so a
    // user-supplied pattern like "../../secret*" cannot traverse outside the
    // chosen root folder (path-traversal prevention).
    private static bool IsValidGlobPattern(string pattern) =>
        !pattern.Contains('/') && !pattern.Contains('\\');

    private static IEnumerable<string> GetFilePaths(
        string folder, string extensions, SearchOption option)
    {
        if (string.IsNullOrWhiteSpace(extensions) || extensions == "*.*")
            return Directory.EnumerateFiles(folder, "*.*", option);

        return extensions
            .Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Trim())
            .Where(p => !string.IsNullOrEmpty(p) && IsValidGlobPattern(p))
            .SelectMany(pattern =>
            {
                try { return Directory.EnumerateFiles(folder, pattern, option); }
                catch { return Enumerable.Empty<string>(); }
            });
    }

    private static bool IsBinaryFile(string filePath)
    {
        try
        {
            using var fs = File.OpenRead(filePath);
            var buffer = new byte[8192];
            int read = fs.Read(buffer, 0, buffer.Length);
            // A file with a null byte in the first 8 KB is almost certainly binary
            return Array.IndexOf(buffer, (byte)0, 0, read) >= 0;
        }
        catch { return true; }
    }

    private static bool ContainsWholeWord(string text, string word, StringComparison comp)
    {
        int idx = 0;
        while ((idx = text.IndexOf(word, idx, comp)) >= 0)
        {
            bool leftOk  = idx == 0 ||
                           (!char.IsLetterOrDigit(text[idx - 1]) && text[idx - 1] != '_');
            bool rightOk = idx + word.Length >= text.Length ||
                           (!char.IsLetterOrDigit(text[idx + word.Length]) &&
                            text[idx + word.Length] != '_');
            if (leftOk && rightOk) return true;
            idx += word.Length;
        }
        return false;
    }

    // SEV-4 FIX: Track the number of bytes read from each stream independently;
    // if a concurrent writer grows one file the diverging read counts mean
    // we correctly report the files as different rather than ignoring tail bytes.
    private static bool FilesAreIdentical(string path1, string path2)
    {
        var info1 = new FileInfo(path1);
        var info2 = new FileInfo(path2);
        if (info1.Length != info2.Length) return false;

        using var fs1 = new FileStream(path1, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var fs2 = new FileStream(path2, FileMode.Open, FileAccess.Read, FileShare.Read);

        var buf1 = new byte[65536];
        var buf2 = new byte[65536];
        int read1;
        while ((read1 = fs1.Read(buf1, 0, buf1.Length)) > 0)
        {
            int read2 = fs2.Read(buf2, 0, buf2.Length);
            if (read1 != read2) return false; // concurrent size change
            for (int i = 0; i < read1; i++)
                if (buf1[i] != buf2[i]) return false;
        }
        return true;
    }

    // =========================================================
    //  COPY FILES TAB
    // =========================================================

    private void BrowseCopySource_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog();
        if (dialog.ShowDialog() == true)
            CopySourcePath.Text = dialog.FolderName;
    }

    private void BrowseCopyDest_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog();
        if (dialog.ShowDialog() == true)
            CopyDestPath.Text = dialog.FolderName;
    }

    private void CopySourcePath_Drop(object sender, DragEventArgs e)
    {
        var folder = ExtractFolderFromDrop(e);
        if (folder != null) CopySourcePath.Text = folder;
    }

    private void CopyDestPath_Drop(object sender, DragEventArgs e)
    {
        var folder = ExtractFolderFromDrop(e);
        if (folder != null) CopyDestPath.Text = folder;
    }

    private async void FindCopyFiles_Click(object sender, RoutedEventArgs e)
    {
        var sourceFolder = CopySourcePath.Text.Trim();
        if (string.IsNullOrWhiteSpace(sourceFolder) || !Directory.Exists(sourceFolder))
        {
            MessageBox.Show("Please select a valid source folder.",
                            "Missing Source", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        _findCts?.Cancel();
        _findCts = new CancellationTokenSource();
        var token = _findCts.Token;

        _copyItems.Clear();
        SetFindUiBusy(true);
        CopyStatusText.Text = "Searching…";
        FindLiveCount.Text  = string.Empty;

        var extensions   = CopyFileTypesBox.Text.Trim();
        var searchOption = CopySubdirsCheck.IsChecked == true
            ? SearchOption.AllDirectories
            : SearchOption.TopDirectoryOnly;

        long? minSizeBytes = null;
        long? maxSizeBytes = null;
        if (long.TryParse(CopyMinSizeBox.Text.Trim(), out long minKb) && minKb >= 0)
            minSizeBytes = minKb * 1024L;
        if (long.TryParse(CopyMaxSizeBox.Text.Trim(), out long maxKb) && maxKb >= 0)
            maxSizeBytes = maxKb * 1024L;

        DateTime? modifiedFrom = CopyModifiedFrom.SelectedDate;
        DateTime? modifiedTo   = CopyModifiedTo.SelectedDate?.AddDays(1).AddTicks(-1);
        DateTime? createdFrom  = CopyCreatedFrom.SelectedDate;
        DateTime? createdTo    = CopyCreatedTo.SelectedDate?.AddDays(1).AddTicks(-1);

        int found = 0;
        var progress = new Progress<CopyFileItem>(item =>
        {
            _copyItems.Add(item);
            found++;
            FindLiveCount.Text = $"{found} file(s) found…";
            CopyFilesButton.IsEnabled = true;
        });

        try
        {
            await Task.Run(() => FindFilesCore(
                sourceFolder, extensions, searchOption,
                minSizeBytes, maxSizeBytes,
                modifiedFrom, modifiedTo,
                createdFrom,  createdTo,
                token, progress), token);

            CopyStatusText.Text = found == 0
                ? "No files matched the criteria."
                : $"{found} file(s) found — tick the files you want to copy, then click Copy Selected.";
        }
        catch (OperationCanceledException)
        {
            CopyStatusText.Text = $"Search cancelled — {found} file(s) found so far.";
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Find error:\n{ex.Message}", "Error",
                            MessageBoxButton.OK, MessageBoxImage.Error);
            CopyStatusText.Text = "Search failed.";
        }
        finally
        {
            SetFindUiBusy(false);
            CopyFilesButton.IsEnabled = _copyItems.Count > 0;
        }
    }

    private static void FindFilesCore(
        string folder, string extensions, SearchOption searchOption,
        long? minSizeBytes, long? maxSizeBytes,
        DateTime? modifiedFrom, DateTime? modifiedTo,
        DateTime? createdFrom,  DateTime? createdTo,
        CancellationToken token, IProgress<CopyFileItem> progress)
    {
        foreach (var file in GetFilePaths(folder, extensions, searchOption))
        {
            token.ThrowIfCancellationRequested();
            FileInfo info;
            try { info = new FileInfo(file); }
            catch { continue; }

            if (minSizeBytes.HasValue && info.Length < minSizeBytes.Value) continue;
            if (maxSizeBytes.HasValue && info.Length > maxSizeBytes.Value) continue;
            if (modifiedFrom.HasValue && info.LastWriteTime < modifiedFrom.Value) continue;
            if (modifiedTo.HasValue   && info.LastWriteTime > modifiedTo.Value)   continue;
            if (createdFrom.HasValue  && info.CreationTime  < createdFrom.Value)  continue;
            if (createdTo.HasValue    && info.CreationTime  > createdTo.Value)    continue;

            progress.Report(new CopyFileItem
            {
                FilePath     = file,
                FileName     = info.Name,
                RelativePath = Path.GetRelativePath(folder, file),
                Size         = info.Length,
                Modified     = info.LastWriteTime,
                Created      = info.CreationTime,
                IsSelected   = true
            });
        }
    }

    private void CancelFind_Click(object sender, RoutedEventArgs e) => _findCts?.Cancel();

    private void ClearCopyResults_Click(object sender, RoutedEventArgs e)
    {
        _copyItems.Clear();
        CopyStatusText.Text = "Results cleared.";
        FindLiveCount.Text  = string.Empty;
        CopyFilesButton.IsEnabled = false;
    }

    private void CopySelectAll_Click(object sender, RoutedEventArgs e)
    {
        foreach (var item in _copyItems) item.IsSelected = true;
    }

    private void CopyDeselectAll_Click(object sender, RoutedEventArgs e)
    {
        foreach (var item in _copyItems) item.IsSelected = false;
    }

    private async void CopyFiles_Click(object sender, RoutedEventArgs e)
    {
        var destFolder = CopyDestPath.Text.Trim();
        if (string.IsNullOrWhiteSpace(destFolder))
        {
            MessageBox.Show("Please select a destination folder.",
                            "Missing Destination", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var selected = _copyItems.Where(i => i.IsSelected).ToList();
        if (selected.Count == 0)
        {
            MessageBox.Show("No files are selected for copying.",
                            "Nothing Selected", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var destFull = Path.GetFullPath(destFolder);
        var confirm  = $"Copy {selected.Count} file(s) to:\n{destFull}\n\n" +
                       $"Existing files will be overwritten. No files will be deleted.\n\nProceed?";
        if (MessageBox.Show(confirm, "Confirm Copy",
                            MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        try { Directory.CreateDirectory(destFull); }
        catch (Exception ex)
        {
            MessageBox.Show($"Cannot create destination folder:\n{ex.Message}",
                            "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        int done = 0, failed = 0;
        var errors = new List<string>();
        CopyFilesButton.IsEnabled = false;
        CopyStatusText.Text = "Copying…";

        await Task.Run(() =>
        {
            foreach (var item in selected)
            {
                if (!File.Exists(item.FilePath))
                {
                    failed++;
                    errors.Add($"{item.RelativePath}: source file missing");
                    continue;
                }

                try
                {
                    // Path-traversal guard: resolved dest must remain inside destFull
                    var destFile  = Path.GetFullPath(Path.Combine(destFull, item.RelativePath));
                    var rootGuard = destFull.TrimEnd(Path.DirectorySeparatorChar,
                                                     Path.AltDirectorySeparatorChar)
                                           + Path.DirectorySeparatorChar;
                    if (!destFile.StartsWith(rootGuard, StringComparison.OrdinalIgnoreCase))
                    {
                        failed++;
                        errors.Add($"{item.RelativePath}: path rejected (traversal risk)");
                        continue;
                    }

                    Directory.CreateDirectory(Path.GetDirectoryName(destFile)!);
                    File.Copy(item.FilePath, destFile, overwrite: true);
                    done++;
                }
                catch (Exception ex)
                {
                    failed++;
                    errors.Add($"{item.RelativePath}: {ex.Message}");
                }
            }
        });

        var summary = $"Copy complete.\n{done} file(s) copied" +
                      (failed > 0 ? $", {failed} failed." : ".");
        if (errors.Count > 0)
            summary += "\n\nErrors:\n" + string.Join("\n", errors.Take(10));

        MessageBox.Show(summary, "Copy Complete",
                        MessageBoxButton.OK,
                        failed > 0 ? MessageBoxImage.Warning : MessageBoxImage.Information);

        CopyStatusText.Text = $"Done — {done} file(s) copied" +
                              (failed > 0 ? $", {failed} failed." : ".");
        CopyFilesButton.IsEnabled = _copyItems.Any(i => i.IsSelected);
    }

    private void SetFindUiBusy(bool busy)
    {
        FindCopyFilesButton.IsEnabled = !busy;
        CancelFindButton.IsEnabled    = busy;
        FindProgress.Visibility       = busy ? Visibility.Visible : Visibility.Collapsed;
        if (busy) CopyFilesButton.IsEnabled = false;
    }
}
