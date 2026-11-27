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

    private static bool IsImage(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        return ext.Length > 1 && ImagePatterns.Any(p => p.EndsWith(ext));
    }

    /// <summary>First image and first SVG among the dragged files (either may be null).</summary>
    private static (string? image, string? svg) DroppedPaths(DragEventArgs e)
    {
        string? image = null, svg = null;
        var files = e.DataTransfer.TryGetFiles();
        if (files == null) return (null, null);
        foreach (var f in files)
        {
            var path = f.TryGetLocalPath();
            if (path == null) continue;
            if (svg == null && MainWindowViewModel.IsSvg(path)) svg = path;
            else if (image == null && IsImage(path)) image = path;
        }
        return (image, svg);
    }

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        var (image, svg) = DroppedPaths(e);
        bool ok = image != null || svg != null;
        e.DragEffects = ok ? DragDropEffects.Copy : DragDropEffects.None;
        DropOverlay.IsVisible = ok;
        DropOverlayText.Text = image != null
            ? (svg != null ? "Drop to apply the SVG's settings to this image" : "Drop to open this image")
            : "Drop to load settings from this SVG (paths are not imported)";
        e.Handled = true;
    }

    private async void OnDrop(object? sender, DragEventArgs e)
    {
        DropOverlay.IsVisible = false;
        if (Vm is not { } vm) return;
        var (image, svg) = DroppedPaths(e);
        // An SVG only ever contributes its settings. Apply them first so a new image dropped
        // together with it is processed with them straight away.
        if (svg != null) await vm.LoadSettingsFromSvgAsync(svg);
        if (image != null) await vm.LoadImageAsync(image);
    }

    private async void OnLoadSettingsClick(object? sender, RoutedEventArgs e)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Load settings from an exported SVG",
            AllowMultiple = false,
            FileTypeFilter = new[] { new FilePickerFileType("SVG exported by ImageSkeletonizer") { Patterns = new[] { "*.svg" }, MimeTypes = new[] { "image/svg+xml" } } },
        });
        var path = files.FirstOrDefault()?.TryGetLocalPath();
        if (path != null && Vm != null) await Vm.LoadSettingsFromSvgAsync(path);
    }

    private async void OnOpenClick(object? sender, RoutedEventArgs e)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Open drawing",
            AllowMultiple = false,
            FileTypeFilter = new[]
            {
                new FilePickerFileType("Images (PNG, JPG, GIF, WebP, BMP)") { Patterns = ImagePatterns, MimeTypes = new[] { "image/png", "image/jpeg", "image/gif", "image/webp", "image/bmp" } },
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
