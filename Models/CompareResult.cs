namespace FileSystemTool.Models;

public class CompareResult
{
    public string RelativePath { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public string LeftPath { get; set; } = string.Empty;
    public string RightPath { get; set; } = string.Empty;

    public DateTime? LeftModified  { get; set; }
    public DateTime? RightModified { get; set; }
    public long LeftSize  { get; set; } = -1;   // -1 = not present
    public long RightSize { get; set; } = -1;

    /// <summary>"← Left", "Right →", "Same", or "" when file exists on only one side.</summary>
    public string NewerSide  { get; set; } = string.Empty;
    public string TooltipText { get; set; } = string.Empty;

    public string LeftModifiedDisplay =>
        LeftModified.HasValue  ? LeftModified.Value.ToString("yyyy-MM-dd  HH:mm")  : "";
    public string RightModifiedDisplay =>
        RightModified.HasValue ? RightModified.Value.ToString("yyyy-MM-dd  HH:mm") : "";
}
