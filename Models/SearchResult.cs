namespace FileSystemTool.Models;

public class SearchResult
{
    public string FilePath { get; set; } = string.Empty;
    public string RelativePath { get; set; } = string.Empty;
    public int LineNumber { get; set; }
    public string LineContent { get; set; } = string.Empty;
    public string FileName => System.IO.Path.GetFileName(FilePath);
}
