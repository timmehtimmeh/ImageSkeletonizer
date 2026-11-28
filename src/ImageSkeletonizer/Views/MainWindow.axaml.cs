using ImageSkeletonizer.Services;
using Avalonia.Threading;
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
        Opened += (_, _) => StartUpdateChecks();
        // Hovering "Snap ends" previews the moves on the drawing.
        SnapEndsButton.PointerEntered += (_, _) => { if (Vm is { } vm) Preview.ShowSnapPreview(vm.SnapEndsDistance); };
        SnapEndsButton.PointerExited += (_, _) => Preview.ClearSnapPreview();
        // Same for "Join at ends".
        JoinEndsButton.PointerEntered += (_, _) => Preview.ShowJoinPreview();
        JoinEndsButton.PointerExited += (_, _) => Preview.ClearJoinPreview();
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
    private const string HintPath = "Click a node to show its handles · drag nodes to move them · double-click the path to add a node · J joins it with the lines that continue it at its ends · Shift+Del deletes the path";
    private const string HintDraw = "Drag to draw freehand · click next to an untraced line to add the suggested line · or click point to point, then double-click / Enter / right-click to finish · start or end on a line's end to continue it · click the first point to close · Backspace removes a point · Esc stops";
    private const string HintNodeEnd = "Drag this end onto another line's end to join them, onto the middle of a line to attach to it (hold Shift to split that line and continue along it) · J joins it with the line that continues it here · Del deletes";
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
        JoinEndsButton.Content = path ? "Join at ends" : "Join all at ends";
        EditHint.Text = Preview.DrawMode ? HintDraw : node ? (Preview.SelectedNodeIsEnd ? HintNodeEnd : HintNode) : path ? HintPath : HintNone;
        // The hint wraps onto its own line, so no tooltip is needed to read it.
        if (Preview.DrawMode)
        {
            SmoothNodeButton.IsEnabled = CornerNodeButton.IsEnabled = DeleteNodeButton.IsEnabled = false;
        }
    }

    private void OnSmoothNodeClick(object? sender, RoutedEventArgs e) { Preview.SetSelectedKind(NodeKind.Smooth); Preview.Focus(); }
    private void OnCornerNodeClick(object? sender, RoutedEventArgs e) { Preview.SetSelectedKind(NodeKind.Corner); Preview.Focus(); }
    private void OnDeleteNodeClick(object? sender, RoutedEventArgs e) { Preview.DeleteSelection(wholePath: false); Preview.Focus(); }
    private void OnDeletePathClick(object? sender, RoutedEventArgs e) { Preview.DeleteSelection(wholePath: true); Preview.Focus(); }

    private void OnJoinEndsClick(object? sender, RoutedEventArgs e) => JoinAtEnds();

    private void JoinAtEnds()
    {
        if (Vm is not { } vm) return;
        bool selection = Preview.JoinWorksOnSelection;
        vm.ReportJoin(Preview.JoinSelectionAtEnds(), selection);
        if (JoinEndsButton.IsPointerOver) Preview.ShowJoinPreview();
        Preview.Focus();
    }

    private void OnSnapEndsClick(object? sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm) return;
        var (n, removed, combined) = Preview.SnapEnds(vm.SnapEndsDistance);
        vm.ReportSnap(n, removed, combined);
        // Still hovering: show what (if anything) is left to snap.
        if (SnapEndsButton.IsPointerOver) Preview.ShowSnapPreview(vm.SnapEndsDistance);
    }

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (Vm is not { } vm) return;
        // Leave keys alone while the user is typing in a text/number field.
        if (FocusManager?.GetFocusedElement() is TextBox) return;

        bool ctrl = (e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0;
        bool shift = (e.KeyModifiers & KeyModifiers.Shift) != 0;

        if (ctrl && e.Key == Key.S)
        {
            _ = SaveProjectAsync(saveAs: shift);
            e.Handled = true;
            return;
        }
        if (e.Key == Key.F1)
        {
            ShowHelp();
            e.Handled = true;
            return;
        }
        if (ctrl && e.Key == Key.Q)
        {
            Close(); // asks about unsaved changes
            e.Handled = true;
            return;
        }
        if (ctrl && e.Key == Key.O)
        {
            OnOpenClick(this, new RoutedEventArgs());
            e.Handled = true;
            return;
        }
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
            case Key.J when !ctrl:
                if (!Preview.DrawMode)
                {
                    JoinAtEnds();
                    e.Handled = true;
                }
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
        vm.ConfirmRetrace = () => RetraceDialog.AskAsync(this);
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

    private bool _closeConfirmed;
    private bool _askingToClose;

    protected override async void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (Vm is not { } vm) return;

        // A line still being drawn counts as an edit.
        if (!_closeConfirmed) Preview.FinishDraft();

        if (vm.IsDirty && !_closeConfirmed)
        {
            // Keep the window open while we ask; close again afterwards if the user agrees.
            e.Cancel = true;
            if (_askingToClose) return;
            _askingToClose = true;
            try
            {
                var choice = await UnsavedChangesDialog.AskAsync(this, vm.ProjectPath != null ? Path.GetFileName(vm.ProjectPath) : vm.SuggestedProjectName);
                if (choice == UnsavedChoice.Cancel || (choice == UnsavedChoice.Save && !await SaveProjectAsync(saveAs: false)))
                {
                    // Staying open (save cancelled or failed): an update waiting for the app to close is called off.
                    if (_installOnClose != null)
                    {
                        _installOnClose = null;
                        vm.ReportUpdateCancelled();
                    }
                    return;
                }
                _closeConfirmed = true;
            }
            finally
            {
                _askingToClose = false;
            }
            Close();
            return;
        }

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

    /// <summary>First image, first SVG and first project among the dragged files (any may be null).</summary>
    private static (string? image, string? svg, string? project) DroppedPaths(DragEventArgs e)
    {
        string? image = null, svg = null, project = null;
        var files = e.DataTransfer.TryGetFiles();
        if (files == null) return (null, null, null);
        foreach (var f in files)
        {
            var path = f.TryGetLocalPath();
            if (path == null) continue;
            if (project == null && MainWindowViewModel.IsProject(path)) project = path;
            else if (svg == null && MainWindowViewModel.IsSvg(path)) svg = path;
            else if (image == null && IsImage(path)) image = path;
        }
        return (image, svg, project);
    }

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        var (image, svg, project) = DroppedPaths(e);
        bool ok = image != null || svg != null || project != null;
        e.DragEffects = ok ? DragDropEffects.Copy : DragDropEffects.None;
        DropOverlay.IsVisible = ok;
        DropOverlayText.Text = project != null ? "Drop to open this project"
            : image != null
            ? (svg != null ? "Drop to apply the SVG's settings to this image" : "Drop to open this image")
            : "Drop to load settings from this SVG (paths are not imported)";
        e.Handled = true;
    }

    private async void OnDrop(object? sender, DragEventArgs e)
    {
        DropOverlay.IsVisible = false;
        if (Vm is not { } vm) return;
        var (image, svg, project) = DroppedPaths(e);
        if (project != null)
        {
            await vm.LoadProjectAsync(project);
            return;
        }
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
            Title = "Open drawing or project",
            AllowMultiple = false,
            SuggestedStartLocation = start,
            FileTypeFilter = new[]
            {
                new FilePickerFileType("Drawings and projects") { Patterns = ImagePatterns.Append("*" + SkeletonProject.Extension).ToArray() },
                new FilePickerFileType("Images (PNG, JPG, GIF, WebP, BMP)") { Patterns = ImagePatterns, MimeTypes = new[] { "image/png", "image/jpeg", "image/gif", "image/webp", "image/bmp" } },
                new FilePickerFileType("ImageSkeletonizer projects (.isk)") { Patterns = new[] { "*" + SkeletonProject.Extension } },
                FilePickerFileTypes.All,
            },
        });
        var path = files.FirstOrDefault()?.TryGetLocalPath();
        if (path != null && Vm != null) await Vm.OpenPathAsync(path);
    }

    private async void OnSaveProjectClick(object? sender, RoutedEventArgs e) => await SaveProjectAsync(saveAs: false);
    private async void OnSaveProjectAsClick(object? sender, RoutedEventArgs e) => await SaveProjectAsync(saveAs: true);

    /// <summary>Saves to the current project file, or asks for a name the first time (or for Save as).</summary>
    private async Task<bool> SaveProjectAsync(bool saveAs)
    {
        if (Vm is not { HasImage: true } vm) return false;
        Preview.FinishDraft(); // include a line that is still being drawn
        string? target = saveAs ? null : vm.ProjectPath;
        if (target == null)
        {
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Save project",
                SuggestedFileName = vm.SuggestedProjectName,
                DefaultExtension = SkeletonProject.Extension.TrimStart('.'),
                SuggestedStartLocation = await LastFolderAsync(),
                ShowOverwritePrompt = true,
                FileTypeChoices = new[] { new FilePickerFileType("ImageSkeletonizer project") { Patterns = new[] { "*" + SkeletonProject.Extension } } },
            });
            target = file?.TryGetLocalPath();
            if (file != null && target == null) { vm.ReportError("Projects can only be saved to a local folder."); return false; }
            if (target == null) return false;
            if (!MainWindowViewModel.IsProject(target)) target += SkeletonProject.Extension;
        }
        return await vm.SaveProjectAsync(target);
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

    // ------------------------------------------------------------------ updates

    private Action? _installOnClose;
    private DispatcherTimer? _updateTimer;
    private bool _updateDialogOpen;
    private string? _laterVersion; // "Later" for this version: don't ask again until the next start

    /// <summary>Checks shortly after start-up, then every few hours, while the user wants that.</summary>
    private void StartUpdateChecks()
    {
        _updateTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
        _updateTimer.Tick += async (_, _) =>
        {
            _updateTimer.Interval = TimeSpan.FromHours(6);
            if (Vm?.Settings.CheckForUpdates == true) await CheckForUpdatesAsync(manual: false);
        };
        _updateTimer.Start();
    }

    /// <summary>
    /// Asks GitHub for a newer release and offers it. Automatic checks stay silent unless there is something to offer
    /// (and skip versions the user skipped or put off); a manual check always reports back.
    /// </summary>
    public async Task CheckForUpdatesAsync(bool manual)
    {
        if (Vm is not { } vm || _updateDialogOpen) return;
        var result = await UpdateService.CheckAsync();
        var settings = vm.Settings;
        Window owner = manual && _help is { IsVisible: true } ? _help : this;

        if (result.Status != UpdateCheckStatus.Available)
        {
            if (!manual) return;
            var (headline, detail) = result.Status switch
            {
                UpdateCheckStatus.UpToDate => ("You're up to date",
                    $"Image Skeletonizer {Updates.CurrentVersion.ToString(3)} is the latest version."),
                UpdateCheckStatus.NotPublished => ("No releases to check",
                    "GitHub didn't list any releases for Image Skeletonizer. Either none have been published yet, or the " +
                    "repository is private, which hides its releases from the app."),
                _ => ("Couldn't check for updates", $"{result.Error}. Check your internet connection and try again later."),
            };
            await ShowUpdateDialog(() => UpdateWindow.ShowMessageAsync(owner, settings, headline, detail));
            return;
        }

        var latest = result.Latest!.Version.ToString(3);
        if (!manual && (latest == settings.SkippedUpdateVersion || latest == _laterVersion)) return;

        (UpdateChoice Choice, Action? Install) answer = default;
        await ShowUpdateDialog(async () => answer = await UpdateWindow.OfferAsync(owner, settings, result));
        switch (answer.Choice)
        {
            case UpdateChoice.Skip:
                settings.SkippedUpdateVersion = latest;
                settings.Save();
                break;
            case UpdateChoice.Later:
                _laterVersion = latest;
                break;
            case UpdateChoice.Install when answer.Install != null:
                // Close normally (asking to save first); the installer starts once the window has closed.
                _installOnClose = answer.Install;
                _help?.Close();
                Close();
                break;
        }
    }

    private async Task ShowUpdateDialog(Func<Task> show)
    {
        _updateDialogOpen = true;
        try { await show(); }
        finally { _updateDialogOpen = false; }
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        _updateTimer?.Stop();
        if (_installOnClose is { } install)
        {
            try { install(); }
            catch (Exception ex) { System.Diagnostics.Trace.WriteLine($"Could not start the update: {ex.Message}"); }
        }
    }

    private HelpWindow? _help;

    private void OnHelpClick(object? sender, RoutedEventArgs e) => ShowHelp();

    /// <summary>Opens the help window next to the main window (or brings it to the front if it is already open).</summary>
    private void ShowHelp()
    {
        if (_help is { IsVisible: true })
        {
            _help.Activate();
            return;
        }
        _help = new HelpWindow();
        _help.CheckForUpdatesRequested += async (_, _) => await CheckForUpdatesAsync(manual: true);
        _help.Closed += (_, _) => _help = null;
        _help.Show(this);
    }
}
