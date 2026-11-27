using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using ImageSkeletonizer.Core;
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

        // The preview edits the view model's paths in place; record undo steps around each edit.
        Preview.EditStarting += (_, description) => Vm?.BeginEdit(description);
        Preview.EditCompleted += (_, _) => Vm?.EndEdit();
        Preview.SelectionChanged += (_, _) => UpdateEditButtons();
        DrawToggle.IsCheckedChanged += (_, _) =>
        {
            bool on = DrawToggle.IsChecked == true;
            if (Preview.DrawMode != on) Preview.DrawMode = on;
            UpdateEditButtons();
            Preview.Focus();
        };
        Preview.PropertyChanged += (_, args) =>
        {
            if (args.Property != ImageSkeletonizer.Controls.PreviewCanvas.DrawModeProperty) return;
            if (DrawToggle.IsChecked != Preview.DrawMode) DrawToggle.IsChecked = Preview.DrawMode;
            UpdateEditButtons();
        };
        // Tunnel so shortcuts work wherever focus is (except while typing in a number box).
        AddHandler(KeyDownEvent, OnWindowKeyDown, RoutingStrategies.Tunnel);
    }

    private const string HintNone = "Click a path to edit it · hover near a part of the drawing with no line to get a suggested line, click to add it · double-click a path to add a node";
    private const string HintPath = "Click a node to show its handles · drag nodes to move them · double-click the path to add a node · Shift+Del deletes the path";
    private const string HintDraw = "Drag to draw freehand · click next to an untraced line to add the suggested line · or click point to point, then double-click / Enter / right-click to finish · start or end on a line's end to continue it · click the first point to close · Backspace removes a point · Esc stops";
    private const string HintNode = "Drag the node or its blue handles · Alt+drag a handle for a sharp corner · double-click toggles smooth/corner · Del deletes · Ctrl+click at an end extends the path";

    private void UpdateEditButtons()
    {
        bool node = Preview.HasSelectedNode;
        bool path = Preview.SelectedPath != null;
        var kind = Preview.SelectedNodeKind;
        SmoothNodeButton.IsEnabled = node && kind != NodeKind.Smooth;
        CornerNodeButton.IsEnabled = node && kind != NodeKind.Corner;
        DeleteNodeButton.IsEnabled = node;
        DeletePathButton.IsEnabled = path;
        EditHint.Text = Preview.DrawMode ? HintDraw : node ? HintNode : path ? HintPath : HintNone;
        ToolTip.SetTip(EditHint, EditHint.Text);
        if (Preview.DrawMode)
        {
            SmoothNodeButton.IsEnabled = CornerNodeButton.IsEnabled = DeleteNodeButton.IsEnabled = false;
        }
    }

    private void OnSmoothNodeClick(object? sender, RoutedEventArgs e) { Preview.SetSelectedKind(NodeKind.Smooth); Preview.Focus(); }
    private void OnCornerNodeClick(object? sender, RoutedEventArgs e) { Preview.SetSelectedKind(NodeKind.Corner); Preview.Focus(); }
    private void OnDeleteNodeClick(object? sender, RoutedEventArgs e) { Preview.DeleteSelection(wholePath: false); Preview.Focus(); }
    private void OnDeletePathClick(object? sender, RoutedEventArgs e) { Preview.DeleteSelection(wholePath: true); Preview.Focus(); }

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (Vm is not { } vm) return;
        // Leave keys alone while the user is typing in a text/number field.
        if (FocusManager?.GetFocusedElement() is TextBox) return;

        bool ctrl = (e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0;
        bool shift = (e.KeyModifiers & KeyModifiers.Shift) != 0;

        if (e.Key == Key.D && !ctrl && vm.HasImage)
        {
            Preview.DrawMode = !Preview.DrawMode;
            e.Handled = true;
            return;
        }
        if (Preview.DrawMode)
        {
            switch (e.Key)
            {
                case Key.Enter:
                    Preview.FinishDraft();
                    e.Handled = true;
                    return;
                case Key.Escape:
                    if (Preview.HasDraft) Preview.FinishDraft();
                    else Preview.DrawMode = false;
                    e.Handled = true;
                    return;
                case Key.Back:
                case Key.Delete:
                case Key.Z when ctrl && !shift && Preview.HasDraft:
                    // While drawing, these take back the last point rather than editing paths.
                    if (Preview.RemoveLastDraftPoint()) { e.Handled = true; return; }
                    break;
            }
        }

        switch (e.Key)
        {
            case Key.Z when ctrl && !shift:
                if (vm.CanUndo) vm.UndoCommand.Execute().Subscribe();
                e.Handled = true;
                break;
            case Key.Y when ctrl:
            case Key.Z when ctrl && shift:
                if (vm.CanRedo) vm.RedoCommand.Execute().Subscribe();
                e.Handled = true;
                break;
            case Key.Delete:
            case Key.Back:
                e.Handled = Preview.DeleteSelection(wholePath: shift);
                break;
            case Key.Escape:
                Preview.ClearSelection();
                e.Handled = true;
                break;
            case Key.S when !ctrl:
                e.Handled = Preview.SetSelectedKind(NodeKind.Smooth);
                break;
            case Key.C when !ctrl:
                e.Handled = Preview.SetSelectedKind(NodeKind.Corner);
                break;
        }
    }

    private MainWindowViewModel? Vm => DataContext as MainWindowViewModel;

    private bool _geometryRestored;

    /// <summary>Puts the window back where it was last time (if that spot is still on a screen).</summary>
    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_geometryRestored || Vm is not { } vm) return;
        _geometryRestored = true;
        var s = vm.Settings;
        if (s.WindowWidth is > 300 and < 20000 && s.WindowHeight is > 200 and < 20000)
        {
            Width = s.WindowWidth.Value;
            Height = s.WindowHeight.Value;
        }
        if (s.WindowX is { } x && s.WindowY is { } y)
        {
            var pos = new PixelPoint(x, y);
            // Only restore the position if its top-left area is on one of the current screens.
            bool visible = Screens.All.Any(sc => sc.WorkingArea.Contains(new PixelPoint(x + 40, y + 20)));
            if (visible)
            {
                WindowStartupLocation = WindowStartupLocation.Manual;
                Position = pos;
            }
        }
        if (s.WindowMaximized) WindowState = WindowState.Maximized;
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (Vm is not { } vm) return;
        var s = vm.Settings;
        s.WindowMaximized = WindowState == WindowState.Maximized;
        if (WindowState == WindowState.Normal)
        {
            s.WindowWidth = Width;
            s.WindowHeight = Height;
            s.WindowX = Position.X;
            s.WindowY = Position.Y;
        }
        vm.SaveSettings();
    }

    private async Task<IStorageFolder?> LastFolderAsync()
    {
        var dir = Vm?.FilePath is { } src ? Path.GetDirectoryName(src) : Vm?.Settings.LastFolder;
        if (dir == null || !Directory.Exists(dir)) return null;
        return await StorageProvider.TryGetFolderFromPathAsync(dir);
    }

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
        var start = await LastFolderAsync();
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Open drawing",
            AllowMultiple = false,
            SuggestedStartLocation = start,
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
        var startFolder = await LastFolderAsync();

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
