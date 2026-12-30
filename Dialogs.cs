using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace FileSystemTool;

/// <summary>Message boxes, folder pickers and folder drag-and-drop.</summary>
internal static class Dialogs
{
    public static Task Show(Window owner, string title, string message) =>
        Open(owner, title, message, "OK", null);

    public static Task<bool> Confirm(Window owner, string title, string message, string yes = "Yes", string no = "No") =>
        Open(owner, title, message, yes, no);

    private static Task<bool> Open(Window owner, string title, string message, string yes, string? no)
    {
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0)
        };
        var window = new Window
        {
            Title = title, SizeToContent = SizeToContent.WidthAndHeight,
            MinWidth = 320, MaxWidth = 620, MaxHeight = 600, CanResize = false, ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };

        // Without a "no" button Escape and Enter both dismiss; with one, Escape means "no".
        var yesButton = new Button { Content = yes, MinWidth = 80, IsDefault = true, IsCancel = no == null,
                                     HorizontalContentAlignment = HorizontalAlignment.Center };
        yesButton.Click += (_, _) => window.Close(true);
        if (no != null)
        {
            var noButton = new Button { Content = no, MinWidth = 80, IsCancel = true,
                                        HorizontalContentAlignment = HorizontalAlignment.Center };
            noButton.Click += (_, _) => window.Close(false);
            buttons.Children.Add(noButton);
        }
        buttons.Children.Add(yesButton);

        var panel = new DockPanel { Margin = new Thickness(20) };
        DockPanel.SetDock(buttons, Dock.Bottom);
        panel.Children.Add(buttons);
        panel.Children.Add(new ScrollViewer
        {
            Content = new SelectableTextBlock { Text = message, TextWrapping = TextWrapping.Wrap, FontSize = 13 }
        });
        window.Content = panel;
        return window.ShowDialog<bool>(owner);
    }

    public static async Task BrowseInto(Visual owner, TextBox target)
    {
        var storage = TopLevel.GetTopLevel(owner)!.StorageProvider;
        var picked = await storage.OpenFolderPickerAsync(new FolderPickerOpenOptions { AllowMultiple = false });
        if (picked.FirstOrDefault()?.TryGetLocalPath() is { } path)
            target.Text = Path.TrimEndingDirectorySeparator(path);
    }

    public static async Task CopyText(Visual owner, string text)
    {
        if (TopLevel.GetTopLevel(owner)?.Clipboard is { } clipboard)
            await clipboard.SetTextAsync(text);
    }

    /// <summary>Lets a folder (or a file, meaning its folder) be dropped on a text box.</summary>
    public static void AcceptFolderDrops(TextBox box)
    {
        DragDrop.SetAllowDrop(box, true);
        box.AddHandler(DragDrop.DragOverEvent, (_, e) =>
        {
            e.DragEffects = e.DataTransfer.Contains(DataFormat.File) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }, RoutingStrategies.Tunnel | RoutingStrategies.Bubble);
        box.AddHandler(DragDrop.DropEvent, (_, e) =>
        {
            var path = e.DataTransfer.TryGetFiles()?.FirstOrDefault()?.TryGetLocalPath();
            var folder = Directory.Exists(path) ? path : File.Exists(path) ? Path.GetDirectoryName(path) : null;
            if (folder != null) box.Text = Path.TrimEndingDirectorySeparator(folder);
            e.Handled = true;
        }, RoutingStrategies.Tunnel | RoutingStrategies.Bubble);
    }
}
