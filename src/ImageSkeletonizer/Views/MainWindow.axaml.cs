using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using ImageSkeletonizer.ViewModels;

namespace ImageSkeletonizer.Views;

public partial class MainWindow : Window
{
    private static readonly string[] ImagePatterns = { "*.png", "*.jpg", "*.jpeg", "*.bmp", "*.webp", "*.gif" };

    public MainWindow()
    {
        InitializeComponent();
        AddHandler(DragDrop.DragEnterEvent, OnDragOver);
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DragLeaveEvent, (_, _) => DropOverlay.IsVisible = false);
        AddHandler(DragDrop.DropEvent, OnDrop);
    }

    private MainWindowViewModel? Vm => DataContext as MainWindowViewModel;

    private static string? FirstImagePath(DragEventArgs e)
    {
        var files = e.DataTransfer.TryGetFiles();
        if (files == null) return null;
        foreach (var f in files)
        {
            var path = f.TryGetLocalPath();
            if (path == null) continue;
            var ext = Path.GetExtension(path).ToLowerInvariant();
            if (ImagePatterns.Any(p => p.EndsWith(ext))) return path;
        }
        return null;
    }

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        bool ok = FirstImagePath(e) != null;
        e.DragEffects = ok ? DragDropEffects.Copy : DragDropEffects.None;
        DropOverlay.IsVisible = ok;
        e.Handled = true;
    }

    private async void OnDrop(object? sender, DragEventArgs e)
    {
        DropOverlay.IsVisible = false;
        var path = FirstImagePath(e);
        if (path != null && Vm != null) await Vm.LoadImageAsync(path);
    }

    private async void OnOpenClick(object? sender, RoutedEventArgs e)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Open drawing",
            AllowMultiple = false,
            FileTypeFilter = new[]
            {
                new FilePickerFileType("Images") { Patterns = ImagePatterns, MimeTypes = new[] { "image/png", "image/jpeg" } },
                FilePickerFileTypes.All,
            },
        });
        var path = files.FirstOrDefault()?.TryGetLocalPath();
        if (path != null && Vm != null) await Vm.LoadImageAsync(path);
    }

    private async void OnExportClick(object? sender, RoutedEventArgs e)
    {
        if (Vm is not { HasImage: true } vm) return;
        IStorageFolder? startFolder = null;
        if (vm.FilePath is { } src && Path.GetDirectoryName(src) is { } dir)
            startFolder = await StorageProvider.TryGetFolderFromPathAsync(dir);

        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Export single-line SVG",
            SuggestedFileName = vm.SuggestedSvgName,
            DefaultExtension = "svg",
            SuggestedStartLocation = startFolder,
            ShowOverwritePrompt = true,
            FileTypeChoices = new[] { new FilePickerFileType("SVG") { Patterns = new[] { "*.svg" }, MimeTypes = new[] { "image/svg+xml" } } },
        });
        if (file == null) return;
        try
        {
            var svg = vm.BuildSvg();
            await using var stream = await file.OpenWriteAsync();
            if (stream.CanSeek) stream.SetLength(0);
            await using var writer = new StreamWriter(stream);
            await writer.WriteAsync(svg);
            vm.ReportSaved(file.TryGetLocalPath() ?? file.Name);
        }
        catch (Exception ex)
        {
            vm.ReportError($"Could not save SVG: {ex.Message}");
        }
    }

    private void OnFitClick(object? sender, RoutedEventArgs e) => Preview.FitToView();
}
