namespace FileSystemTool.Models;

public class CompareResult
{
    public string RelativePath { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public string LeftPath { get; set; } = string.Empty;
    public string RightPath { get; set; } = string.Empty;
}
