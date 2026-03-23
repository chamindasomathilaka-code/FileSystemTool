using System.ComponentModel;

namespace FileSystemTool.Models;

public class CopyFileItem : INotifyPropertyChanged
{
    private bool _isSelected = true;

    public string    FilePath     { get; set; } = string.Empty;
    public string    FileName     { get; set; } = string.Empty;
    public string    RelativePath { get; set; } = string.Empty;
    public long      Size         { get; set; }
    public DateTime? Modified     { get; set; }
    public DateTime? Created      { get; set; }

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            _isSelected = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
        }
    }

    public string SizeDisplay =>
        Size < 1024      ? $"{Size} B" :
        Size < 1_048_576 ? $"{Size / 1024.0:F1} KB" :
                           $"{Size / 1_048_576.0:F2} MB";

    public string ModifiedDisplay => Modified?.ToString("yyyy-MM-dd  HH:mm") ?? "";
    public string CreatedDisplay  => Created?.ToString("yyyy-MM-dd  HH:mm")  ?? "";

    public event PropertyChangedEventHandler? PropertyChanged;
}
