using System.Diagnostics;
using System.Reactive;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using ImageSkeletonizer.Core;
using ReactiveUI;

namespace ImageSkeletonizer.ViewModels;

public sealed class MainWindowViewModel : ReactiveObject, IDisposable
{
    private readonly Subject<Unit> _reprocess = new();
    private readonly IDisposable _pipeline;

    private GrayImage? _gray;
    private RasterResult? _raster;
    private RasterOptions? _rasterKey;

    // Options that produced the strokes currently shown (used for the SVG metadata).
    private RasterOptions? _resultRaster;
    private VectorOptions? _resultVector;
    private int? _resultThreshold;

    // Set when settings were loaded from an SVG before any image: keep its output width for the next image.
    private bool _keepWidthOnNextImage;

    // One-off note shown in front of the next processing status (e.g. "Settings from x.svg applied").
    private string? _pendingNote;

    public MainWindowViewModel()
    {
        _pipeline = _reprocess
            .Throttle(TimeSpan.FromMilliseconds(180))
            .Select(_ => Observable.FromAsync(ProcessAsync))
            .Switch()
            .Subscribe();

        ResetDefaultsCommand = ReactiveCommand.Create(ResetDefaults);

        // Any option change triggers a (debounced) re-run.
        Changed.Where(e => e.PropertyName is { } n && OptionNames.Contains(n))
               .Subscribe(_ => Reprocess());
    }

    private static readonly HashSet<string> OptionNames = new()
    {
        nameof(AutoThreshold), nameof(Threshold), nameof(Invert), nameof(BlurSigma), nameof(FillHolesArea),
        nameof(MinSpeckArea), nameof(MinSpurLength), nameof(SpurWidthFactor), nameof(MergeJunctionFactor),
        nameof(JoinAtJunctions), nameof(JoinMaxTurnDegrees), nameof(Smooth), nameof(SmoothPasses),
        nameof(SimplifyTolerance), nameof(CurveRounds), nameof(OptimizeOrder), nameof(MinStrokeLength),
    };

    public ReactiveCommand<Unit, Unit> ResetDefaultsCommand { get; }

    // ---------- Image / results ----------

    private string? _filePath;
    public string? FilePath { get => _filePath; private set => this.RaiseAndSetIfChanged(ref _filePath, value); }

    private Bitmap? _originalBitmap;
    public Bitmap? OriginalBitmap { get => _originalBitmap; private set => this.RaiseAndSetIfChanged(ref _originalBitmap, value); }

    private Bitmap? _binaryBitmap;
    public Bitmap? BinaryBitmap { get => _binaryBitmap; private set => this.RaiseAndSetIfChanged(ref _binaryBitmap, value); }

    private Bitmap? _skeletonBitmap;
    public Bitmap? SkeletonBitmap { get => _skeletonBitmap; private set => this.RaiseAndSetIfChanged(ref _skeletonBitmap, value); }

    private IReadOnlyList<Stroke> _strokes = Array.Empty<Stroke>();
    public IReadOnlyList<Stroke> Strokes { get => _strokes; private set => this.RaiseAndSetIfChanged(ref _strokes, value); }

    private int _imageWidth, _imageHeight;
    public int ImageWidth { get => _imageWidth; private set => this.RaiseAndSetIfChanged(ref _imageWidth, value); }
    public int ImageHeight { get => _imageHeight; private set => this.RaiseAndSetIfChanged(ref _imageHeight, value); }

    private bool _hasImage;
    public bool HasImage { get => _hasImage; private set => this.RaiseAndSetIfChanged(ref _hasImage, value); }

    private bool _isBusy;
    public bool IsBusy { get => _isBusy; private set => this.RaiseAndSetIfChanged(ref _isBusy, value); }

    private string _status = "Drop a PNG or JPG drawing here, or click Open.";
    public string Status { get => _status; private set => this.RaiseAndSetIfChanged(ref _status, value); }

    // ---------- Threshold / clean-up ----------

    private bool _autoThreshold = true;
    public bool AutoThreshold { get => _autoThreshold; set => this.RaiseAndSetIfChanged(ref _autoThreshold, value); }

    private int _threshold = 128;
    public int Threshold { get => _threshold; set => this.RaiseAndSetIfChanged(ref _threshold, value); }

    private bool _invert;
    public bool Invert { get => _invert; set => this.RaiseAndSetIfChanged(ref _invert, value); }

    private double _blurSigma;
    public double BlurSigma { get => _blurSigma; set => this.RaiseAndSetIfChanged(ref _blurSigma, value); }

    private int _fillHolesArea = 64;
    public int FillHolesArea { get => _fillHolesArea; set => this.RaiseAndSetIfChanged(ref _fillHolesArea, value); }

    private int _minSpeckArea = 12;
    public int MinSpeckArea { get => _minSpeckArea; set => this.RaiseAndSetIfChanged(ref _minSpeckArea, value); }

    // ---------- Tracing ----------

    private double _minSpurLength = 8;
    public double MinSpurLength { get => _minSpurLength; set => this.RaiseAndSetIfChanged(ref _minSpurLength, value); }

    private double _spurWidthFactor = 2.0;
    public double SpurWidthFactor { get => _spurWidthFactor; set => this.RaiseAndSetIfChanged(ref _spurWidthFactor, value); }

    private double _mergeJunctionFactor = 2.0;
    public double MergeJunctionFactor { get => _mergeJunctionFactor; set => this.RaiseAndSetIfChanged(ref _mergeJunctionFactor, value); }

    private bool _joinAtJunctions = true;
    public bool JoinAtJunctions { get => _joinAtJunctions; set => this.RaiseAndSetIfChanged(ref _joinAtJunctions, value); }

    private double _joinMaxTurnDegrees = 45;
    public double JoinMaxTurnDegrees { get => _joinMaxTurnDegrees; set => this.RaiseAndSetIfChanged(ref _joinMaxTurnDegrees, value); }

    private double _minStrokeLength = 6;
    public double MinStrokeLength { get => _minStrokeLength; set => this.RaiseAndSetIfChanged(ref _minStrokeLength, value); }

    private bool _optimizeOrder = true;
    public bool OptimizeOrder { get => _optimizeOrder; set => this.RaiseAndSetIfChanged(ref _optimizeOrder, value); }

    // ---------- Smoothing ----------

    private bool _smooth = true;
    public bool Smooth { get => _smooth; set => this.RaiseAndSetIfChanged(ref _smooth, value); }

    private int _smoothPasses = 6;
    public int SmoothPasses { get => _smoothPasses; set => this.RaiseAndSetIfChanged(ref _smoothPasses, value); }

    private double _simplifyTolerance = 0.6;
    public double SimplifyTolerance { get => _simplifyTolerance; set => this.RaiseAndSetIfChanged(ref _simplifyTolerance, value); }

    private int _curveRounds = 2;
    public int CurveRounds { get => _curveRounds; set => this.RaiseAndSetIfChanged(ref _curveRounds, value); }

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
            var gray = await Task.Run(() => GrayImage.Load(path));
            Bitmap original;
            await using (var fs = File.OpenRead(path)) original = new Bitmap(fs);

            _gray = gray;
            _raster = null;
            _rasterKey = null;
            FilePath = path;
            OriginalBitmap = original;
            BinaryBitmap = null;
            SkeletonBitmap = null;
            Strokes = Array.Empty<Stroke>();
            _resultRaster = null;
            _resultVector = null;
            _resultThreshold = null;
            ImageWidth = gray.Width;
            ImageHeight = gray.Height;
            // Default physical size: the image at 96 dpi, capped to fit the H2D bed,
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

    public string BuildSvg() => SvgWriter.Write(Strokes, ImageWidth, ImageHeight, new ExportSettings
    {
        Raster = _resultRaster ?? CurrentRasterOptions(),
        Vector = _resultVector ?? CurrentVectorOptions(),
        Svg = new SvgOptions { WidthMm = WidthMm, StrokeWidthMm = StrokeWidthMm },
        SourceFile = FilePath is null ? null : Path.GetFileName(FilePath),
        ThresholdUsed = _resultThreshold,
        AppVersion = SvgMetadata.EngineVersion,
        Created = DateTimeOffset.Now,
    });

    public string SuggestedSvgName => FilePath is null ? "drawing.svg" : Path.GetFileNameWithoutExtension(FilePath) + ".svg";

    public void ReportSaved(string where) => Status = $"Saved {Strokes.Count} paths to {where}";

    public void ReportError(string message) => Status = message;

    public static bool IsSvg(string path) => Path.GetExtension(path).Equals(".svg", StringComparison.OrdinalIgnoreCase);

    /// <summary>Opens an image, or for an .svg loads only its saved settings.</summary>
    public Task OpenPathAsync(string path) => IsSvg(path) ? LoadSettingsFromSvgAsync(path) : LoadImageAsync(path);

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
                _pendingNote = $"Settings from {name}{origin} applied";
                ApplySettings(settings);
                Reprocess(); // in case every value was already identical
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

    private void ApplySettings(ExportSettings s)
    {
        var r = s.Raster;
        var v = s.Vector;
        AutoThreshold = r.AutoThreshold; Threshold = r.Threshold; Invert = r.Invert; BlurSigma = r.BlurSigma;
        FillHolesArea = r.FillHolesArea; MinSpeckArea = r.MinSpeckArea;
        MinSpurLength = v.MinSpurLength; SpurWidthFactor = v.SpurWidthFactor; MergeJunctionFactor = v.MergeJunctionFactor;
        JoinAtJunctions = v.JoinAtJunctions; JoinMaxTurnDegrees = v.JoinMaxTurnDegrees; MinStrokeLength = v.MinStrokeLength;
        OptimizeOrder = v.OptimizeOrder; Smooth = v.Smooth; SmoothPasses = v.SmoothPasses;
        SimplifyTolerance = v.SimplifyTolerance; CurveRounds = v.CurveRounds;
        WidthMm = s.Svg.WidthMm;
        StrokeWidthMm = s.Svg.StrokeWidthMm;
    }

    private void Reprocess()
    {
        if (_gray != null) _reprocess.OnNext(Unit.Default);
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
        SimplifyTolerance = SimplifyTolerance, CurveRounds = CurveRounds,
    };

    private async Task ProcessAsync(CancellationToken ct)
    {
        var gray = _gray;
        if (gray == null) return;

        // Snapshot options on the UI thread.
        var (ro, vo) = await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() =>
        {
            IsBusy = true;
            Status = "Processing…";
            return (CurrentRasterOptions(), CurrentVectorOptions());
        });

        try
        {
            var sw = Stopwatch.StartNew();
            var cachedRaster = _rasterKey == ro ? _raster : null;
            var (raster, strokes, binBmp, skelBmp) = await Task.Run(() =>
            {
                var r = cachedRaster ?? Raster.Process(gray, ro, ct);
                ct.ThrowIfCancellationRequested();
                Bitmap? b = null, s = null;
                if (cachedRaster == null)
                {
                    b = MaskToBitmap(r.Binary, r.Width, r.Height, 0xFF, 0x90, 0x30, 0x80); // translucent blue ink
                    s = MaskToBitmap(r.Skeleton, r.Width, r.Height, 0x20, 0x20, 0xE0, 0xFF); // red skeleton
                }
                var st = Vectorizer.Vectorize(r, vo, ct);
                return (r, st, b, s);
            }, ct);

            await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (ct.IsCancellationRequested) return;
                if (cachedRaster == null)
                {
                    _raster = raster;
                    _rasterKey = ro;
                    BinaryBitmap = binBmp;
                    SkeletonBitmap = skelBmp;
                }
                Strokes = strokes;
                _resultRaster = ro;
                _resultVector = vo;
                _resultThreshold = raster.ThresholdUsed;
                int closed = strokes.Count(s => s.Closed);
                int points = strokes.Sum(s => s.Points.Count);
                string note = _pendingNote != null ? _pendingNote + " · " : "";
                _pendingNote = null;
                Status = note + $"{ImageWidth}×{ImageHeight}px · threshold {raster.ThresholdUsed} · {strokes.Count} paths " +
                         $"({closed} closed) · {points:N0} points · {sw.ElapsedMilliseconds} ms";
                IsBusy = false;
            });
        }
        catch (OperationCanceledException)
        {
            // A newer run superseded this one.
        }
        catch (Exception ex)
        {
            await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() =>
            {
                Status = $"Processing failed: {ex.Message}";
                IsBusy = false;
            });
        }
    }

    /// <summary>Makes a BGRA bitmap where mask==1 pixels get the given colour and others are transparent.</summary>
    private static Bitmap MaskToBitmap(byte[] mask, int w, int h, byte b, byte g, byte r, byte a)
    {
        var wb = new WriteableBitmap(new PixelSize(w, h), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
        using var fb = wb.Lock();
        var row = new byte[w * 4];
        // Premultiply.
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
        _pipeline.Dispose();
        _reprocess.Dispose();
    }
}
