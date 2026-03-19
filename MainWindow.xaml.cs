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
    private readonly ObservableCollection<SearchResult> _searchResults = new();
    private readonly ObservableCollection<CompareResult> _compareResults = new();

    private CancellationTokenSource? _searchCts;
    private CancellationTokenSource? _compareCts;

    public MainWindow()
    {
        InitializeComponent();
        SearchResultsGrid.ItemsSource = _searchResults;
        CompareResultsGrid.ItemsSource = _compareResults;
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

            if (inLeft && inRight)
            {
                bool identical = FilesAreIdentical(leftMap[key], rightMap[key]);
                if (identical && !showIdentical) continue;

                results.Add(new CompareResult
                {
                    RelativePath = key,
                    Status    = identical ? "Identical" : "Different",
                    LeftPath  = leftMap[key],
                    RightPath = rightMap[key]
                });
            }
            else if (inLeft)
            {
                results.Add(new CompareResult
                {
                    RelativePath = key,
                    Status    = "Only in Left",
                    LeftPath  = leftMap[key],
                    RightPath = string.Empty
                });
            }
            else
            {
                results.Add(new CompareResult
                {
                    RelativePath = key,
                    Status    = "Only in Right",
                    LeftPath  = string.Empty,
                    RightPath = rightMap[key]
                });
            }
        }

        return results;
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
}
