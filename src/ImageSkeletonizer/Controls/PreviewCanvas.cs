using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using ImageSkeletonizer.Core;

namespace ImageSkeletonizer.Controls;

/// <summary>
/// Shows the source image, optional overlays and the cut paths, and lets the user edit the paths:
/// <list type="bullet">
/// <item>click a path to select it and show its nodes; click a node to show its handles</item>
/// <item>drag nodes and handles (Alt+drag a handle to break a smooth node into a corner)</item>
/// <item>double-click a path to insert a node; double-click a node to toggle smooth/corner</item>
/// <item>Ctrl+click to add a node after the selected end node, or to start a new path</item>
/// <item>drag empty space (or use the middle/right button) to pan, mouse wheel to zoom, double-click empty space to fit</item>
/// </list>
/// Every change is announced through <see cref="EditStarting"/> (before) and <see cref="EditCompleted"/> (after)
/// so the host can record undo history.
/// </summary>
public sealed class PreviewCanvas : Control
{
    public static readonly StyledProperty<Bitmap?> OriginalProperty = AvaloniaProperty.Register<PreviewCanvas, Bitmap?>(nameof(Original));
    public static readonly StyledProperty<Bitmap?> BinaryProperty = AvaloniaProperty.Register<PreviewCanvas, Bitmap?>(nameof(Binary));
    public static readonly StyledProperty<Bitmap?> SkeletonProperty = AvaloniaProperty.Register<PreviewCanvas, Bitmap?>(nameof(Skeleton));
    public static readonly StyledProperty<List<BezierPath>?> PathsProperty = AvaloniaProperty.Register<PreviewCanvas, List<BezierPath>?>(nameof(Paths));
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
        AffectsRender<PreviewCanvas>(OriginalProperty, BinaryProperty, SkeletonProperty, PathsProperty,
            ShowOriginalProperty, ShowBinaryProperty, ShowSkeletonProperty, ShowPathsProperty,
            ColorStrokesProperty, ShowEndpointsProperty);
        ClipToBoundsProperty.OverrideDefaultValue<PreviewCanvas>(true);
        FocusableProperty.OverrideDefaultValue<PreviewCanvas>(true);
    }

    public Bitmap? Original { get => GetValue(OriginalProperty); set => SetValue(OriginalProperty, value); }
    public Bitmap? Binary { get => GetValue(BinaryProperty); set => SetValue(BinaryProperty, value); }
    public Bitmap? Skeleton { get => GetValue(SkeletonProperty); set => SetValue(SkeletonProperty, value); }
    public List<BezierPath>? Paths { get => GetValue(PathsProperty); set => SetValue(PathsProperty, value); }
    public int ImageWidth { get => GetValue(ImageWidthProperty); set => SetValue(ImageWidthProperty, value); }
    public int ImageHeight { get => GetValue(ImageHeightProperty); set => SetValue(ImageHeightProperty, value); }
    public bool ShowOriginal { get => GetValue(ShowOriginalProperty); set => SetValue(ShowOriginalProperty, value); }
    public bool ShowBinary { get => GetValue(ShowBinaryProperty); set => SetValue(ShowBinaryProperty, value); }
    public bool ShowSkeleton { get => GetValue(ShowSkeletonProperty); set => SetValue(ShowSkeletonProperty, value); }
    public bool ShowPaths { get => GetValue(ShowPathsProperty); set => SetValue(ShowPathsProperty, value); }
    public bool ColorStrokes { get => GetValue(ColorStrokesProperty); set => SetValue(ColorStrokesProperty, value); }
    public bool ShowEndpoints { get => GetValue(ShowEndpointsProperty); set => SetValue(ShowEndpointsProperty, value); }

    /// <summary>Raised just before the paths are modified (argument: a short description for undo).</summary>
    public event EventHandler<string>? EditStarting;
    /// <summary>Raised after the paths were modified.</summary>
    public event EventHandler? EditCompleted;
    /// <summary>Raised when the selected path or node changes.</summary>
    public event EventHandler? SelectionChanged;

    // ------------------------------------------------------------------ view state

    // image pixel -> screen = p * _zoom + _offset
    private double _zoom = 1;
    private Vector _offset;
    private bool _fitted;

    // ------------------------------------------------------------------ selection / interaction state

    private BezierPath? _selPath;
    private int _selNode = -1;

    private enum HitKind { None, Handle, Node, Segment }

    private readonly record struct Hit(HitKind Kind, BezierPath? Path, int Node, bool OutHandle, int Segment, double T);

    private Hit _hover;

    private enum DragMode { None, Pan, Node, Handle }

    private DragMode _drag;
    private Point _dragStartScreen;
    private Vector _dragStartOffset;
    private Vec2 _dragLastImage;
    private bool _dragMoved;
    private bool _editStarted;
    private bool _pressOnEmpty;
    private bool _handleIsOut;
    private int _handleNode = -1;

    private const double HitRadiusPx = 8;
    private const double DragThresholdPx = 3;

    public BezierPath? SelectedPath => _selPath;
    public bool HasSelectedNode => _selPath != null && _selNode >= 0 && _selNode < _selPath.Nodes.Count;
    public NodeKind? SelectedNodeKind => HasSelectedNode ? _selPath!.Nodes[_selNode].Kind : null;

    // ------------------------------------------------------------------ geometry cache

    private sealed class CacheEntry
    {
        public required StreamGeometry Geometry;
        public required Rect Bounds; // conservative: includes control points
    }

    private readonly Dictionary<BezierPath, CacheEntry> _cache = new(ReferenceEqualityComparer.Instance);
    private static readonly IBrush[] Palette = BuildPalette();
    private static readonly IBrush SingleBrush = new SolidColorBrush(Color.FromRgb(20, 20, 20));
    private static readonly IBrush SelectBrush = new SolidColorBrush(Color.FromArgb(110, 255, 138, 31));
    private static readonly IBrush HoverBrush = new SolidColorBrush(Color.FromArgb(90, 64, 128, 255));
    private static readonly IBrush HandleBrush = new SolidColorBrush(Color.FromRgb(40, 90, 230));
    private static readonly IBrush NodeFill = Brushes.White;
    private static readonly IBrush NodeStroke = new SolidColorBrush(Color.FromRgb(30, 30, 30));
    private static readonly IBrush NodeSelected = new SolidColorBrush(Color.FromRgb(255, 138, 31));
    private static readonly IBrush StartBrush = new SolidColorBrush(Color.FromRgb(0, 170, 60));
    private static readonly IBrush EndBrush = new SolidColorBrush(Color.FromRgb(220, 30, 30));

    private static IBrush[] BuildPalette()
    {
        var rng = new Random(12345);
        return Enumerable.Range(0, 64).Select(_ => (IBrush)new SolidColorBrush(HsvColor.ToRgb(rng.NextDouble() * 360, 0.85, 0.72))).ToArray();
    }

    private CacheEntry Entry(BezierPath p)
    {
        if (_cache.TryGetValue(p, out var e)) return e;
        var geo = new StreamGeometry();
        double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
        void Grow(Vec2 v)
        {
            minX = Math.Min(minX, v.X); minY = Math.Min(minY, v.Y);
            maxX = Math.Max(maxX, v.X); maxY = Math.Max(maxY, v.Y);
        }
        using (var ctx = geo.Open())
        {
            if (p.Nodes.Count > 0)
            {
                ctx.BeginFigure(P(p.Nodes[0].Pos), false);
                Grow(p.Nodes[0].Pos);
                for (int i = 0; i < p.SegmentCount; i++)
                {
                    var (_, c1, c2, end) = p.Segment(i);
                    if (p.IsStraight(i)) ctx.LineTo(P(end));
                    else ctx.CubicBezierTo(P(c1), P(c2), P(end));
                    Grow(c1); Grow(c2); Grow(end);
                }
                ctx.EndFigure(false); // the closing segment is drawn explicitly above
            }
        }
        var bounds = minX <= maxX ? new Rect(minX, minY, maxX - minX, maxY - minY) : default;
        e = new CacheEntry { Geometry = geo, Bounds = bounds };
        _cache[p] = e;
        return e;
    }

    private void Invalidate(BezierPath p)
    {
        _cache.Remove(p);
        InvalidateVisual();
    }

    private static Point P(Vec2 v) => new(v.X, v.Y);

    // ------------------------------------------------------------------ property changes

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ImageWidthProperty || change.Property == ImageHeightProperty || change.Property == OriginalProperty)
        {
            _fitted = false;
            InvalidateVisual();
        }
        if (change.Property == PathsProperty)
        {
            _cache.Clear();
            _hover = default;
            // After undo/redo the list holds copies; keep the selection on the same index if it still exists.
            if (_selPath != null && change.OldValue is List<BezierPath> oldList && Paths is { } newList)
            {
                int idx = oldList.IndexOf(_selPath);
                if (idx >= 0 && idx < newList.Count)
                {
                    _selPath = newList[idx];
                    if (_selNode >= _selPath.Nodes.Count) _selNode = -1;
                }
                else ClearSelectionCore();
            }
            else ClearSelectionCore();
            SelectionChanged?.Invoke(this, EventArgs.Empty);
        }
        if (change.Property == ShowPathsProperty && !ShowPaths) ClearSelection();
    }

    // ------------------------------------------------------------------ view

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

    private Vec2 ToImage(Point screen) => new((screen.X - _offset.X) / _zoom, (screen.Y - _offset.Y) / _zoom);

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        var p = e.GetPosition(this);
        double factor = Math.Pow(1.15, e.Delta.Y);
        double newZoom = Math.Clamp(_zoom * factor, 0.02, 64);
        var img = (p - _offset) / _zoom;
        _zoom = newZoom;
        _offset = new Vector(p.X - img.X * _zoom, p.Y - img.Y * _zoom);
        InvalidateVisual();
        e.Handled = true;
    }

    // ------------------------------------------------------------------ hit testing

    private bool EditingEnabled => ShowPaths && Paths != null;

    /// <summary>Handles that are shown (and can be grabbed): the selected node's, and its neighbours' facing ones.</summary>
    private IEnumerable<(int node, bool outHandle)> VisibleHandles()
    {
        if (!HasSelectedNode) yield break;
        var p = _selPath!;
        int n = p.Nodes.Count;
        int i = _selNode;
        bool hasPrev = p.Closed || i > 0, hasNext = p.Closed || i < n - 1;
        if (hasPrev && p.Nodes[i].In != p.Nodes[i].Pos) yield return (i, false);
        if (hasNext && p.Nodes[i].Out != p.Nodes[i].Pos) yield return (i, true);
        if (hasPrev)
        {
            int j = (i - 1 + n) % n;
            if (j != i && p.Nodes[j].Out != p.Nodes[j].Pos) yield return (j, true);
        }
        if (hasNext)
        {
            int j = (i + 1) % n;
            if (j != i && p.Nodes[j].In != p.Nodes[j].Pos) yield return (j, false);
        }
    }

    private Hit HitTest(Vec2 p)
    {
        if (!EditingEnabled) return default;
        double tol = HitRadiusPx / _zoom;
        double tol2 = tol * tol;

        if (_selPath != null)
        {
            foreach (var (node, outHandle) in VisibleHandles())
            {
                var h = outHandle ? _selPath.Nodes[node].Out : _selPath.Nodes[node].In;
                if ((h - p).LengthSquared <= tol2) return new Hit(HitKind.Handle, _selPath, node, outHandle, -1, 0);
            }
            int best = -1;
            double bestD = tol2;
            for (int i = 0; i < _selPath.Nodes.Count; i++)
            {
                double d = (_selPath.Nodes[i].Pos - p).LengthSquared;
                if (d <= bestD) { bestD = d; best = i; }
            }
            if (best >= 0) return new Hit(HitKind.Node, _selPath, best, false, -1, 0);
        }

        // Segments of any path; prefer the selected one where paths overlap.
        Hit bestHit = default;
        double bestDist = tol;
        foreach (var path in Paths!)
        {
            if (path.SegmentCount == 0) continue;
            if (!Entry(path).Bounds.Inflate(tol).Contains(new Point(p.X, p.Y))) continue;
            var (seg, t, dist) = path.Nearest(p);
            if (path == _selPath) dist -= tol * 0.25;
            if (seg >= 0 && dist <= bestDist)
            {
                bestDist = dist;
                bestHit = new Hit(HitKind.Segment, path, -1, false, seg, t);
            }
        }
        return bestHit;
    }

    // ------------------------------------------------------------------ pointer

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        var pt = e.GetCurrentPoint(this);
        var screen = pt.Position;
        var img = ToImage(screen);
        _dragStartScreen = screen;
        _dragStartOffset = _offset;
        _dragLastImage = img;
        _dragMoved = false;
        _editStarted = false;
        _pressOnEmpty = false;

        // Middle / right button always pans.
        if (!pt.Properties.IsLeftButtonPressed)
        {
            BeginDrag(DragMode.Pan, e);
            return;
        }

        var hit = HitTest(img);
        bool ctrl = (e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0;

        if (ctrl && EditingEnabled && hit.Kind != HitKind.Handle && hit.Kind != HitKind.Node)
        {
            AddNodeAt(img);
            _editStarted = false; // AddNodeAt recorded its own undo step; a drag that follows is a separate "Move node"
            BeginDrag(DragMode.Node, e);
            return;
        }

        if (e.ClickCount == 2)
        {
            switch (hit.Kind)
            {
                case HitKind.Segment:
                    StartEdit("Add node");
                    int idx = hit.Path!.InsertNode(hit.Segment, hit.T);
                    Select(hit.Path, idx);
                    Invalidate(hit.Path);
                    EditCompleted?.Invoke(this, EventArgs.Empty);
                    e.Handled = true;
                    return;
                case HitKind.Node:
                    ToggleSelectedKind();
                    e.Handled = true;
                    return;
                case HitKind.None:
                    FitToView();
                    e.Handled = true;
                    return;
            }
        }

        switch (hit.Kind)
        {
            case HitKind.Handle:
                _handleIsOut = hit.OutHandle;
                _handleNode = hit.Node;
                BeginDrag(DragMode.Handle, e);
                break;
            case HitKind.Node:
                Select(hit.Path!, hit.Node);
                BeginDrag(DragMode.Node, e);
                break;
            case HitKind.Segment:
                if (hit.Path != _selPath) Select(hit.Path!, -1);
                BeginDrag(DragMode.Pan, e);
                break;
            default:
                _pressOnEmpty = true;
                BeginDrag(DragMode.Pan, e);
                break;
        }
    }

    private void BeginDrag(DragMode mode, PointerPressedEventArgs e)
    {
        _drag = mode;
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var screen = e.GetPosition(this);
        var img = ToImage(screen);

        if (_drag == DragMode.None)
        {
            UpdateHover(img);
            return;
        }

        if (!_dragMoved)
        {
            var d = screen - _dragStartScreen;
            if (Math.Abs(d.X) < DragThresholdPx && Math.Abs(d.Y) < DragThresholdPx) return;
            _dragMoved = true;
            if (_drag == DragMode.Pan) Cursor = new Cursor(StandardCursorType.SizeAll);
        }

        switch (_drag)
        {
            case DragMode.Pan:
                _offset = _dragStartOffset + (screen - _dragStartScreen);
                InvalidateVisual();
                break;

            case DragMode.Node when HasSelectedNode:
                if (!_editStarted) { StartEdit("Move node"); _editStarted = true; }
                _selPath!.Nodes[_selNode].MoveBy(img - _dragLastImage);
                _dragLastImage = img;
                Invalidate(_selPath);
                break;

            case DragMode.Handle when _selPath != null && _handleNode >= 0 && _handleNode < _selPath.Nodes.Count:
                if (!_editStarted) { StartEdit("Adjust curve"); _editStarted = true; }
                bool independent = (e.KeyModifiers & KeyModifiers.Alt) != 0;
                _selPath.MoveHandle(_handleNode, _handleIsOut, img, independent);
                Invalidate(_selPath);
                break;
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        var mode = _drag;
        _drag = DragMode.None;
        e.Pointer.Capture(null);
        Cursor = Cursor.Default;

        if (_editStarted)
        {
            EditCompleted?.Invoke(this, EventArgs.Empty);
            SelectionChanged?.Invoke(this, EventArgs.Empty); // node kind may have changed (Alt+drag)
        }
        else if (mode == DragMode.Pan && _pressOnEmpty && !_dragMoved) ClearSelection();
        _editStarted = false;
        _hover = default;
        UpdateHover(ToImage(e.GetPosition(this)));
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        if (_drag == DragMode.None && _hover.Kind != HitKind.None)
        {
            _hover = default;
            InvalidateVisual();
        }
    }

    private void UpdateHover(Vec2 img)
    {
        var hit = HitTest(img);
        if (hit == _hover) return;
        _hover = hit;
        Cursor = hit.Kind switch
        {
            HitKind.Handle or HitKind.Node => new Cursor(StandardCursorType.Hand),
            HitKind.Segment => new Cursor(StandardCursorType.Cross),
            _ => Cursor.Default,
        };
        InvalidateVisual();
    }

    // ------------------------------------------------------------------ selection

    private void Select(BezierPath path, int node)
    {
        if (_selPath != path) RemoveIfDegenerate(_selPath);
        _selPath = path;
        _selNode = node;
        InvalidateVisual();
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    public void ClearSelection()
    {
        if (_selPath == null) return;
        RemoveIfDegenerate(_selPath);
        ClearSelectionCore();
        InvalidateVisual();
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ClearSelectionCore()
    {
        _selPath = null;
        _selNode = -1;
    }

    /// <summary>A path started with Ctrl+click but left with a single node is dropped when deselected.</summary>
    private void RemoveIfDegenerate(BezierPath? p)
    {
        if (p != null && p.Nodes.Count < 2 && Paths != null && Paths.Remove(p)) _cache.Remove(p);
    }

    // ------------------------------------------------------------------ edit operations

    private void StartEdit(string description) => EditStarting?.Invoke(this, description);

    /// <summary>Ctrl+click: extend the selected open path from its selected end node, or start a new path.</summary>
    private void AddNodeAt(Vec2 img)
    {
        if (Paths == null) return;
        var p = _selPath;
        if (p != null && !p.Closed && HasSelectedNode && (_selNode == 0 || _selNode == p.Nodes.Count - 1))
        {
            StartEdit("Add node");
            var node = new BezierNode(img, NodeKind.Corner);
            if (_selNode == 0 && p.Nodes.Count > 1)
            {
                p.Nodes.Insert(0, node);
                Select(p, 0);
            }
            else
            {
                p.Nodes.Add(node);
                Select(p, p.Nodes.Count - 1);
            }
            Invalidate(p);
        }
        else
        {
            StartEdit("New path");
            RemoveIfDegenerate(_selPath);
            var np = new BezierPath(new List<BezierNode> { new(img, NodeKind.Corner) }, false);
            Paths.Add(np);
            Select(np, 0);
            Invalidate(np);
        }
        EditCompleted?.Invoke(this, EventArgs.Empty);
        _dragLastImage = img;
    }

    /// <summary>Deletes the selected node, or the whole selected path if <paramref name="wholePath"/> or no node is selected.</summary>
    public bool DeleteSelection(bool wholePath)
    {
        if (_selPath == null || Paths == null) return false;
        var p = _selPath;
        if (wholePath || !HasSelectedNode)
        {
            StartEdit("Delete path");
            Paths.Remove(p);
            ClearSelectionCore();
        }
        else
        {
            StartEdit("Delete node");
            int deleted = _selNode;
            bool keep = p.DeleteNode(deleted);
            if (!keep || p.Nodes.Count < 2)
            {
                Paths.Remove(p);
                ClearSelectionCore();
            }
            else
            {
                // Select a neighbour so repeated Delete keeps working along the path.
                _selNode = Math.Clamp(deleted - 1, 0, p.Nodes.Count - 1);
            }
        }
        _cache.Remove(p);
        InvalidateVisual();
        EditCompleted?.Invoke(this, EventArgs.Empty);
        SelectionChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public bool SetSelectedKind(NodeKind kind)
    {
        if (!HasSelectedNode) return false;
        var p = _selPath!;
        StartEdit(kind == NodeKind.Smooth ? "Make node smooth" : "Make node corner");
        p.SetKind(_selNode, kind);
        Invalidate(p);
        EditCompleted?.Invoke(this, EventArgs.Empty);
        SelectionChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public bool ToggleSelectedKind()
    {
        if (!HasSelectedNode) return false;
        return SetSelectedKind(_selPath!.Nodes[_selNode].Kind == NodeKind.Smooth ? NodeKind.Corner : NodeKind.Smooth);
    }

    // ------------------------------------------------------------------ rendering

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size)); // hit-testable background
        if (ImageWidth <= 0 || ImageHeight <= 0) return;
        if (!_fitted) ComputeFit(); // no InvalidateVisual during render

        var imageRect = new Rect(0, 0, ImageWidth, ImageHeight);
        double s = 1.0 / _zoom; // one screen pixel in image units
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

            if (!ShowPaths || Paths is not { } paths) return;

            // Highlights under the paths.
            if (_hover.Path != null && _hover.Path != _selPath && _hover.Path.SegmentCount > 0)
                context.DrawGeometry(null, new Pen(HoverBrush, 7 * s, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), Entry(_hover.Path).Geometry);
            if (_selPath != null && _selPath.SegmentCount > 0)
                context.DrawGeometry(null, new Pen(SelectBrush, 8 * s, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), Entry(_selPath).Geometry);

            for (int i = 0; i < paths.Count; i++)
            {
                var p = paths[i];
                if (p.SegmentCount == 0) continue;
                var brush = ColorStrokes ? Palette[i % Palette.Length] : SingleBrush;
                context.DrawGeometry(null, new Pen(brush, 1.8 * s, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), Entry(p).Geometry);
            }

            if (ShowEndpoints)
            {
                foreach (var p in paths)
                {
                    if (p.Nodes.Count == 0 || p == _selPath) continue;
                    context.DrawEllipse(null, new Pen(StartBrush, 1.5 * s), P(p.Start), 4.5 * s, 4.5 * s);
                    if (!p.Closed) context.DrawEllipse(EndBrush, null, P(p.End), 2.5 * s, 2.5 * s);
                }
            }

            if (_selPath != null) DrawEditOverlay(context, _selPath, s);
        }
    }

    private void DrawEditOverlay(DrawingContext ctx, BezierPath p, double s)
    {
        // Start marker so the cut direction stays visible while editing.
        if (p.Nodes.Count > 0) ctx.DrawEllipse(null, new Pen(StartBrush, 2 * s), P(p.Start), 9 * s, 9 * s);

        var handlePen = new Pen(HandleBrush, 1 * s);
        foreach (var (node, outHandle) in VisibleHandles())
        {
            var n = p.Nodes[node];
            var h = outHandle ? n.Out : n.In;
            ctx.DrawLine(handlePen, P(n.Pos), P(h));
            bool hot = _hover.Kind == HitKind.Handle && _hover.Node == node && _hover.OutHandle == outHandle;
            double hr = (hot ? 5 : 3.5) * s;
            ctx.DrawEllipse(HandleBrush, null, P(h), hr, hr);
        }

        var outline = new Pen(NodeStroke, 1.2 * s);
        for (int i = 0; i < p.Nodes.Count; i++)
        {
            var n = p.Nodes[i];
            bool selected = i == _selNode;
            bool hot = _hover.Kind == HitKind.Node && _hover.Path == p && _hover.Node == i;
            double r = (selected || hot ? 5.5 : 4.5) * s;
            var fill = selected ? NodeSelected : NodeFill;
            if (n.Kind == NodeKind.Smooth) ctx.DrawEllipse(fill, outline, P(n.Pos), r, r);
            else ctx.DrawRectangle(fill, outline, new Rect(n.Pos.X - r, n.Pos.Y - r, 2 * r, 2 * r));
        }
    }
}
