using System.Diagnostics;
using System.Reactive;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using ImageSkeletonizer.Core;
using ReactiveUI;

namespace ImageSkeletonizer.ViewModels;

public sealed class MainWindowViewModel : ReactiveObject, IDisposable
{
    private const int MaxUndo = 100;

    private readonly Subject<int> _reprocess = new();
    private readonly IDisposable _pipeline;
    private int _requestGen;           // bumps on every re-trace request; stale requests are skipped
    private bool _suppressReprocess;   // set while undo/redo restores settings

    private GrayImage? _gray;
    private RasterResult? _raster;
    private RasterOptions? _rasterKey;

    // Options that produced the paths currently shown (used for the SVG metadata and undo).
    private RasterOptions? _resultRaster;
    private VectorOptions? _resultVector;
    private int? _resultThreshold;

    // Set when settings were loaded from an SVG before any image: keep its output width for the next image.
    private bool _keepWidthOnNextImage;

    // One-off note shown in front of the next processing status (e.g. "Settings from x.svg applied").
    private string? _pendingNote;

    /// <summary>A point in the edit history: the paths plus the settings that made them.</summary>
    private sealed record HistoryState(
        string Description, List<BezierPath> Paths, RasterOptions? Raster, VectorOptions? Vector, int? Threshold, int ManualEdits,
        string? TracedFingerprint);

    /// <summary>Fingerprint of the traced lines as the last trace produced them (null = unknown).</summary>
    private string? _tracedFingerprint;

    // Re-trace confirmation state.
    private bool _retraceConfirmed; // user agreed to re-trace over their edits; cleared by the next trace or edit
    private bool _askingRetrace;

    /// <summary>
    /// Set by the window: asks whether to re-trace and replace edits to traced lines. Returns whether to go ahead and
    /// whether to stop asking.
    /// </summary>
    public Func<Task<(bool Proceed, bool DontAskAgain)>>? ConfirmRetrace { get; set; }

    private bool _askBeforeRetrace = true;
    /// <summary>Ask before a settings change re-traces over edits made to traced lines.</summary>
    public bool AskBeforeRetrace { get => _askBeforeRetrace; set => this.RaiseAndSetIfChanged(ref _askBeforeRetrace, value); }

    /// <summary>True if traced lines were edited (moved, reshaped, deleted, joined...) since the last trace.</summary>
    public bool HasEditsToTracedLines()
    {
        var traced = Paths.Where(p => !p.UserAdded && p.Nodes.Count >= 2);
        if (_tracedFingerprint == null) return ManualEdits > 0; // e.g. a project from an older version
        return BezierPath.Fingerprint(traced) != _tracedFingerprint;
    }

    private void OnOptionChanged()
    {
        if (_suppressReprocess) return;
        if (_gray == null || _resultVector == null || _retraceConfirmed || !AskBeforeRetrace || ConfirmRetrace == null || !HasEditsToTracedLines())
        {
            Reprocess();
            return;
        }
        if (_askingRetrace) return; // more changes while the question is open (e.g. loading several settings at once)
        _ = AskAndRetraceAsync();
    }

    private async Task AskAndRetraceAsync()
    {
        _askingRetrace = true;
        try
        {
            var (proceed, dontAsk) = await ConfirmRetrace!();
            if (dontAsk) AskBeforeRetrace = false;
            if (proceed)
            {
                _retraceConfirmed = true;
                Reprocess();
            }
            else if (_resultRaster != null && _resultVector != null)
            {
                // Put the settings back to the ones that made the current lines.
                _suppressReprocess = true;
                try { ApplyProcessingOptions(_resultRaster, _resultVector); }
                finally { _suppressReprocess = false; }
                _pendingNote = null;
                Status = "Settings change cancelled – your edited lines are unchanged.";
            }
        }
        finally
        {
            _askingRetrace = false;
        }
    }

    private readonly List<HistoryState> _undo = new();
    private readonly List<HistoryState> _redo = new();

    /// <summary>Settings remembered between sessions (also holds the window geometry, filled in by the window).</summary>
    public AppSettings Settings { get; }

    private readonly IDisposable _autoSave;

    public MainWindowViewModel() : this(AppSettings.Load()) { }

    /// <param name="saved">Settings from the last session, or null to start with defaults.</param>
    public MainWindowViewModel(AppSettings? saved)
    {
        Settings = saved ?? new AppSettings();
        if (saved != null)
        {
            ApplySettings(new ExportSettings { Raster = saved.Raster, Vector = saved.Vector, Svg = saved.Svg });
            ShowOriginal = saved.ShowOriginal; ShowBinary = saved.ShowBinary; ShowSkeleton = saved.ShowSkeleton;
            ShowPaths = saved.ShowPaths; ColorStrokes = saved.ColorStrokes; ShowEndpoints = saved.ShowEndpoints;
            ShowSuggestions = saved.ShowSuggestions;
            AskBeforeRetrace = saved.AskBeforeRetrace;
            // Use the remembered output width for the first image too (instead of the 96 dpi default).
            _keepWidthOnNextImage = true;
            _status = "Drop a PNG, JPG, GIF or WebP drawing here, or click Open. (Your settings from last time are loaded.)";
        }

        _pipeline = _reprocess
            .Throttle(TimeSpan.FromMilliseconds(180))
            .Select(gen => Observable.FromAsync(ct => ProcessAsync(gen, ct)))
            .Switch()
            .Subscribe();

        ResetDefaultsCommand = ReactiveCommand.Create(ResetDefaults);
        UndoCommand = ReactiveCommand.Create(Undo, this.WhenAnyValue(x => x.CanUndo));
        RedoCommand = ReactiveCommand.Create(Redo, this.WhenAnyValue(x => x.CanRedo));

        // Any option change triggers a (debounced) re-trace.
        Changed.Where(e => e.PropertyName is { } n && OptionNames.Contains(n))
               // The snap distance only affects tracing while automatic snapping is on (it's also the button's distance).
               .Where(e => e.PropertyName != nameof(SnapEndsDistance) || SnapEnds)
               .Subscribe(_ => OnOptionChanged());

        // Plain-language explanations of the "× line width" settings, in pixels for the current drawing.
        this.WhenAnyValue(x => x.SpurWidthFactor, x => x.MergeJunctionFactor, x => x.TypicalLineWidth)
            .Subscribe(_ =>
            {
                this.RaisePropertyChanged(nameof(SpurWidthHint));
                this.RaisePropertyChanged(nameof(MergeJunctionHint));
            });

        // Remember settings: save shortly after the last change.
        _autoSave = Changed.Where(e => e.PropertyName is { } n && (OptionNames.Contains(n) || PersistedViewNames.Contains(n)))
            .Throttle(TimeSpan.FromMilliseconds(700))
            .ObserveOn(RxApp.MainThreadScheduler)
            .Subscribe(_ => SaveSettings());
    }

    private static readonly HashSet<string> PersistedViewNames = new()
    {
        nameof(WidthMm), nameof(StrokeWidthMm), nameof(ShowOriginal), nameof(ShowBinary), nameof(ShowSkeleton),
        nameof(ShowPaths), nameof(ColorStrokes), nameof(ShowEndpoints), nameof(ShowSuggestions), nameof(AskBeforeRetrace),
    };

    /// <summary>Writes the current settings to the settings file.</summary>
    public void SaveSettings()
    {
        var s = Settings;
        s.Raster = CurrentRasterOptions();
        s.Vector = CurrentVectorOptions();
        s.Svg = new SvgOptions { WidthMm = WidthMm, StrokeWidthMm = StrokeWidthMm };
        s.ShowOriginal = ShowOriginal; s.ShowBinary = ShowBinary; s.ShowSkeleton = ShowSkeleton;
        s.ShowPaths = ShowPaths; s.ColorStrokes = ColorStrokes; s.ShowEndpoints = ShowEndpoints;
        s.ShowSuggestions = ShowSuggestions;
        s.AskBeforeRetrace = AskBeforeRetrace;
        s.Save();
    }

    private static readonly HashSet<string> OptionNames = new()
    {
        nameof(AutoThreshold), nameof(Threshold), nameof(Invert), nameof(BlurSigma), nameof(FillHolesArea),
        nameof(MinSpeckArea), nameof(MinSpurLength), nameof(SpurWidthFactor), nameof(MergeJunctionFactor),
        nameof(JoinAtJunctions), nameof(JoinMaxTurnDegrees), nameof(Smooth), nameof(SmoothPasses),
        nameof(SimplifyTolerance), nameof(FitTolerance), nameof(CornerAngle), nameof(OptimizeOrder), nameof(MinStrokeLength),
        nameof(DotsAsCircles), nameof(DotMaxElongation), nameof(DotSizePercent), nameof(DotsFollowOutline),
        nameof(SnapEnds), nameof(SnapEndsDistance), nameof(TraceOutlines), nameof(JoinTouchingEnds),
    };

    public ReactiveCommand<Unit, Unit> ResetDefaultsCommand { get; }
    public ReactiveCommand<Unit, Unit> UndoCommand { get; }
    public ReactiveCommand<Unit, Unit> RedoCommand { get; }

    // ---------- Image / results ----------

    // The opened image file, kept so it can be stored inside a project file.
    private byte[]? _imageBytes;
    private string? _imageFileName;

    private string? _projectPath;
    /// <summary>The .isk project file being edited, or null if the work hasn't been saved as a project yet.</summary>
    public string? ProjectPath
    {
        get => _projectPath;
        private set { this.RaiseAndSetIfChanged(ref _projectPath, value); UpdateTitle(); }
    }

    private bool _isDirty;
    /// <summary>True when there are changes not yet saved to the project file.</summary>
    public bool IsDirty
    {
        get => _isDirty;
        private set { this.RaiseAndSetIfChanged(ref _isDirty, value); UpdateTitle(); }
    }

    private string _windowTitle = "Image Skeletonizer – single-line SVG for cutters";
    public string WindowTitle { get => _windowTitle; private set => this.RaiseAndSetIfChanged(ref _windowTitle, value); }

    private void UpdateTitle()
    {
        string? name = ProjectPath != null ? Path.GetFileName(ProjectPath) : _imageFileName;
        WindowTitle = name == null
            ? "Image Skeletonizer – single-line SVG for cutters"
            : $"{(IsDirty ? "• " : "")}{name} – Image Skeletonizer";
    }

    private string? _filePath;
    public string? FilePath { get => _filePath; private set => this.RaiseAndSetIfChanged(ref _filePath, value); }

    private Bitmap? _originalBitmap;
    public Bitmap? OriginalBitmap { get => _originalBitmap; private set => this.RaiseAndSetIfChanged(ref _originalBitmap, value); }

    private Bitmap? _binaryBitmap;
    public Bitmap? BinaryBitmap { get => _binaryBitmap; private set => this.RaiseAndSetIfChanged(ref _binaryBitmap, value); }

    private Bitmap? _skeletonBitmap;
    public Bitmap? SkeletonBitmap { get => _skeletonBitmap; private set => this.RaiseAndSetIfChanged(ref _skeletonBitmap, value); }

    /// <summary>The editable cut paths. The preview edits these in place (see <see cref="BeginEdit"/>).</summary>
    private List<BezierPath> _paths = new();
    public List<BezierPath> Paths { get => _paths; private set => this.RaiseAndSetIfChanged(ref _paths, value); }

    /// <summary>Suggests lines for parts of the current trace that have no path (built from the same raster).</summary>
    private LineSuggester? _suggester;
    public LineSuggester? Suggester { get => _suggester; private set => this.RaiseAndSetIfChanged(ref _suggester, value); }

    private bool _showSuggestions = true;
    public bool ShowSuggestions
    {
        get => _showSuggestions;
        set
        {
            this.RaiseAndSetIfChanged(ref _showSuggestions, value);
            this.RaisePropertyChanged(nameof(SuggestionsActive));
        }
    }

    private int _manualEdits;
    public int ManualEdits { get => _manualEdits; private set => this.RaiseAndSetIfChanged(ref _manualEdits, value); }

    private int _imageWidth, _imageHeight;
    public int ImageWidth { get => _imageWidth; private set => this.RaiseAndSetIfChanged(ref _imageWidth, value); }
    public int ImageHeight { get => _imageHeight; private set => this.RaiseAndSetIfChanged(ref _imageHeight, value); }

    private bool _hasImage;
    public bool HasImage { get => _hasImage; private set => this.RaiseAndSetIfChanged(ref _hasImage, value); }

    private bool _isBusy;
    public bool IsBusy { get => _isBusy; private set => this.RaiseAndSetIfChanged(ref _isBusy, value); }

    private string _status = "Drop a PNG, JPG, GIF or WebP drawing here, or click Open.";
    public string Status { get => _status; private set => this.RaiseAndSetIfChanged(ref _status, value); }

    // ---------- Undo / redo ----------

    private bool _canUndo, _canRedo;
    public bool CanUndo { get => _canUndo; private set => this.RaiseAndSetIfChanged(ref _canUndo, value); }
    public bool CanRedo { get => _canRedo; private set => this.RaiseAndSetIfChanged(ref _canRedo, value); }

    private string _undoTip = "Undo (Ctrl+Z)", _redoTip = "Redo (Ctrl+Y)";
    public string UndoTip { get => _undoTip; private set => this.RaiseAndSetIfChanged(ref _undoTip, value); }
    public string RedoTip { get => _redoTip; private set => this.RaiseAndSetIfChanged(ref _redoTip, value); }

    // ---------- Threshold / clean-up ----------

    private bool _autoThreshold = true;
    public bool AutoThreshold { get => _autoThreshold; set => this.RaiseAndSetIfChanged(ref _autoThreshold, value); }

    private int _threshold = 128;
    public int Threshold { get => _threshold; set => this.RaiseAndSetIfChanged(ref _threshold, value); }

    private bool _invert;
    public bool Invert { get => _invert; set => this.RaiseAndSetIfChanged(ref _invert, value); }

    private double _blurSigma;
    public double BlurSigma { get => _blurSigma; set => this.RaiseAndSetIfChanged(ref _blurSigma, value); }

    private int _fillHolesArea = 12;
    public int FillHolesArea { get => _fillHolesArea; set => this.RaiseAndSetIfChanged(ref _fillHolesArea, value); }

    private int _minSpeckArea = 12;
    public int MinSpeckArea { get => _minSpeckArea; set => this.RaiseAndSetIfChanged(ref _minSpeckArea, value); }

    // ---------- Tracing ----------

    private double _minSpurLength = 8;
    public double MinSpurLength { get => _minSpurLength; set => this.RaiseAndSetIfChanged(ref _minSpurLength, value); }

    private double _spurWidthFactor = 2.0;
    public double SpurWidthFactor { get => _spurWidthFactor; set => this.RaiseAndSetIfChanged(ref _spurWidthFactor, value); }

    private bool _traceOutlines;
    /// <summary>Cut around the edges of the ink instead of along the middle of each line.</summary>
    public bool TraceOutlines
    {
        get => _traceOutlines;
        set
        {
            if (_traceOutlines == value) return;
            this.RaiseAndSetIfChanged(ref _traceOutlines, value);
            this.RaisePropertyChanged(nameof(TraceCentreLines));
            this.RaisePropertyChanged(nameof(SuggestionsActive));
        }
    }

    /// <summary>Suggested lines are centre lines, so they're only offered when tracing centre lines.</summary>
    public bool SuggestionsActive => ShowSuggestions && !TraceOutlines;

    /// <summary>The opposite of <see cref="TraceOutlines"/> (for the radio buttons and for greying out).</summary>
    public bool TraceCentreLines { get => !TraceOutlines; set => TraceOutlines = !value; }

    private bool _joinTouchingEnds = true;
    /// <summary>Join lines whose ends touch into single cuts after tracing.</summary>
    public bool JoinTouchingEnds { get => _joinTouchingEnds; set => this.RaiseAndSetIfChanged(ref _joinTouchingEnds, value); }

    private bool _snapEnds = true;
    /// <summary>Move loose ends onto nearby lines automatically after every trace.</summary>
    public bool SnapEnds { get => _snapEnds; set => this.RaiseAndSetIfChanged(ref _snapEnds, value); }

    private double _snapEndsDistance = 3;
    /// <summary>How close (px) a loose end must be to another line to be snapped onto it (automatically and by the button).</summary>
    public double SnapEndsDistance { get => _snapEndsDistance; set => this.RaiseAndSetIfChanged(ref _snapEndsDistance, value); }

    private double? _typicalLineWidth;
    /// <summary>Typical width (px) of the drawn lines in the current image, for the settings explanations.</summary>
    public double? TypicalLineWidth { get => _typicalLineWidth; private set => this.RaiseAndSetIfChanged(ref _typicalLineWidth, value); }

    // The two factors below multiply the line's half-width (its radius) where the branch or crossing is.
    public string SpurWidthHint => WidthHint(
        "Removes the little forks that thinning leaves at line ends and corners. A fork is removed if it is shorter " +
        "than the px value above, or shorter than this number × half the line's width",
        SpurWidthFactor, "removes forks up to");

    public string MergeJunctionHint => WidthHint(
        "Where two thick lines cross, thinning makes two forks a short way apart instead of one crossing. Forks " +
        "closer together than this number × half the line's width are treated as one crossing (never less than 3 px)",
        MergeJunctionFactor, "merges forks up to");

    private string WidthHint(string what, double factor, string verb)
    {
        if (TypicalLineWidth is not { } w || factor <= 0) return what + ". 0 = off.";
        double px = factor * w / 2;
        return $"{what}. This drawing's lines are about {w:0.#} px wide, so {factor:0.##} {verb} {px:0.#} px.";
    }

    private double _mergeJunctionFactor = 2.0;
    public double MergeJunctionFactor { get => _mergeJunctionFactor; set => this.RaiseAndSetIfChanged(ref _mergeJunctionFactor, value); }

    private bool _joinAtJunctions = true;
    public bool JoinAtJunctions { get => _joinAtJunctions; set => this.RaiseAndSetIfChanged(ref _joinAtJunctions, value); }

    private double _joinMaxTurnDegrees = 45;
    public double JoinMaxTurnDegrees { get => _joinMaxTurnDegrees; set => this.RaiseAndSetIfChanged(ref _joinMaxTurnDegrees, value); }

    private double _minStrokeLength = 6;
    public double MinStrokeLength { get => _minStrokeLength; set => this.RaiseAndSetIfChanged(ref _minStrokeLength, value); }

    private bool _dotsAsCircles = true;
    public bool DotsAsCircles { get => _dotsAsCircles; set => this.RaiseAndSetIfChanged(ref _dotsAsCircles, value); }

    private double _dotMaxElongation = 2.5;
    public double DotMaxElongation { get => _dotMaxElongation; set => this.RaiseAndSetIfChanged(ref _dotMaxElongation, value); }

    private bool _dotsFollowOutline = true;
    public bool DotsFollowOutline { get => _dotsFollowOutline; set => this.RaiseAndSetIfChanged(ref _dotsFollowOutline, value); }

    private double _dotSizePercent = 100;
    public double DotSizePercent { get => _dotSizePercent; set => this.RaiseAndSetIfChanged(ref _dotSizePercent, value); }

    private bool _optimizeOrder = true;
    public bool OptimizeOrder { get => _optimizeOrder; set => this.RaiseAndSetIfChanged(ref _optimizeOrder, value); }

    // ---------- Smoothing / curves ----------

    private bool _smooth = true;
    public bool Smooth { get => _smooth; set => this.RaiseAndSetIfChanged(ref _smooth, value); }

    private int _smoothPasses = 6;
    public int SmoothPasses { get => _smoothPasses; set => this.RaiseAndSetIfChanged(ref _smoothPasses, value); }

    private double _fitTolerance = 1.0;
    public double FitTolerance { get => _fitTolerance; set => this.RaiseAndSetIfChanged(ref _fitTolerance, value); }

    private double _cornerAngle = 60;
    public double CornerAngle { get => _cornerAngle; set => this.RaiseAndSetIfChanged(ref _cornerAngle, value); }

    private double _simplifyTolerance = 0.6;
    public double SimplifyTolerance { get => _simplifyTolerance; set => this.RaiseAndSetIfChanged(ref _simplifyTolerance, value); }

    // ---------- Export ----------

    private double _widthMm = 100;
    public double WidthMm
    {
        get => _widthMm;
        set { this.RaiseAndSetIfChanged(ref _widthMm, value); this.RaisePropertyChanged(nameof(HeightMm)); }
    }

    public double HeightMm => ImageWidth > 0 ? Math.Round(WidthMm * ImageHeight / ImageWidth, 2) : 0;

    private double _strokeWidthMm = 0.2;
    public double StrokeWidthMm { get => _strokeWidthMm; set => this.RaiseAndSetIfChanged(ref _strokeWidthMm, value); }

    // ---------- Preview layers ----------

    private bool _showOriginal = true;
    public bool ShowOriginal { get => _showOriginal; set => this.RaiseAndSetIfChanged(ref _showOriginal, value); }

    private bool _showBinary;
    public bool ShowBinary { get => _showBinary; set => this.RaiseAndSetIfChanged(ref _showBinary, value); }

    private bool _showSkeleton;
    public bool ShowSkeleton { get => _showSkeleton; set => this.RaiseAndSetIfChanged(ref _showSkeleton, value); }

    private bool _showPaths = true;
    public bool ShowPaths { get => _showPaths; set => this.RaiseAndSetIfChanged(ref _showPaths, value); }

    private bool _colorStrokes = true;
    public bool ColorStrokes { get => _colorStrokes; set => this.RaiseAndSetIfChanged(ref _colorStrokes, value); }

    private bool _showEndpoints = true;
    public bool ShowEndpoints { get => _showEndpoints; set => this.RaiseAndSetIfChanged(ref _showEndpoints, value); }

    // ---------- Actions ----------

    public async Task LoadImageAsync(string path)
    {
        try
        {
            IsBusy = true;
            Status = $"Loading {Path.GetFileName(path)}…";
            var bytes = await File.ReadAllBytesAsync(path);
            var gray = await Task.Run(() => GrayImage.Load(new MemoryStream(bytes)));
            var original = new Bitmap(new MemoryStream(bytes));

            _imageBytes = bytes;
            _imageFileName = Path.GetFileName(path);
            ProjectPath = null;
            IsDirty = false;
            _gray = gray;
            _raster = null;
            _rasterKey = null;
            FilePath = path;
            Settings.LastFolder = Path.GetDirectoryName(Path.GetFullPath(path));
            OriginalBitmap = original;
            BinaryBitmap = null;
            SkeletonBitmap = null;
            Paths = new List<BezierPath>();
            Suggester = null;
            ManualEdits = 0;
            _tracedFingerprint = null;
            _resultRaster = null;
            _resultVector = null;
            _resultThreshold = null;
            _undo.Clear();
            _redo.Clear();
            UpdateHistoryState();
            ImageWidth = gray.Width;
            ImageHeight = gray.Height;
            // Default physical size: the image at 96 dpi, capped at 300 mm wide (fits a typical cutting bed),
            // unless the width was just taken from an SVG's saved settings.
            if (!_keepWidthOnNextImage) WidthMm = Math.Round(Math.Min(gray.Width * 25.4 / 96.0, 300), 1);
            _keepWidthOnNextImage = false;
            this.RaisePropertyChanged(nameof(HeightMm));
            HasImage = true;
            Reprocess();
        }
        catch (Exception ex)
        {
            Status = $"Could not open {Path.GetFileName(path)}: {ex.Message}";
            IsBusy = false;
        }
    }

    public string BuildSvg() => SvgWriter.Write(Paths.Where(p => p.Nodes.Count >= 2).ToList(), ImageWidth, ImageHeight, new ExportSettings
    {
        Raster = _resultRaster ?? CurrentRasterOptions(),
        Vector = _resultVector ?? CurrentVectorOptions(),
        Svg = new SvgOptions { WidthMm = WidthMm, StrokeWidthMm = StrokeWidthMm },
        SourceFile = _imageFileName,
        ThresholdUsed = _resultThreshold,
        AppVersion = SvgMetadata.EngineVersion,
        Created = DateTimeOffset.Now,
        ManualEdits = ManualEdits,
    });

    public string SuggestedSvgName => BaseName + ".svg";

    public string SuggestedProjectName => BaseName + SkeletonProject.Extension;

    private string BaseName =>
        ProjectPath != null ? Path.GetFileNameWithoutExtension(ProjectPath)
        : _imageFileName != null ? Path.GetFileNameWithoutExtension(_imageFileName)
        : "drawing";

    public static bool IsProject(string path) => Path.GetExtension(path).Equals(SkeletonProject.Extension, StringComparison.OrdinalIgnoreCase);

    /// <summary>Saves the image, settings and current (edited) paths into a project file.</summary>
    public async Task<bool> SaveProjectAsync(string path)
    {
        if (_imageBytes == null || _imageFileName == null) return false;
        try
        {
            var project = new SkeletonProject
            {
                ImageFileName = _imageFileName,
                ImageBytes = _imageBytes,
                ImageWidth = ImageWidth,
                ImageHeight = ImageHeight,
                Paths = Paths.Where(p => p.Nodes.Count >= 2).Select(p => p.Clone()).ToList(),
                Settings = new ExportSettings
                {
                    Raster = _resultRaster ?? CurrentRasterOptions(),
                    Vector = _resultVector ?? CurrentVectorOptions(),
                    Svg = new SvgOptions { WidthMm = WidthMm, StrokeWidthMm = StrokeWidthMm },
                    SourceFile = _imageFileName,
                    ThresholdUsed = _resultThreshold,
                    ManualEdits = ManualEdits,
                    AppVersion = SvgMetadata.EngineVersion,
                    Created = DateTimeOffset.Now,
                },
                TracedFingerprint = _tracedFingerprint,
            };
            await Task.Run(() => project.Save(path));
            FileAssociations.ApplyFileIcon(path, _imageBytes); // Finder icon (macOS only)
            ProjectPath = path;
            FilePath = path;
            IsDirty = false;
            Settings.LastFolder = Path.GetDirectoryName(Path.GetFullPath(path));
            Status = $"Saved project {Path.GetFileName(path)} ({project.Paths.Count} paths)";
            return true;
        }
        catch (Exception ex)
        {
            Status = $"Could not save project: {ex.Message}";
            return false;
        }
    }

    /// <summary>
    /// Opens a project: the image, its settings and the saved paths exactly as they were (no re-trace), so editing
    /// continues where it left off. The ink overlays and line suggestions are rebuilt in the background.
    /// </summary>
    public async Task LoadProjectAsync(string path)
    {
        string name = Path.GetFileName(path);
        try
        {
            IsBusy = true;
            Status = $"Opening project {name}…";
            var project = await Task.Run(() => SkeletonProject.Load(path));
            var gray = await Task.Run(() => GrayImage.Load(new MemoryStream(project.ImageBytes)));
            var original = new Bitmap(new MemoryStream(project.ImageBytes));
            var st = project.Settings;

            _requestGen++; // drop any queued re-trace
            _imageBytes = project.ImageBytes;
            _imageFileName = project.ImageFileName;
            _gray = gray;
            _raster = null;
            _rasterKey = null;
            FilePath = path;
            OriginalBitmap = original;
            BinaryBitmap = null;
            SkeletonBitmap = null;
            Suggester = null;
            _undo.Clear();
            _redo.Clear();
            UpdateHistoryState();
            ImageWidth = gray.Width;
            ImageHeight = gray.Height;
            _keepWidthOnNextImage = false;

            // Apply the project's settings without re-tracing (that would replace the saved paths).
            _suppressReprocess = true;
            try { ApplySettings(st); }
            finally { _suppressReprocess = false; }
            this.RaisePropertyChanged(nameof(HeightMm));

            _resultRaster = st.Raster;
            _resultVector = st.Vector;
            _resultThreshold = st.ThresholdUsed;
            ManualEdits = st.ManualEdits;
            _tracedFingerprint = project.TracedFingerprint;
            Paths = project.Paths;
            HasImage = true;
            ProjectPath = path;
            IsDirty = false;
            Settings.LastFolder = Path.GetDirectoryName(Path.GetFullPath(path));
            IsBusy = false;
            ShowCounts($"Opened project {name}");
            _ = RefreshRasterOverlaysAsync(st.Raster); // overlays + suggestions for the saved settings
        }
        catch (Exception ex)
        {
            Status = $"Could not open project {name}: {ex.Message}";
            IsBusy = false;
        }
    }

    public void ReportSaved(string where) => Status = $"Saved {Paths.Count(p => p.Nodes.Count >= 2)} paths to {where}";

    public void ReportError(string message) => Status = message;

    public static bool IsSvg(string path) => Path.GetExtension(path).Equals(".svg", StringComparison.OrdinalIgnoreCase);

    /// <summary>Opens an image, or for an .svg loads only its saved settings.</summary>
    public Task OpenPathAsync(string path) =>
        IsProject(path) ? LoadProjectAsync(path) : IsSvg(path) ? LoadSettingsFromSvgAsync(path) : LoadImageAsync(path);

    /// <summary>
    /// Reads the settings embedded in an SVG exported by this app and applies them. The SVG's paths are
    /// never loaded: the settings are re-run on the current image, or used for the next image opened.
    /// </summary>
    public async Task LoadSettingsFromSvgAsync(string path)
    {
        string name = Path.GetFileName(path);
        try
        {
            var text = await File.ReadAllTextAsync(path);
            var settings = SvgMetadata.Read(text);
            if (settings == null)
            {
                Status = $"{name} has no ImageSkeletonizer settings. Only SVGs exported by this app (v1.1.0 or later) contain them.";
                return;
            }

            string origin = settings.SourceFile is { } src
                ? $" (made from {src}{(settings.Created is { } c ? $", {c.LocalDateTime:g}" : "")})"
                : "";
            if (HasImage)
            {
                bool same = CurrentRasterOptions() == settings.Raster && CurrentVectorOptions() == settings.Vector;
                _pendingNote = $"Settings from {name}{origin} applied";
                ApplySettings(settings); // re-traces (asking first if traced lines were edited)
                if (same)
                {
                    _pendingNote = null;
                    Status = $"{name}{origin} uses the same settings as now; nothing to re-trace.";
                }
            }
            else
            {
                ApplySettings(settings);
                _keepWidthOnNextImage = true;
                Status = $"Loaded settings from {name}{origin}. Open or drop an image to apply them.";
            }
        }
        catch (Exception ex)
        {
            Status = $"Could not read settings from {name}: {ex.Message}";
        }
    }

    // ---------- Manual editing (called by the preview canvas) ----------

    /// <summary>Call just before the preview changes <see cref="Paths"/>; records an undo point.</summary>
    public void BeginEdit(string description) => PushUndo(description);

    public void ReportUpdateCancelled() => Status = "Update cancelled – your work is still open. Check again from Help when you're ready.";

    public void ReportSnap(int moved, int removed, int combined)
    {
        if (moved + removed + combined == 0)
        {
            Status = $"No loose ends within {SnapEndsDistance:0.#} px of another line.";
            return;
        }
        var parts = new List<string>();
        if (moved > 0) parts.Add($"snapped {moved} line end{(moved == 1 ? "" : "s")} onto the nearest line");
        if (combined > 0) parts.Add($"combined {combined} pair{(combined == 1 ? "" : "s")} of lines that meet end to end");
        if (removed > 0) parts.Add($"removed {removed} doubled-up bit{(removed == 1 ? "" : "s")}");
        var text = string.Join(", ", parts);
        Status = char.ToUpper(text[0]) + text[1..] + " (Ctrl+Z undoes it).";
    }

    public void ReportJoin(int joins, bool selection) => Status = (joins, selection) switch
    {
        (0, true) => "No other line ends where this line ends, so there's nothing to join.",
        (0, false) => "No lines meet end to end, so there's nothing to join.",
        (1, true) => "Joined into one line (Ctrl+Z undoes it).",
        (_, true) => "Joined at both ends into one line (Ctrl+Z undoes it).",
        (_, false) => $"Joined {joins} pair{(joins == 1 ? "" : "s")} of lines that meet end to end into single cuts (Ctrl+Z undoes it).",
    };

    /// <summary>Call after the preview has changed <see cref="Paths"/>.</summary>
    public void EndEdit()
    {
        IsDirty = true;
        _retraceConfirmed = false;
        ManualEdits++;
        ShowCounts();
    }

    // ---------- Undo / redo ----------

    private HistoryState Capture(string description) => new(
        description, Paths.Select(p => p.Clone()).ToList(), _resultRaster, _resultVector, _resultThreshold, ManualEdits,
        _tracedFingerprint);

    private void PushUndo(string description)
    {
        _undo.Add(Capture(description));
        if (_undo.Count > MaxUndo) _undo.RemoveAt(0);
        _redo.Clear();
        UpdateHistoryState();
    }

    private void Undo()
    {
        if (_undo.Count == 0) return;
        var target = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        _redo.Add(Capture(target.Description));
        Restore(target, $"Undid: {target.Description}");
    }

    private void Redo()
    {
        if (_redo.Count == 0) return;
        var target = _redo[^1];
        _redo.RemoveAt(_redo.Count - 1);
        _undo.Add(Capture(target.Description));
        Restore(target, $"Redid: {target.Description}");
    }

    private void Restore(HistoryState s, string note)
    {
        IsDirty = true;
        _retraceConfirmed = false;
        _tracedFingerprint = s.TracedFingerprint;
        _requestGen++; // drop any re-trace that was queued for the settings we're leaving
        Paths = s.Paths.Select(p => p.Clone()).ToList();
        ManualEdits = s.ManualEdits;
        _resultRaster = s.Raster;
        _resultVector = s.Vector;
        _resultThreshold = s.Threshold;
        if (s.Raster != null && s.Vector != null)
        {
            _suppressReprocess = true;
            try { ApplyProcessingOptions(s.Raster, s.Vector); }
            finally { _suppressReprocess = false; }
            if (_rasterKey != s.Raster) _ = RefreshRasterOverlaysAsync(s.Raster);
            else if (_raster != null) Suggester = new LineSuggester(_raster, s.Vector);
        }
        UpdateHistoryState();
        ShowCounts(note);
    }

    private void UpdateHistoryState()
    {
        CanUndo = _undo.Count > 0;
        CanRedo = _redo.Count > 0;
        UndoTip = CanUndo ? $"Undo: {_undo[^1].Description} (Ctrl+Z)" : "Nothing to undo";
        RedoTip = CanRedo ? $"Redo: {_redo[^1].Description} (Ctrl+Y)" : "Nothing to redo";
    }

    private void ShowCounts(string? note = null)
    {
        var live = Paths.Where(p => p.Nodes.Count >= 2).ToList();
        string edits = ManualEdits > 0 ? $" · {ManualEdits} manual edit{(ManualEdits == 1 ? "" : "s")}" : "";
        Status = (note != null ? note + " · " : "") +
                 $"{live.Count} paths ({live.Count(p => p.Closed)} closed) · {live.Sum(p => p.Nodes.Count):N0} nodes{edits}";
    }

    // ---------- Settings ----------

    private void ApplySettings(ExportSettings s)
    {
        ApplyProcessingOptions(s.Raster, s.Vector);
        WidthMm = s.Svg.WidthMm;
        StrokeWidthMm = s.Svg.StrokeWidthMm;
    }

    private void ApplyProcessingOptions(RasterOptions r, VectorOptions v)
    {
        AutoThreshold = r.AutoThreshold; Threshold = r.Threshold; Invert = r.Invert; BlurSigma = r.BlurSigma;
        FillHolesArea = r.FillHolesArea; MinSpeckArea = r.MinSpeckArea;
        MinSpurLength = v.MinSpurLength; SpurWidthFactor = v.SpurWidthFactor; MergeJunctionFactor = v.MergeJunctionFactor;
        JoinAtJunctions = v.JoinAtJunctions; JoinMaxTurnDegrees = v.JoinMaxTurnDegrees; MinStrokeLength = v.MinStrokeLength;
        OptimizeOrder = v.OptimizeOrder; Smooth = v.Smooth; SmoothPasses = v.SmoothPasses;
        FitTolerance = v.FitTolerance; CornerAngle = v.CornerAngle; SimplifyTolerance = v.SimplifyTolerance;
        DotsAsCircles = v.DotsAsCircles; DotMaxElongation = v.DotMaxElongation; DotSizePercent = v.DotSizePercent;
        DotsFollowOutline = v.DotsFollowOutline;
        TraceOutlines = v.TraceOutlines;
        JoinTouchingEnds = v.JoinTouchingEnds;
        SnapEnds = v.SnapEndsDistance > 0;
        if (v.SnapEndsDistance > 0) SnapEndsDistance = v.SnapEndsDistance;
    }

    /// <summary>Typical drawn line width (px): from the distance to the paper along the centre lines.</summary>
    private static double? MeasureLineWidth(RasterResult r)
    {
        var radii = new List<float>();
        for (int i = 0; i < r.Skeleton.Length; i += 1)
            if (r.Skeleton[i] != 0) radii.Add(r.Distance[i]);
        if (radii.Count == 0) return null;
        radii.Sort();
        // A centre pixel n px from the paper sits in a line about 2n - 1 px wide.
        return Math.Max(1, 2 * radii[radii.Count / 2] - 1);
    }

    private void Reprocess()
    {
        if (_gray != null) _reprocess.OnNext(++_requestGen);
    }

    private void ResetDefaults()
    {
        // Output size is left alone; it depends on the image, not on the defaults.
        ApplySettings(new ExportSettings { Svg = new SvgOptions { WidthMm = WidthMm, StrokeWidthMm = new SvgOptions().StrokeWidthMm } });
    }

    private RasterOptions CurrentRasterOptions() => new()
    {
        AutoThreshold = AutoThreshold, Threshold = Threshold, Invert = Invert, BlurSigma = BlurSigma,
        FillHolesArea = FillHolesArea, MinSpeckArea = MinSpeckArea,
    };

    private VectorOptions CurrentVectorOptions() => new()
    {
        MinSpurLength = MinSpurLength, SpurWidthFactor = SpurWidthFactor, MergeJunctionFactor = MergeJunctionFactor,
        JoinAtJunctions = JoinAtJunctions, JoinMaxTurnDegrees = JoinMaxTurnDegrees, MinStrokeLength = MinStrokeLength,
        OptimizeOrder = OptimizeOrder, Smooth = Smooth, SmoothPasses = SmoothPasses,
        FitTolerance = FitTolerance, CornerAngle = CornerAngle, SimplifyTolerance = SimplifyTolerance,
        DotsAsCircles = DotsAsCircles, DotMaxElongation = DotMaxElongation, DotSizePercent = DotSizePercent,
        DotsFollowOutline = DotsFollowOutline,
        SnapEndsDistance = SnapEnds ? SnapEndsDistance : 0,
        TraceOutlines = TraceOutlines,
        JoinTouchingEnds = JoinTouchingEnds,
    };

    // ---------- Processing ----------

    private async Task ProcessAsync(int gen, CancellationToken ct)
    {
        var gray = _gray;
        if (gray == null) return;

        // Snapshot options on the UI thread.
        var snapshot = await Dispatcher.UIThread.InvokeAsync(() =>
        {
            if (gen != _requestGen) return default((RasterOptions, VectorOptions)?);
            IsBusy = true;
            Status = "Processing…";
            return (CurrentRasterOptions(), CurrentVectorOptions());
        });
        if (snapshot is not { } snap) return;
        var (ro, vo) = snap;

        try
        {
            var sw = Stopwatch.StartNew();
            var cachedRaster = _rasterKey == ro ? _raster : null;
            var (raster, paths, binBmp, skelBmp) = await Task.Run(() =>
            {
                var r = cachedRaster ?? Raster.Process(gray, ro, ct);
                ct.ThrowIfCancellationRequested();
                Bitmap? b = null, s = null;
                if (cachedRaster == null) (b, s) = OverlayBitmaps(r);
                var st = Vectorizer.Vectorize(r, vo, ct);
                return (r, st, b, s);
            }, ct);

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (ct.IsCancellationRequested || gen != _requestGen) { IsBusy = false; return; }
                if (cachedRaster == null)
                {
                    _raster = raster;
                    TypicalLineWidth = MeasureLineWidth(raster);
                    _rasterKey = ro;
                    BinaryBitmap = binBmp;
                    SkeletonBitmap = skelBmp;
                }
                // Re-tracing replaces the traced lines (and edits to them), so make it undoable.
                if (_resultVector != null)
                {
                    PushUndo("Change settings");
                    IsDirty = true; // a re-trace of an existing result is a change; the first trace of a new image isn't
                }
                // Lines the user added are carried over, unless the new trace now draws them itself.
                var kept = Paths.Where(p => p.UserAdded && p.Nodes.Count >= 2).Select(p => p.Clone()).ToList();
                int absorbed = kept.RemoveAll(k => PathCoverage.IsCoveredBy(k, paths, raster));
                _tracedFingerprint = BezierPath.Fingerprint(paths);
                paths.AddRange(kept);
                _retraceConfirmed = false;
                Paths = paths;
                ManualEdits = kept.Count;
                if (kept.Count > 0 || absorbed > 0)
                {
                    var parts = new List<string>();
                    if (kept.Count > 0) parts.Add($"kept {kept.Count} line{(kept.Count == 1 ? "" : "s")} you added");
                    if (absorbed > 0) parts.Add($"{absorbed} added line{(absorbed == 1 ? " is" : "s are")} now traced automatically");
                    _pendingNote = (_pendingNote != null ? _pendingNote + " · " : "") + string.Join(", ", parts);
                }
                _resultRaster = ro;
                _resultVector = vo;
                Suggester = new LineSuggester(raster, vo);
                _resultThreshold = raster.ThresholdUsed;
                string note = _pendingNote != null ? _pendingNote + " · " : "";
                _pendingNote = null;
                Status = note + $"{ImageWidth}×{ImageHeight}px · threshold {raster.ThresholdUsed} · {paths.Count} paths " +
                         $"({paths.Count(s => s.Closed)} closed) · {paths.Sum(s => s.Nodes.Count):N0} nodes · {sw.ElapsedMilliseconds} ms";
                IsBusy = false;
            });
        }
        catch (OperationCanceledException)
        {
            // A newer run superseded this one.
        }
        catch (Exception ex)
        {
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                Status = $"Processing failed: {ex.Message}";
                IsBusy = false;
            });
        }
    }

    /// <summary>After undo/redo to different ink settings, refresh the ink-mask/skeleton overlays to match.</summary>
    private async Task RefreshRasterOverlaysAsync(RasterOptions ro)
    {
        var gray = _gray;
        if (gray == null) return;
        try
        {
            var (r, b, s) = await Task.Run(() =>
            {
                var res = Raster.Process(gray, ro);
                var (bb, sb) = OverlayBitmaps(res);
                return (res, bb, sb);
            });
            if (_resultRaster != ro || _gray != gray) return; // user moved on
            _raster = r;
            _rasterKey = ro;
            BinaryBitmap = b;
            SkeletonBitmap = s;
            if (_resultVector != null) Suggester = new LineSuggester(r, _resultVector);
        }
        catch
        {
            // Overlays are cosmetic; ignore failures.
        }
    }

    private static (Bitmap binary, Bitmap skeleton) OverlayBitmaps(RasterResult r) =>
        (MaskToBitmap(r.Binary, r.Width, r.Height, 0xFF, 0x90, 0x30, 0x80),   // translucent blue ink
         MaskToBitmap(r.Skeleton, r.Width, r.Height, 0x20, 0x20, 0xE0, 0xFF)); // red skeleton

    /// <summary>Makes a BGRA bitmap where mask==1 pixels get the given colour and others are transparent.</summary>
    private static Bitmap MaskToBitmap(byte[] mask, int w, int h, byte b, byte g, byte r, byte a)
    {
        var wb = new WriteableBitmap(new PixelSize(w, h), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
        using var fb = wb.Lock();
        var row = new byte[w * 4];
        byte pb = (byte)(b * a / 255), pg = (byte)(g * a / 255), pr = (byte)(r * a / 255);
        for (int y = 0; y < h; y++)
        {
            Array.Clear(row);
            for (int x = 0; x < w; x++)
            {
                if (mask[y * w + x] == 0) continue;
                int o = x * 4;
                row[o] = pb; row[o + 1] = pg; row[o + 2] = pr; row[o + 3] = a;
            }
            Marshal.Copy(row, 0, fb.Address + y * fb.RowBytes, w * 4);
        }
        return wb;
    }

    public void Dispose()
    {
        _autoSave.Dispose();
        _pipeline.Dispose();
        _reprocess.Dispose();
    }
}
