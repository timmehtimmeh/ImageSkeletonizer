using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using ImageSkeletonizer.Core;

namespace ImageSkeletonizer.Controls;

/// <summary>
/// Draws the source image, optional binary / skeleton overlays and the traced paths.
/// Mouse wheel zooms around the cursor, dragging pans, double-click fits to view.
/// </summary>
public sealed class PreviewCanvas : Control
{
    public static readonly StyledProperty<Bitmap?> OriginalProperty = AvaloniaProperty.Register<PreviewCanvas, Bitmap?>(nameof(Original));
    public static readonly StyledProperty<Bitmap?> BinaryProperty = AvaloniaProperty.Register<PreviewCanvas, Bitmap?>(nameof(Binary));
    public static readonly StyledProperty<Bitmap?> SkeletonProperty = AvaloniaProperty.Register<PreviewCanvas, Bitmap?>(nameof(Skeleton));
    public static readonly StyledProperty<IReadOnlyList<Stroke>?> StrokesProperty = AvaloniaProperty.Register<PreviewCanvas, IReadOnlyList<Stroke>?>(nameof(Strokes));
    public static readonly StyledProperty<int> ImageWidthProperty = AvaloniaProperty.Register<PreviewCanvas, int>(nameof(ImageWidth));
    public static readonly StyledProperty<int> ImageHeightProperty = AvaloniaProperty.Register<PreviewCanvas, int>(nameof(ImageHeight));
    public static readonly StyledProperty<bool> ShowOriginalProperty = AvaloniaProperty.Register<PreviewCanvas, bool>(nameof(ShowOriginal), true);
    public static readonly StyledProperty<bool> ShowBinaryProperty = AvaloniaProperty.Register<PreviewCanvas, bool>(nameof(ShowBinary));
    public static readonly StyledProperty<bool> ShowSkeletonProperty = AvaloniaProperty.Register<PreviewCanvas, bool>(nameof(ShowSkeleton));
    public static readonly StyledProperty<bool> ShowPathsProperty = AvaloniaProperty.Register<PreviewCanvas, bool>(nameof(ShowPaths), true);
    public static readonly StyledProperty<bool> ColorStrokesProperty = AvaloniaProperty.Register<PreviewCanvas, bool>(nameof(ColorStrokes), true);
    public static readonly StyledProperty<bool> ShowEndpointsProperty = AvaloniaProperty.Register<PreviewCanvas, bool>(nameof(ShowEndpoints), true);

    static PreviewCanvas()
    {
        AffectsRender<PreviewCanvas>(OriginalProperty, BinaryProperty, SkeletonProperty, StrokesProperty,
            ShowOriginalProperty, ShowBinaryProperty, ShowSkeletonProperty, ShowPathsProperty,
            ColorStrokesProperty, ShowEndpointsProperty);
        ClipToBoundsProperty.OverrideDefaultValue<PreviewCanvas>(true);
        FocusableProperty.OverrideDefaultValue<PreviewCanvas>(true);
    }

    public Bitmap? Original { get => GetValue(OriginalProperty); set => SetValue(OriginalProperty, value); }
    public Bitmap? Binary { get => GetValue(BinaryProperty); set => SetValue(BinaryProperty, value); }
    public Bitmap? Skeleton { get => GetValue(SkeletonProperty); set => SetValue(SkeletonProperty, value); }
    public IReadOnlyList<Stroke>? Strokes { get => GetValue(StrokesProperty); set => SetValue(StrokesProperty, value); }
    public int ImageWidth { get => GetValue(ImageWidthProperty); set => SetValue(ImageWidthProperty, value); }
    public int ImageHeight { get => GetValue(ImageHeightProperty); set => SetValue(ImageHeightProperty, value); }
    public bool ShowOriginal { get => GetValue(ShowOriginalProperty); set => SetValue(ShowOriginalProperty, value); }
    public bool ShowBinary { get => GetValue(ShowBinaryProperty); set => SetValue(ShowBinaryProperty, value); }
    public bool ShowSkeleton { get => GetValue(ShowSkeletonProperty); set => SetValue(ShowSkeletonProperty, value); }
    public bool ShowPaths { get => GetValue(ShowPathsProperty); set => SetValue(ShowPathsProperty, value); }
    public bool ColorStrokes { get => GetValue(ColorStrokesProperty); set => SetValue(ColorStrokesProperty, value); }
    public bool ShowEndpoints { get => GetValue(ShowEndpointsProperty); set => SetValue(ShowEndpointsProperty, value); }

    // View state: image pixel -> screen = p * _zoom + _offset
    private double _zoom = 1;
    private Vector _offset;
    private bool _fitted;
    private Point? _dragStart;
    private Vector _dragOffset;

    private List<(StreamGeometry geo, IPen pen, Point start, Point end, bool closed)>? _strokeCache;
    private IReadOnlyList<Stroke>? _cachedFor;
    private bool _cachedColor;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ImageWidthProperty || change.Property == ImageHeightProperty || change.Property == OriginalProperty)
        {
            _fitted = false;
            InvalidateVisual();
        }
    }

    public void FitToView()
    {
        if (ComputeFit()) InvalidateVisual();
    }

    private bool ComputeFit()
    {
        if (ImageWidth <= 0 || ImageHeight <= 0 || Bounds.Width <= 0) return false;
        const double margin = 16;
        double z = Math.Min((Bounds.Width - 2 * margin) / ImageWidth, (Bounds.Height - 2 * margin) / ImageHeight);
        _zoom = Math.Max(0.01, z);
        _offset = new Vector((Bounds.Width - ImageWidth * _zoom) / 2, (Bounds.Height - ImageHeight * _zoom) / 2);
        _fitted = true;
        return true;
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        if (!_fitted || e.PreviousSize.Width <= 0) FitToView();
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        var p = e.GetPosition(this);
        double factor = Math.Pow(1.15, e.Delta.Y);
        double newZoom = Math.Clamp(_zoom * factor, 0.02, 64);
        // Keep the image point under the cursor fixed.
        var img = (p - _offset) / _zoom;
        _zoom = newZoom;
        _offset = new Vector(p.X - img.X * _zoom, p.Y - img.Y * _zoom);
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (e.ClickCount == 2) { FitToView(); return; }
        _dragStart = e.GetPosition(this);
        _dragOffset = _offset;
        e.Pointer.Capture(this);
        Cursor = new Cursor(StandardCursorType.SizeAll);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_dragStart is { } start)
        {
            _offset = _dragOffset + (e.GetPosition(this) - start);
            InvalidateVisual();
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        _dragStart = null;
        e.Pointer.Capture(null);
        Cursor = Cursor.Default;
    }

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size)); // hit-testable background
        if (ImageWidth <= 0 || ImageHeight <= 0) return;
        if (!_fitted) ComputeFit(); // no InvalidateVisual during render

        var imageRect = new Rect(0, 0, ImageWidth, ImageHeight);
        using (context.PushTransform(Matrix.CreateScale(_zoom, _zoom) * Matrix.CreateTranslation(_offset.X, _offset.Y)))
        {
            context.FillRectangle(Brushes.White, imageRect);
            using (context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = _zoom >= 1 ? BitmapInterpolationMode.None : BitmapInterpolationMode.MediumQuality }))
            {
                if (ShowOriginal && Original != null)
                {
                    using (context.PushOpacity(ShowPaths ? 0.35 : 1.0))
                        context.DrawImage(Original, new Rect(Original.Size), imageRect);
                }
                if (ShowBinary && Binary != null) context.DrawImage(Binary, new Rect(Binary.Size), imageRect);
                if (ShowSkeleton && Skeleton != null) context.DrawImage(Skeleton, new Rect(Skeleton.Size), imageRect);
            }

            if (ShowPaths && Strokes is { Count: > 0 } strokes)
            {
                EnsureStrokeCache(strokes);
                double scale = 1.0 / _zoom; // keep line widths constant on screen
                {
                    foreach (var (geo, pen, _, _, _) in _strokeCache!)
                    {
                        var p = new Pen(pen.Brush, 1.8 * scale, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
                        context.DrawGeometry(null, p, geo);
                    }
                    if (ShowEndpoints)
                    {
                        var startBrush = new SolidColorBrush(Color.FromRgb(0, 170, 60));
                        var endBrush = new SolidColorBrush(Color.FromRgb(220, 30, 30));
                        foreach (var (_, _, s, en, closed) in _strokeCache!)
                        {
                            context.DrawEllipse(null, new Pen(startBrush, 1.5 * scale), s, 4.5 * scale, 4.5 * scale);
                            if (!closed) context.DrawEllipse(endBrush, null, en, 2.5 * scale, 2.5 * scale);
                        }
                    }
                }
            }
        }
    }

    private void EnsureStrokeCache(IReadOnlyList<Stroke> strokes)
    {
        if (ReferenceEquals(_cachedFor, strokes) && _cachedColor == ColorStrokes && _strokeCache != null) return;
        _cachedFor = strokes;
        _cachedColor = ColorStrokes;
        _strokeCache = new List<(StreamGeometry, IPen, Point, Point, bool)>(strokes.Count);
        var rng = new Random(12345);
        IBrush single = new SolidColorBrush(Color.FromRgb(20, 20, 20));
        foreach (var s in strokes)
        {
            if (s.Points.Count < 2) continue;
            var geo = new StreamGeometry();
            using (var ctx = geo.Open())
            {
                ctx.BeginFigure(new Point(s.Points[0].X, s.Points[0].Y), false);
                for (int i = 1; i < s.Points.Count; i++) ctx.LineTo(new Point(s.Points[i].X, s.Points[i].Y));
                ctx.EndFigure(s.Closed);
            }
            IBrush brush = ColorStrokes ? new SolidColorBrush(HsvColor.ToRgb(rng.NextDouble() * 360, 0.85, 0.75)) : single;
            _strokeCache.Add((geo, new Pen(brush), new Point(s.Points[0].X, s.Points[0].Y),
                new Point(s.Points[^1].X, s.Points[^1].Y), s.Closed));
        }
    }
}
