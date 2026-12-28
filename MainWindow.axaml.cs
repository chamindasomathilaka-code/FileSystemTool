using System.Collections.ObjectModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Media;
using FileSystemTool.Models;
using FileSystemTool.Services;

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

        foreach (var box in new[] { SearchFolderPath, LeftFolderPath, RightFolderPath, CopySourcePath, CopyDestPath })
            Dialogs.AcceptFolderDrops(box);
    }

    // =========================================================
    //  ROW COLOURS
    // =========================================================

    private static readonly IBrush _stripe = Brush.Parse("#F1F5F9");
    private static readonly Dictionary<string, IBrush> _statusBrushes = new()
    {
        ["Different"]     = Brush.Parse("#FEF9C3"),
        ["Only in Left"]  = Brush.Parse("#DBEAFE"),
        ["Only in Right"] = Brush.Parse("#FCE7F3"),
        ["Identical"]     = Brush.Parse("#DCFCE7"),
    };

    private void StripedRow_Loading(object? sender, DataGridRowEventArgs e)
        => e.Row.Background = e.Row.Index % 2 == 1 ? _stripe : Brushes.White;

    private void CompareRow_Loading(object? sender, DataGridRowEventArgs e)
    {
        if (e.Row.DataContext is not CompareResult r) return;
        e.Row.Background = _statusBrushes.GetValueOrDefault(r.Status, Brushes.White);
        ToolTip.SetTip(e.Row, r.TooltipText);
    }

    // =========================================================
    //  SEARCH TAB
    // =========================================================

    private async void BrowseSearchFolder_Click(object? sender, RoutedEventArgs e)
        => await Dialogs.BrowseInto(this, SearchFolderPath);

    private void SearchFolderPath_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) Search_Click(sender, e);
    }

    private void SearchKeyword_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) Search_Click(sender, e);
    }

    private async void Search_Click(object? sender, RoutedEventArgs e)
    {
        var folder = (SearchFolderPath.Text ?? "").Trim();
        var keyword = SearchKeyword.Text;

        if (string.IsNullOrWhiteSpace(folder))
        {
            await Dialogs.Show(this, "Missing Folder", "Please select or enter a folder to search.");
            return;
        }
        if (!Directory.Exists(folder))
        {
            await Dialogs.Show(this, "Folder Not Found", $"Folder not found:\n{folder}");
            return;
        }
        if (string.IsNullOrEmpty(keyword))
        {
            await Dialogs.Show(this, "Missing Keyword", "Please enter a search keyword.");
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
        var extensions = (FileExtensionsBox.Text ?? "").Trim();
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
                FileOperations.Search(folder, keyword, extensions, comparison, wholeWord, token, progress),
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
            await Dialogs.Show(this, "Error", $"Search error:\n{ex.Message}");
            SearchStatusText.Text = "Search failed.";
        }
        finally
        {
            SetSearchUiBusy(false);
        }
    }

    private void CancelSearch_Click(object? sender, RoutedEventArgs e) => _searchCts?.Cancel();

    private void ClearSearchResults_Click(object? sender, RoutedEventArgs e)
    {
        _searchResults.Clear();
        SearchStatusText.Text = "Results cleared.";
        SearchLiveCount.Text = string.Empty;
    }

    private void SearchResultsGrid_MouseDoubleClick(object? sender, TappedEventArgs e)
    {
        if (SearchResultsGrid.SelectedItem is SearchResult r) Shell.Reveal(r.FilePath);
    }

    private void RevealFile_Click(object? sender, RoutedEventArgs e)
    {
        if (SearchResultsGrid.SelectedItem is SearchResult r) Shell.Reveal(r.FilePath);
    }

    private async void OpenFile_Click(object? sender, RoutedEventArgs e)
    {
        if (SearchResultsGrid.SelectedItem is SearchResult r)
        {
            if (Shell.OpenFile(r.FilePath) is { } problem)
                await Dialogs.Show(this, "Blocked", problem);
        }
    }

    private async void CopyFilePath_Click(object? sender, RoutedEventArgs e)
    {
        if (SearchResultsGrid.SelectedItem is SearchResult r)
            await Dialogs.CopyText(this, r.FilePath);
    }

    private async void CopyLineContent_Click(object? sender, RoutedEventArgs e)
    {
        if (SearchResultsGrid.SelectedItem is SearchResult r)
            await Dialogs.CopyText(this, r.LineContent);
    }

    private void SetSearchUiBusy(bool busy)
    {
        SearchButton.IsEnabled = !busy;
        CancelSearchButton.IsEnabled = busy;
        SearchProgress.IsVisible = busy;
    }

    // =========================================================
    //  COMPARE TAB
    // =========================================================

    private async void BrowseLeftFolder_Click(object? sender, RoutedEventArgs e)
        => await Dialogs.BrowseInto(this, LeftFolderPath);

    private async void BrowseRightFolder_Click(object? sender, RoutedEventArgs e)
        => await Dialogs.BrowseInto(this, RightFolderPath);

    private async void Compare_Click(object? sender, RoutedEventArgs e)
    {
        var leftFolder = (LeftFolderPath.Text ?? "").Trim();
        var rightFolder = (RightFolderPath.Text ?? "").Trim();

        if (!Directory.Exists(leftFolder))
        {
            await Dialogs.Show(this, "Invalid Folder", "Left folder not found or not set.");
            return;
        }
        if (!Directory.Exists(rightFolder))
        {
            await Dialogs.Show(this, "Invalid Folder", "Right folder not found or not set.");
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
                () => FileOperations.Compare(leftFolder, rightFolder, searchOption, showIdentical, token),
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
            await Dialogs.Show(this, "Error", $"Compare error:\n{ex.Message}");
            CompareStatusText.Text = "Compare failed.";
        }
        finally
        {
            SetCompareUiBusy(false);
        }
    }

    private void CancelCompare_Click(object? sender, RoutedEventArgs e) => _compareCts?.Cancel();

    private void ClearCompareResults_Click(object? sender, RoutedEventArgs e)
    {
        _compareResults.Clear();
        CompareStatusText.Text = "Results cleared.";
    }

    private void CompareResultsGrid_MouseDoubleClick(object? sender, TappedEventArgs e)
    {
        if (CompareResultsGrid.SelectedItem is not CompareResult r) return;
        if (!string.IsNullOrEmpty(r.LeftPath))  Shell.Reveal(r.LeftPath);
        else if (!string.IsNullOrEmpty(r.RightPath)) Shell.Reveal(r.RightPath);
    }

    private void RevealLeftFile_Click(object? sender, RoutedEventArgs e)
    {
        if (CompareResultsGrid.SelectedItem is CompareResult r && !string.IsNullOrEmpty(r.LeftPath))
            Shell.Reveal(r.LeftPath);
    }

    private void RevealRightFile_Click(object? sender, RoutedEventArgs e)
    {
        if (CompareResultsGrid.SelectedItem is CompareResult r && !string.IsNullOrEmpty(r.RightPath))
            Shell.Reveal(r.RightPath);
    }

    private async void CopyRelativePath_Click(object? sender, RoutedEventArgs e)
    {
        if (CompareResultsGrid.SelectedItem is CompareResult r)
            await Dialogs.CopyText(this, r.RelativePath);
    }

    private void SetCompareUiBusy(bool busy)
    {
        CompareButton.IsEnabled = !busy;
        CancelCompareButton.IsEnabled = busy;
        CompareProgress.IsVisible = busy;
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

    private async void SyncLeftToRight_Click(object? sender, RoutedEventArgs e)
        => await RunSync(sourceIsLeft: true);

    private async void SyncRightToLeft_Click(object? sender, RoutedEventArgs e)
        => await RunSync(sourceIsLeft: false);

    private async Task RunSync(bool sourceIsLeft)
    {
        var srcFolder  = sourceIsLeft ? _lastLeftFolder  : _lastRightFolder;
        var destFolder = sourceIsLeft ? _lastRightFolder : _lastLeftFolder;
        var direction  = sourceIsLeft ? "Left → Right" : "Right → Left";
        var srcStatus  = sourceIsLeft ? "Only in Left"  : "Only in Right";

        if (string.IsNullOrEmpty(srcFolder) || string.IsNullOrEmpty(destFolder))
        {
            await Dialogs.Show(this, "No Comparison", "Please run a comparison first.");
            return;
        }

        var toSync = _compareResults
            .Where(r => r.Status == srcStatus || r.Status == "Different")
            .ToList();

        if (toSync.Count == 0)
        {
            await Dialogs.Show(this, "Nothing to Sync", $"Nothing to sync — no files qualify for {direction}.");
            return;
        }

        var msg = $"Sync  {direction}\n\n" +
                  $"This will copy {toSync.Count} file(s), overwriting any that already exist.\n" +
                  $"No files will be deleted.\n\n" +
                  $"Source:      {srcFolder}\n" +
                  $"Destination: {destFolder}\n\nProceed?";

        if (!await Dialogs.Confirm(this, $"Confirm Sync {direction}", msg))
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
                    var destFile = FileOperations.ResolveInside(destFolder, item.RelativePath);
                    if (destFile == null)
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

        await Dialogs.Show(this, $"Sync {direction}", summary);

        if (done > 0)
            Compare_Click(this, new RoutedEventArgs()); // refresh results
    }

    // -------------------------------------------------------------------------
    // SYNC — single selected row (context menu)
    // -------------------------------------------------------------------------

    private async void CopyToRight_Click(object? sender, RoutedEventArgs e)
        => await CopySingleItem(sourceIsLeft: true);

    private async void CopyToLeft_Click(object? sender, RoutedEventArgs e)
        => await CopySingleItem(sourceIsLeft: false);

    private async Task CopySingleItem(bool sourceIsLeft)
    {
        if (CompareResultsGrid.SelectedItem is not CompareResult r) return;

        var srcFile    = sourceIsLeft ? r.LeftPath  : r.RightPath;
        var destFolder = sourceIsLeft ? _lastRightFolder : _lastLeftFolder;
        var direction  = sourceIsLeft ? "Left → Right" : "Right → Left";

        if (string.IsNullOrEmpty(srcFile) || !File.Exists(srcFile))
        {
            await Dialogs.Show(this, "Copy Failed", $"Source file does not exist on the {(sourceIsLeft ? "left" : "right")} side.");
            return;
        }
        if (string.IsNullOrEmpty(destFolder))
        {
            await Dialogs.Show(this, "Copy Failed", "Run a comparison first to establish the folder paths.");
            return;
        }

        try
        {
            var destFile = FileOperations.ResolveInside(destFolder, r.RelativePath);
            if (destFile == null)
            {
                await Dialogs.Show(this, "Security", "Copy rejected: path traversal risk detected.");
                return;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(destFile)!);
            File.Copy(srcFile, destFile, overwrite: true);

            await Dialogs.Show(this, "Copied", $"Copied ({direction}):\n{r.RelativePath}");

            Compare_Click(this, new RoutedEventArgs()); // refresh
        }
        catch (Exception ex)
        {
            await Dialogs.Show(this, "Error", $"Copy failed: {ex.Message}");
        }
    }

    // =========================================================
    //  COPY FILES TAB
    // =========================================================

    private async void BrowseCopySource_Click(object? sender, RoutedEventArgs e)
        => await Dialogs.BrowseInto(this, CopySourcePath);

    private async void BrowseCopyDest_Click(object? sender, RoutedEventArgs e)
        => await Dialogs.BrowseInto(this, CopyDestPath);

    private async void FindCopyFiles_Click(object? sender, RoutedEventArgs e)
    {
        var sourceFolder = (CopySourcePath.Text ?? "").Trim();
        if (string.IsNullOrWhiteSpace(sourceFolder) || !Directory.Exists(sourceFolder))
        {
            await Dialogs.Show(this, "Missing Source", "Please select a valid source folder.");
            return;
        }

        _findCts?.Cancel();
        _findCts = new CancellationTokenSource();
        var token = _findCts.Token;

        _copyItems.Clear();
        SetFindUiBusy(true);
        CopyStatusText.Text = "Searching…";
        FindLiveCount.Text  = string.Empty;

        var extensions   = (CopyFileTypesBox.Text ?? "").Trim();
        var searchOption = CopySubdirsCheck.IsChecked == true
            ? SearchOption.AllDirectories
            : SearchOption.TopDirectoryOnly;

        long? minSizeBytes = null;
        long? maxSizeBytes = null;
        if (long.TryParse((CopyMinSizeBox.Text ?? "").Trim(), out long minKb) && minKb >= 0)
            minSizeBytes = minKb * 1024L;
        if (long.TryParse((CopyMaxSizeBox.Text ?? "").Trim(), out long maxKb) && maxKb >= 0)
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
            await Task.Run(() => FileOperations.FindFiles(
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
            await Dialogs.Show(this, "Error", $"Find error:\n{ex.Message}");
            CopyStatusText.Text = "Search failed.";
        }
        finally
        {
            SetFindUiBusy(false);
            CopyFilesButton.IsEnabled = _copyItems.Count > 0;
        }
    }

    private void CancelFind_Click(object? sender, RoutedEventArgs e) => _findCts?.Cancel();

    private void ClearCopyResults_Click(object? sender, RoutedEventArgs e)
    {
        _copyItems.Clear();
        CopyStatusText.Text = "Results cleared.";
        FindLiveCount.Text  = string.Empty;
        CopyFilesButton.IsEnabled = false;
    }

    private void CopySelectAll_Click(object? sender, RoutedEventArgs e)
    {
        foreach (var item in _copyItems) item.IsSelected = true;
    }

    private void CopyDeselectAll_Click(object? sender, RoutedEventArgs e)
    {
        foreach (var item in _copyItems) item.IsSelected = false;
    }

    private async void CopyFiles_Click(object? sender, RoutedEventArgs e)
    {
        var destFolder = (CopyDestPath.Text ?? "").Trim();
        if (string.IsNullOrWhiteSpace(destFolder))
        {
            await Dialogs.Show(this, "Missing Destination", "Please select a destination folder.");
            return;
        }

        var selected = _copyItems.Where(i => i.IsSelected).ToList();
        if (selected.Count == 0)
        {
            await Dialogs.Show(this, "Nothing Selected", "No files are selected for copying.");
            return;
        }

        var destFull = Path.GetFullPath(destFolder);
        var confirm  = $"Copy {selected.Count} file(s) to:\n{destFull}\n\n" +
                       $"Existing files will be overwritten. No files will be deleted.\n\nProceed?";
        if (!await Dialogs.Confirm(this, "Confirm Copy", confirm))
            return;

        try { Directory.CreateDirectory(destFull); }
        catch (Exception ex)
        {
            await Dialogs.Show(this, "Error", $"Cannot create destination folder:\n{ex.Message}");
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
                    var destFile = FileOperations.ResolveInside(destFull, item.RelativePath);
                    if (destFile == null)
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

        await Dialogs.Show(this, "Copy Complete", summary);

        CopyStatusText.Text = $"Done — {done} file(s) copied" +
                              (failed > 0 ? $", {failed} failed." : ".");
        CopyFilesButton.IsEnabled = _copyItems.Any(i => i.IsSelected);
    }

    private void SetFindUiBusy(bool busy)
    {
        FindCopyFilesButton.IsEnabled = !busy;
        CancelFindButton.IsEnabled    = busy;
        FindProgress.IsVisible        = busy;
        if (busy) CopyFilesButton.IsEnabled = false;
    }
}
