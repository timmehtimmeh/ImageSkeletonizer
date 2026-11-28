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
    public static readonly StyledProperty<bool> DrawModeProperty = AvaloniaProperty.Register<PreviewCanvas, bool>(nameof(DrawMode));
    public static readonly StyledProperty<LineSuggester?> SuggesterProperty = AvaloniaProperty.Register<PreviewCanvas, LineSuggester?>(nameof(Suggester));
    public static readonly StyledProperty<bool> ShowSuggestionsProperty = AvaloniaProperty.Register<PreviewCanvas, bool>(nameof(ShowSuggestions), true);

    static PreviewCanvas()
    {
        AffectsRender<PreviewCanvas>(OriginalProperty, BinaryProperty, SkeletonProperty, PathsProperty,
            ShowOriginalProperty, ShowBinaryProperty, ShowSkeletonProperty, ShowPathsProperty,
            ColorStrokesProperty, ShowEndpointsProperty, DrawModeProperty);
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

    /// <summary>
    /// Draw tool: drag to draw a freehand line, or click to place points (double-click, Enter or right-click
    /// finishes). Starting or ending on the free end of a line continues it; ending on the first point closes the shape.
    /// </summary>
    public bool DrawMode { get => GetValue(DrawModeProperty); set => SetValue(DrawModeProperty, value); }

    /// <summary>Source of suggested lines for parts of the drawing that have no path yet.</summary>
    public LineSuggester? Suggester { get => GetValue(SuggesterProperty); set => SetValue(SuggesterProperty, value); }

    /// <summary>Show a suggested line when the cursor is near an untraced part of the drawing; a click adds it.</summary>
    public bool ShowSuggestions { get => GetValue(ShowSuggestionsProperty); set => SetValue(ShowSuggestionsProperty, value); }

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

    private enum DragMode { None, Pan, Node, Handle, Draw }

    private DragMode _drag;
    private Point _dragStartScreen;
    private Vector _dragStartOffset;
    private Vec2 _dragLastImage;
    private bool _dragMoved;
    private bool _editStarted;
    private bool _pressOnEmpty;
    private bool _handleIsOut;
    private int _handleNode = -1;

    // ---- draw tool draft: anchors joined by straight segments or by freehand runs ----
    private readonly List<Vec2> _anchors = new();
    private readonly List<List<Vec2>?> _runs = new(); // _runs[i]: freehand samples between anchors i and i+1 (null = straight)
    private List<Vec2>? _currentRun;
    private bool _draftStartedThisPress;
    private (BezierPath Path, bool AtStart)? _extendTarget;
    private Vec2 _cursorImage;
    private Snap _hoverSnap;

    /// <param name="Segment">When snapping onto the middle of a line: the segment and parameter there (else -1).</param>
    private readonly record struct Snap(Vec2 Pos, BezierPath? Path, bool AtStart, bool IsDraftStart, int Segment = -1, double T = 0)
    {
        /// <summary>On the free end of an open line (the lines will be merged).</summary>
        public bool IsEndpoint => Path != null && Segment < 0;
        /// <summary>On the middle of a line (attach, or split &amp; continue with Shift).</summary>
        public bool IsOnLine => Path != null && Segment >= 0;
        public bool Any => Path != null || IsDraftStart;
    }

    /// <summary>The line being drawn started on the middle of this line (Split = Shift was held).</summary>
    private (BezierPath Path, Vec2 Pos, bool Split)? _startAttach;

    public bool HasDraft => _anchors.Count > 0;

    // ---- suggested line under the cursor ----
    private BezierPath? _suggestion;
    private BezierPath? _pendingSuggestion;
    private Point _cursorScreen;

    private const double HitRadiusPx = 8;
    private const double DragThresholdPx = 3;

    public BezierPath? SelectedPath => _selPath;
    public bool HasSelectedNode => _selPath != null && _selNode >= 0 && _selNode < _selPath.Nodes.Count;
    public NodeKind? SelectedNodeKind => HasSelectedNode ? _selPath!.Nodes[_selNode].Kind : null;
    public bool SelectedNodeIsEnd => HasSelectedNode && !_selPath!.Closed && (_selNode == 0 || _selNode == _selPath.Nodes.Count - 1);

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
        if (change.Property == PathsProperty)
        {
            CancelDraft();
            _hoverSnap = default;
            Suggester?.Invalidate();
            _suggestion = null;
        }
        if (change.Property == SuggesterProperty || (change.Property == ShowSuggestionsProperty && !ShowSuggestions))
        {
            _suggestion = null;
            InvalidateVisual();
        }
        if (change.Property == DrawModeProperty)
        {
            if (!DrawMode) FinishDraft();
            else ClearSelection();
            _hover = default;
            _hoverSnap = default;
            Cursor = DrawMode ? new Cursor(StandardCursorType.Cross) : Cursor.Default;
        }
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

    private bool EditingEnabled => ShowPaths && Paths != null && !DrawMode;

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

        // Middle / right button always pans (a right click without dragging also finishes a drawn line).
        if (!pt.Properties.IsLeftButtonPressed)
        {
            BeginDrag(DragMode.Pan, e);
            return;
        }

        if (DrawMode)
        {
            DrawPress(e, img);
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
                    RaiseEditCompleted();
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
                _pendingSuggestion = _suggestion; // a click (not a drag) here adds the suggested line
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
        _cursorScreen = screen;
        _shiftHeld = (e.KeyModifiers & KeyModifiers.Shift) != 0;

        if (_drag == DragMode.None)
        {
            _cursorScreen = screen;
            if (DrawMode)
            {
                _cursorImage = img;
                _hoverSnap = FindSnap(img);
                UpdateSuggestion(img);
                InvalidateVisual();
            }
            else
            {
                UpdateHover(img);
                UpdateSuggestion(img);
            }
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

            case DragMode.Draw when _currentRun != null:
                var last = _currentRun.Count > 0 ? _currentRun[^1] : _anchors[^1];
                if ((img - last).Length >= 0.75 / _zoom) _currentRun.Add(img);
                _cursorImage = img;
                _hoverSnap = FindSnap(img);
                InvalidateVisual();
                break;

            case DragMode.Node when HasSelectedNode:
                if (!_editStarted) { StartEdit("Move node"); _editStarted = true; }
                _selPath!.Nodes[_selNode].MoveBy(img - _dragLastImage);
                _dragLastImage = img;
                _nodeSnap = FindNodeSnap();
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
        Cursor = DrawMode ? new Cursor(StandardCursorType.Cross) : Cursor.Default;

        if (mode == DragMode.Draw)
        {
            DrawRelease(ToImage(e.GetPosition(this)));
            return;
        }
        if (DrawMode)
        {
            if (mode == DragMode.Pan && !_dragMoved && e.InitialPressMouseButton == MouseButton.Right) FinishDraft();
            return;
        }

        if (_editStarted)
        {
            if (mode == DragMode.Node) ApplyNodeSnap((e.KeyModifiers & KeyModifiers.Shift) != 0);
            _nodeSnap = default;
            RaiseEditCompleted();
            SelectionChanged?.Invoke(this, EventArgs.Empty); // node kind may have changed (Alt+drag)
        }
        else if (mode == DragMode.Pan && _pressOnEmpty && !_dragMoved)
        {
            if (_pendingSuggestion != null) AcceptSuggestion(_pendingSuggestion);
            else ClearSelection();
        }
        _pendingSuggestion = null;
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
            var np = new BezierPath(new List<BezierNode> { new(img, NodeKind.Corner) }, false) { UserAdded = true };
            Paths.Add(np);
            Select(np, 0);
            Invalidate(np);
        }
        RaiseEditCompleted();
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
        RaiseEditCompleted();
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
        RaiseEditCompleted();
        SelectionChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public bool ToggleSelectedKind()
    {
        if (!HasSelectedNode) return false;
        return SetSelectedKind(_selPath!.Nodes[_selNode].Kind == NodeKind.Smooth ? NodeKind.Corner : NodeKind.Smooth);
    }

    // ------------------------------------------------------------------ suggestions

    private void RaiseEditCompleted()
    {
        Suggester?.Invalidate();
        _suggestion = null;
        EditCompleted?.Invoke(this, EventArgs.Empty);
    }

    private void UpdateSuggestion(Vec2 img)
    {
        BezierPath? next = null;
        bool allowed = ShowSuggestions && ShowPaths && Suggester != null && Paths != null && _drag == DragMode.None && !HasDraft
                       && (DrawMode ? !_hoverSnap.Any : _hover.Kind == HitKind.None);
        if (allowed)
        {
            double reach = Math.Max(1.5, 10 / _zoom); // ~10 screen pixels
            next = Suggester!.SuggestAt(Paths!, img, reach);
        }
        bool changed = (next == null) != (_suggestion == null) ||
                       (next != null && (next.Nodes.Count != _suggestion!.Nodes.Count || next.Start != _suggestion.Start || next.End != _suggestion.End));
        _suggestion = next;
        if (!DrawMode) Cursor = next != null ? new Cursor(StandardCursorType.Hand) : _hover.Kind == HitKind.None ? Cursor.Default : Cursor;
        if (changed || next != null) InvalidateVisual();
    }

    private void AcceptSuggestion(BezierPath path)
    {
        if (Paths == null) return;
        StartEdit("Add suggested line");
        path.UserAdded = true;
        Paths.Add(path);
        _selPath = path;
        _selNode = -1;
        InvalidateVisual();
        RaiseEditCompleted();
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    // ------------------------------------------------------------------ snapping loose ends

    private List<EndSnap>? _snapPreview;

    /// <summary>Shows which loose ends <see cref="SnapEnds"/> would move, and where to. Returns how many.</summary>
    public IReadOnlyList<EndSnap> ShowSnapPreview(double distance)
    {
        _snapPreview = Paths == null ? new List<EndSnap>() : EndSnapper.Find(Paths, distance);
        InvalidateVisual();
        return _snapPreview;
    }

    public void ClearSnapPreview()
    {
        if (_snapPreview == null) return;
        _snapPreview = null;
        InvalidateVisual();
    }

    /// <summary>
    /// Moves loose ends within <paramref name="distance"/> onto the nearest line (one undo step). Returns the number of
    /// ends moved and of doubled-up bits removed.
    /// </summary>
    public (int Moved, int Removed, int Combined) SnapEnds(double distance)
    {
        if (Paths == null) return (0, 0, 0);
        var plan = EndSnapper.Find(Paths, distance);
        int planned = plan.Count(m => m.Kind is not (EndSnapKind.Removed or EndSnapKind.Combine));
        if (plan.Count == 0) return (0, 0, 0);
        StartEdit(planned == 0 ? "Combine lines" : planned == 1 ? "Snap 1 line end" : $"Snap {planned} line ends");
        var done = EndSnapper.Apply(Paths, distance);
        _selPath = null;
        _selNode = -1;
        _hover = default;
        _cache.Clear();
        _snapPreview = null;
        InvalidateVisual();
        RaiseEditCompleted();
        SelectionChanged?.Invoke(this, EventArgs.Empty);
        return (done.Count(m => m.Kind is not (EndSnapKind.Removed or EndSnapKind.Combine)), done.Count(m => m.Kind == EndSnapKind.Removed),
            done.Count(m => m.Kind == EndSnapKind.Combine));
    }

    // ------------------------------------------------------------------ joining lines that meet at their ends

    private List<EndJoin>? _joinPreview;
    private bool _joinPreviewForSelection;

    /// <summary>The ends Join at ends works on: the selected end node, or both ends of the selected line; null = all.</summary>
    private BezierNode[]? JoinScope()
    {
        if (_selPath == null || _selPath.Closed || _selPath.Nodes.Count < 2) return null;
        var p = _selPath;
        return _selNode == 0 || _selNode == p.Nodes.Count - 1 ? new[] { p.Nodes[_selNode] } : new[] { p.Nodes[0], p.Nodes[^1] };
    }

    /// <summary>Shows which lines Join at ends would make one cut, and where. Returns the planned joins.</summary>
    public IReadOnlyList<EndJoin> ShowJoinPreview()
    {
        var scope = JoinScope();
        _joinPreviewForSelection = scope != null;
        _joinPreview = Paths == null ? new List<EndJoin>() : EndSnapper.FindJoins(Paths, scope);
        InvalidateVisual();
        return _joinPreview;
    }

    public void ClearJoinPreview()
    {
        if (_joinPreview == null) return;
        _joinPreview = null;
        InvalidateVisual();
    }

    /// <summary>
    /// Where line ends meet, joins lines into single cuts, each with the line that continues it most smoothly: for the
    /// selected end node, the selected line's two ends, or (nothing selected) the whole drawing. One undo step.
    /// </summary>
    public int JoinSelectionAtEnds()
    {
        if (Paths == null) return 0;
        var scope = JoinScope();
        if (EndSnapper.FindJoins(Paths, scope).Count == 0) return 0;
        StartEdit(scope == null ? "Join lines at their ends" : "Join at ends");
        var joins = scope == null ? EndSnapper.JoinAllAtEnds(Paths) : EndSnapper.JoinEndsOf(Paths, scope);
        if (scope != null)
            _selPath = Paths.FirstOrDefault(x => scope.Any(e => x.Nodes.Contains(e)))
                       ?? Paths.FirstOrDefault(x => joins.Count > 0 && x.Nodes.Any(n => Vec2.Distance(n.Pos, joins[0].At) < 0.3));
        else _selPath = null;
        _selNode = -1;
        _hover = default;
        _cache.Clear();
        _joinPreview = null;
        InvalidateVisual();
        RaiseEditCompleted();
        SelectionChanged?.Invoke(this, EventArgs.Empty);
        return joins.Count;
    }

    /// <summary>Whether the selection is a line (the button then joins only that line).</summary>
    public bool JoinWorksOnSelection => JoinScope() != null;

    private void DrawJoinPreview(DrawingContext ctx, double s)
    {
        if (_joinPreview == null) return;
        var glow = new Pen(new SolidColorBrush(Color.FromArgb(110, 0, 170, 60)), 7 * s, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
        var line = new Pen(SnapJoinBrush, 2.2 * s, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
        foreach (var j in _joinPreview)
        {
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                c.BeginFigure(P(j.Through[0]), false);
                for (int i = 1; i < j.Through.Length; i++) c.LineTo(P(j.Through[i]));
                c.EndFigure(false);
            }
            ctx.DrawGeometry(null, glow, g);
            ctx.DrawGeometry(null, line, g);
            ctx.DrawEllipse(Brushes.White, new Pen(SnapJoinBrush, 1.5 * s), P(j.At), 3 * s, 3 * s);
        }
    }

    private void DrawJoinPreviewLabel(DrawingContext ctx)
    {
        if (_joinPreview == null) return;
        int n = _joinPreview.Count;
        string msg = n == 0
            ? (_joinPreviewForSelection ? "No other line ends where this line ends" : "No lines meet end to end")
            : (_joinPreviewForSelection ? $"The selected line would be joined at {n} end{(n == 1 ? "" : "s")}" : $"{n} pair{(n == 1 ? "" : "s")} of lines would become one cut")
              + " (green: the joined line through each meeting point, taking the smoothest continuation) · click to apply";
        DrawBanner(ctx, msg, Color.FromArgb(225, 0, 120, 50));
    }

    private void DrawBanner(DrawingContext ctx, string msg, Color background)
    {
        var text = new FormattedText(msg, System.Globalization.CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight, Typeface.Default, 13, Brushes.White) { MaxTextWidth = Math.Max(200, Bounds.Width - 40) };
        // Bottom left, clear of the button's tooltip.
        var pos = new Point(12, Math.Max(10, Bounds.Height - text.Height - 12));
        ctx.DrawRectangle(new SolidColorBrush(background), null, new Rect(pos.X - 6, pos.Y - 4, text.Width + 12, text.Height + 8), 4, 4);
        ctx.DrawText(text, pos);
    }

    private static readonly IBrush SnapFromBrush = new SolidColorBrush(Color.FromRgb(255, 120, 0));
    private static readonly IBrush SnapAttachBrush = new SolidColorBrush(Color.FromRgb(200, 0, 200));
    private static readonly IBrush SnapJoinBrush = new SolidColorBrush(Color.FromRgb(0, 170, 60));

    private void DrawSnapPreview(DrawingContext ctx, double s)
    {
        if (_snapPreview == null) return;
        var fromPen = new Pen(SnapFromBrush, 2 * s);
        var moveGlow = new Pen(new SolidColorBrush(Color.FromArgb(90, 255, 120, 0)), 6 * s, lineCap: PenLineCap.Round);
        var removedPen = new Pen(new SolidColorBrush(Color.FromRgb(220, 0, 0)), 2.5 * s, lineCap: PenLineCap.Round);
        foreach (var sn in _snapPreview)
        {
            if (sn.Kind == EndSnapKind.Combine)
            {
                // Two lines already meeting end to end that become one cut: a green ring.
                ctx.DrawEllipse(null, new Pen(SnapJoinBrush, 2 * s), P(sn.From), 5 * s, 5 * s);
                continue;
            }
            if (sn.Kind == EndSnapKind.Removed)
            {
                // A red cross over a bit that would be removed.
                double r = 5 * s;
                var c = P(sn.From);
                ctx.DrawLine(removedPen, new Point(c.X - r, c.Y - r), new Point(c.X + r, c.Y + r));
                ctx.DrawLine(removedPen, new Point(c.X - r, c.Y + r), new Point(c.X + r, c.Y - r));
                continue;
            }
            var to = sn.Kind == EndSnapKind.Attach ? SnapAttachBrush : SnapJoinBrush;
            ctx.DrawLine(moveGlow, P(sn.From), P(sn.To));
            ctx.DrawLine(new Pen(to, 2 * s, lineCap: PenLineCap.Round), P(sn.From), P(sn.To));
            ctx.DrawEllipse(null, fromPen, P(sn.From), 6 * s, 6 * s);           // where the end is now
            ctx.DrawEllipse(to, new Pen(Brushes.White, 1 * s), P(sn.To), 3.5 * s, 3.5 * s); // where it goes
        }
    }

    private void DrawSnapPreviewLabel(DrawingContext ctx)
    {
        if (_snapPreview == null) return;
        int joins = _snapPreview.Count(x => x.Kind is EndSnapKind.Join or EndSnapKind.Close);
        int removed = _snapPreview.Count(x => x.Kind == EndSnapKind.Removed);
        int combined = _snapPreview.Count(x => x.Kind == EndSnapKind.Combine);
        int ends = _snapPreview.Count - removed - combined;
        string msg = _snapPreview.Count == 0
            ? "No loose ends are within the snap distance of another line"
            : (ends > 0 ? $"{ends} loose end{(ends == 1 ? "" : "s")} would move (orange rings) onto the nearest line" : "No loose ends to move")
              + (joins > 0 ? $" · {joins} meet another end and join it (green)" : "")
              + (combined > 0 ? $" · {combined} pair{(combined == 1 ? "" : "s")} of lines meeting end to end become one cut (green rings)" : "")
              + (removed > 0 ? $" · {removed} doubled-up bit{(removed == 1 ? "" : "s")} removed (red ✕)" : "")
              + " · click to apply";
        var text = new FormattedText(msg, System.Globalization.CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight, Typeface.Default, 13, Brushes.White);
        // Bottom left, clear of the button's tooltip.
        var pos = new Point(12, Math.Max(10, Bounds.Height - text.Height - 12));
        ctx.DrawRectangle(new SolidColorBrush(Color.FromArgb(225, 190, 80, 0)), null,
            new Rect(pos.X - 6, pos.Y - 4, text.Width + 12, text.Height + 8), 4, 4);
        ctx.DrawText(text, pos);
    }

    private void DrawSuggestion(DrawingContext ctx, double s)
    {
        if (_suggestion == null) return;
        var geo = new StreamGeometry();
        using (var g = geo.Open())
        {
            g.BeginFigure(P(_suggestion.Nodes[0].Pos), false);
            for (int i = 0; i < _suggestion.SegmentCount; i++)
            {
                var (_, c1, c2, end) = _suggestion.Segment(i);
                g.CubicBezierTo(P(c1), P(c2), P(end));
            }
            g.EndFigure(false);
        }
        var glow = new SolidColorBrush(Color.FromArgb(70, 0, 160, 255));
        ctx.DrawGeometry(null, new Pen(glow, 9 * s, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), geo);
        ctx.DrawGeometry(null, new Pen(new SolidColorBrush(Color.FromRgb(0, 120, 230)), 2.2 * s,
            new DashStyle(new double[] { 2.5, 1.5 }, 0), lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), geo);
    }

    private void DrawSuggestionLabel(DrawingContext ctx)
    {
        if (_suggestion == null) return;
        var text = new FormattedText("Click to add this line", System.Globalization.CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight, Typeface.Default, 12, Brushes.White);
        var pos = new Point(_cursorScreen.X + 14, _cursorScreen.Y + 16);
        ctx.DrawRectangle(new SolidColorBrush(Color.FromArgb(220, 0, 90, 190)), null,
            new Rect(pos.X - 5, pos.Y - 3, text.Width + 10, text.Height + 6), 4, 4);
        ctx.DrawText(text, pos);
    }

    // ------------------------------------------------------------------ draw tool

    /// <summary>Snap to the free end of an open path, or to the draft's first point (to close it).</summary>
    private Snap FindSnap(Vec2 p)
    {
        double tol = HitRadiusPx / _zoom;
        if (_anchors.Count >= 2 && Vec2.Distance(p, _anchors[0]) <= tol && _extendTarget == null)
            return new Snap(_anchors[0], null, false, true);
        Snap best = new(p, null, false, false);
        double bestD = tol;
        if (Paths != null)
        {
            foreach (var path in Paths)
            {
                if (path.Closed || path.Nodes.Count < 2) continue;
                foreach (bool atStart in new[] { true, false })
                {
                    var q = atStart ? path.Start : path.End;
                    double d = Vec2.Distance(p, q);
                    if (d <= bestD) { bestD = d; best = new Snap(q, path, atStart, false); }
                }
            }
            if (best.Any) return best;

            // Otherwise the nearest point on any line.
            double bestSeg = tol;
            foreach (var path in Paths)
            {
                if (path.SegmentCount == 0) continue;
                if (!Entry(path).Bounds.Inflate(tol).Contains(new Point(p.X, p.Y))) continue;
                var (seg, t, d) = path.Nearest(p);
                if (seg < 0 || d > bestSeg) continue;
                bestSeg = d;
                var (p0, p1, p2, p3) = path.Segment(seg);
                best = new Snap(BezierPath.Eval(p0, p1, p2, p3, t), path, false, false, seg, t);
            }
        }
        return best;
    }

    private void DrawPress(PointerPressedEventArgs e, Vec2 img)
    {
        if (e.ClickCount >= 2 && HasDraft)
        {
            // The first click of the double-click already placed the last point.
            FinishDraft();
            e.Handled = true;
            return;
        }

        var snap = FindSnap(img);
        _draftStartedThisPress = !HasDraft;
        _pendingSuggestion = HasDraft ? null : _suggestion;
        bool shift = (e.KeyModifiers & KeyModifiers.Shift) != 0;
        if (!HasDraft)
        {
            _anchors.Add(snap.Pos);
            _extendTarget = snap.IsEndpoint ? (snap.Path!, snap.AtStart) : null;
            _startAttach = snap.IsOnLine ? (snap.Path!, snap.Pos, shift) : null;
        }
        else if (snap.IsDraftStart)
        {
            AddAnchor(snap.Pos, null);
            FinishDraft(close: true);
            e.Handled = true;
            return;
        }
        else
        {
            if (Vec2.Distance(snap.Pos, _anchors[^1]) > 1e-6) AddAnchor(snap.Pos, null);
            if (snap.IsEndpoint && !(_extendTarget is { } t && t.Path == snap.Path && t.AtStart == snap.AtStart))
            {
                // Clicking on another line's free end connects to it and finishes.
                FinishDraft(endTarget: (snap.Path!, snap.AtStart));
                e.Handled = true;
                return;
            }
            if (snap.IsOnLine)
            {
                // Clicking on the middle of a line attaches to it there and finishes.
                FinishDraft(endAttach: (snap.Path!, snap.Pos, shift));
                e.Handled = true;
                return;
            }
        }
        _currentRun = new List<Vec2>();
        _cursorImage = img;
        BeginDrag(DragMode.Draw, e);
        InvalidateVisual();
    }

    private void DrawRelease(Vec2 img)
    {
        var run = _currentRun;
        _currentRun = null;
        if (!_dragMoved && _pendingSuggestion != null && _anchors.Count == 1)
        {
            // A plain click next to an untraced line accepts the suggestion instead of starting a line.
            var sug = _pendingSuggestion;
            _pendingSuggestion = null;
            CancelDraft();
            AcceptSuggestion(sug);
            return;
        }
        _pendingSuggestion = null;
        if (!_dragMoved || run == null || run.Count == 0)
        {
            InvalidateVisual(); // a click: the point placed on press stays, keep drawing
            return;
        }

        var snap = FindSnap(img);
        var end = snap.Any ? snap.Pos : img;
        if (run.Count > 0 && Vec2.Distance(run[^1], end) < 1e-6) run.RemoveAt(run.Count - 1);
        AddAnchor(end, run);

        if (snap.IsDraftStart) FinishDraft(close: true);
        else if (snap.IsEndpoint && !(_extendTarget is { } t && t.Path == snap.Path && t.AtStart == snap.AtStart))
            FinishDraft(endTarget: (snap.Path!, snap.AtStart));
        else if (snap.IsOnLine) FinishDraft(endAttach: (snap.Path!, snap.Pos, _shiftHeld));
        else if (_draftStartedThisPress) FinishDraft(); // a single freehand stroke is a complete line
        else InvalidateVisual();
    }

    private void AddAnchor(Vec2 p, List<Vec2>? run)
    {
        _anchors.Add(p);
        _runs.Add(run);
    }

    /// <summary>Removes the last placed point of the line being drawn. Returns false if there is no line in progress.</summary>
    public bool RemoveLastDraftPoint()
    {
        if (!HasDraft) return false;
        _anchors.RemoveAt(_anchors.Count - 1);
        if (_runs.Count > 0) _runs.RemoveAt(_runs.Count - 1);
        if (_anchors.Count == 0) _extendTarget = null;
        InvalidateVisual();
        return true;
    }

    public void CancelDraft()
    {
        if (!HasDraft && _currentRun == null) return;
        _anchors.Clear();
        _runs.Clear();
        _currentRun = null;
        _extendTarget = null;
        _startAttach = null;
        _hoverSnap = default;
        InvalidateVisual();
    }

    /// <summary>Turns the line being drawn into a path (joining it to the lines it starts/ends on).</summary>
    public bool FinishDraft(bool close = false, (BezierPath Path, bool AtStart)? endTarget = null,
        (BezierPath Path, Vec2 Pos, bool Split)? endAttach = null)
    {
        if (Paths == null || _anchors.Count < 2)
        {
            CancelDraft();
            return false;
        }

        var nodes = BuildDraftNodes();
        var startTarget = _extendTarget;
        var startAttach = _startAttach;
        // The result only counts as an added line (kept on re-trace) if everything in it was added by the user.
        // Merged into a traced line, it becomes part of that traced line and is replaced on a re-trace
        // (the app asks before doing that).
        bool allAdded = (startTarget?.Path.UserAdded ?? true) && (endTarget?.Path.UserAdded ?? true);
        CancelDraft();
        if (nodes.Count < 2) return false;

        string description = startTarget != null || endTarget != null ? "Extend line" : "Draw line";
        StartEdit(description);

        int insertAt = Paths.Count;
        var combined = new List<BezierNode>();
        if (startTarget is { } st && Paths.Contains(st.Path))
        {
            // Put the existing line first, oriented so the end we started from is its last node.
            var src = st.AtStart ? st.Path.Reversed() : st.Path.Clone();
            combined.AddRange(src.Nodes);
            insertAt = Paths.IndexOf(st.Path);
            Paths.Remove(st.Path);
            Join(combined, nodes);
        }
        else combined.AddRange(nodes);

        bool closed = close;
        if (endTarget is { } et)
        {
            if (startTarget is { } st2 && st2.Path == et.Path)
            {
                closed = true; // started and ended on the two ends of the same line
            }
            else if (Paths.Contains(et.Path))
            {
                var src = et.AtStart ? et.Path.Clone() : et.Path.Reversed();
                int idx = Paths.IndexOf(et.Path);
                Paths.Remove(et.Path);
                if (idx < insertAt) insertAt--;
                Join(combined, src.Nodes);
            }
        }

        if (closed && combined.Count >= 3)
        {
            // Last node sits on the first; merge them.
            var last = combined[^1];
            combined[0].In = last.In;
            combined[0].Kind = NodeKind.Corner;
            combined.RemoveAt(combined.Count - 1);
        }
        else closed = false;

        if (!closed)
        {
            combined[0].In = combined[0].Pos;
            combined[^1].Out = combined[^1].Pos;
        }
        var path = new BezierPath(combined, closed) { UserAdded = allAdded };
        Paths.Insert(Math.Clamp(insertAt, 0, Paths.Count), path);
        // Ends that landed on the middle of a line: attach there, or split that line and continue it (Shift).
        if (!closed && startAttach is { } sa) path = AttachEnd(path, atStart: true, sa.Path, sa.Pos, sa.Split);
        if (!path.Closed && endAttach is { } ea) path = AttachEnd(path, atStart: false, ea.Path, ea.Pos, ea.Split);
        _cache.Clear();
        _selPath = path;
        _selNode = -1;
        InvalidateVisual();
        RaiseEditCompleted();
        SelectionChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>
    /// Connects an end of <paramref name="path"/> to the point <paramref name="pos"/> on <paramref name="q"/>. Without
    /// split the end just sits exactly on q's curve (separate cuts, q untouched). With split, q is cut there and
    /// <paramref name="path"/> continues along q's straighter half. Returns the resulting path.
    /// </summary>
    private BezierPath AttachEnd(BezierPath path, bool atStart, BezierPath q, Vec2 pos, bool split)
    {
        if (Paths == null || q == path || !Paths.Contains(q)) return path;
        var end = atStart ? path.Nodes[0] : path.Nodes[^1];
        end.MoveBy(pos - end.Pos);
        if (!split) return path;

        int k = InsertNodeAt(q, pos);
        var (joined, rest) = PathOps.SplitAndContinue(path, pEndIsLast: !atStart, q, k);
        int at = Math.Min(Paths.IndexOf(path), Paths.IndexOf(q));
        Paths.Remove(path);
        Paths.Remove(q);
        at = Math.Clamp(at, 0, Paths.Count);
        Paths.Insert(at, joined);
        if (rest != null) Paths.Insert(at + 1, rest);
        return joined;
    }

    /// <summary>Index of a node of <paramref name="q"/> at <paramref name="pos"/>, inserting one if needed (shape unchanged).</summary>
    private static int InsertNodeAt(BezierPath q, Vec2 pos)
    {
        for (int i = 0; i < q.Nodes.Count; i++)
            if (Vec2.Distance(q.Nodes[i].Pos, pos) < 1e-3) return i;
        var (seg, t, _) = q.Nearest(pos);
        return q.InsertNode(seg, t);
    }

    /// <summary>Appends <paramref name="tail"/> to <paramref name="head"/>; their touching nodes become one corner node.</summary>
    private static void Join(List<BezierNode> head, List<BezierNode> tail)
    {
        if (head.Count == 0) { head.AddRange(tail); return; }
        var joint = head[^1];
        joint.Out = joint.Pos + (tail[0].Out - tail[0].Pos);
        joint.Kind = NodeKind.Corner;
        head.AddRange(tail.Skip(1));
    }

    private List<BezierNode> BuildDraftNodes()
    {
        // Drop consecutive duplicate anchors.
        var anchors = new List<Vec2> { _anchors[0] };
        var runs = new List<List<Vec2>?>();
        for (int i = 1; i < _anchors.Count; i++)
        {
            var run = _runs[i - 1];
            if (Vec2.Distance(_anchors[i], anchors[^1]) < 1e-6 && (run == null || run.Count == 0)) continue;
            anchors.Add(_anchors[i]);
            runs.Add(run);
        }

        var nodes = new List<BezierNode> { new(anchors[0], NodeKind.Corner) };
        double tol = Math.Max(0.3, 1.2 / _zoom); // ~1 screen pixel
        for (int i = 1; i < anchors.Count; i++)
        {
            var run = runs[i - 1];
            if (run == null || run.Count < 2)
            {
                nodes.Add(new BezierNode(anchors[i], NodeKind.Corner));
                continue;
            }
            var pts = new List<Vec2> { anchors[i - 1] };
            pts.AddRange(run);
            pts.Add(anchors[i]);
            pts = Smoothing.Taubin(pts, closed: false, passes: 3);
            var fitted = BezierFitter.Fit(pts, closed: false, tolerance: tol, cornerAngle: 70).Nodes;
            Join(nodes, fitted);
        }
        return nodes;
    }

    private void DrawDraftOverlay(DrawingContext ctx, double s)
    {
        var accent = new SolidColorBrush(Color.FromRgb(255, 120, 0));
        var pen = new Pen(accent, 2 * s, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
        if (HasDraft)
        {
            for (int i = 1; i < _anchors.Count; i++)
            {
                var run = _runs[i - 1];
                var prev = _anchors[i - 1];
                if (run != null)
                    foreach (var q in run) { ctx.DrawLine(pen, P(prev), P(q)); prev = q; }
                ctx.DrawLine(pen, P(prev), P(_anchors[i]));
            }
            if (_currentRun != null && _currentRun.Count > 0)
            {
                var prev = _anchors[^1];
                foreach (var q in _currentRun) { ctx.DrawLine(pen, P(prev), P(q)); prev = q; }
            }
            else if (_drag != DragMode.Draw)
            {
                // Rubber band from the last point to the cursor.
                var dash = new Pen(accent, 1.5 * s, new DashStyle(new double[] { 4, 3 }, 0));
                ctx.DrawLine(dash, P(_anchors[^1]), P(_hoverSnap.Any ? _hoverSnap.Pos : _cursorImage));
            }
            var outline = new Pen(NodeStroke, 1.2 * s);
            foreach (var a in _anchors)
            {
                double r = 3.5 * s;
                ctx.DrawRectangle(accent, outline, new Rect(a.X - r, a.Y - r, 2 * r, 2 * r));
            }
        }
        if (_hoverSnap.Any)
        {
            var ring = _hoverSnap.IsOnLine && _shiftHeld ? NodeSelected : StartBrush;
            ctx.DrawEllipse(null, new Pen(ring, 2.5 * s), P(_hoverSnap.Pos), 9 * s, 9 * s);
        }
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

            if (_selPath != null && !DrawMode) DrawEditOverlay(context, _selPath, s);
            if (DrawMode) DrawDraftOverlay(context, s);
            DrawSuggestion(context, s);
            DrawSnapPreview(context, s);
            DrawJoinPreview(context, s);
        }
        if (ShowPaths)
        {
            DrawSuggestionLabel(context);
            DrawNodeSnapLabel(context);
            DrawDrawSnapLabel(context);
        }
        DrawSnapPreviewLabel(context);
        DrawJoinPreviewLabel(context);
    }

    // ------------------------------------------------------------------ joining lines by dragging nodes

    private enum NodeSnapKind { None, Join, Close, Snap, Attach }

    /// <param name="TargetNode">Node of the target path, or -1 when attaching to a point on a segment.</param>
    private readonly record struct NodeSnap(NodeSnapKind Kind, BezierPath? Target, int TargetNode, Vec2 Pos, int Segment = -1, double T = 0);

    private NodeSnap _nodeSnap;
    private bool _shiftHeld;

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        UpdateShift((e.KeyModifiers & KeyModifiers.Shift) != 0 || e.Key is Key.LeftShift or Key.RightShift);
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);
        UpdateShift((e.KeyModifiers & KeyModifiers.Shift) != 0 && e.Key is not (Key.LeftShift or Key.RightShift));
    }

    private void UpdateShift(bool held)
    {
        if (held == _shiftHeld) return;
        _shiftHeld = held;
        if (_drag == DragMode.Node && _nodeSnap.Kind == NodeSnapKind.Attach) InvalidateVisual();
    }

    /// <summary>
    /// While dragging a node: an end node over another line's end joins the two lines; over its own line's other end
    /// it closes the shape; any other node over another node just snaps exactly onto it.
    /// </summary>
    private NodeSnap FindNodeSnap()
    {
        if (!HasSelectedNode || Paths == null) return default;
        var p = _selPath!;
        int i = _selNode;
        var pos = p.Nodes[i].Pos;
        double tol = HitRadiusPx / _zoom;
        bool isEnd = !p.Closed && (i == 0 || i == p.Nodes.Count - 1);

        if (isEnd && p.Nodes.Count >= 3)
        {
            int other = i == 0 ? p.Nodes.Count - 1 : 0;
            if (Vec2.Distance(pos, p.Nodes[other].Pos) <= tol) return new NodeSnap(NodeSnapKind.Close, p, other, p.Nodes[other].Pos);
        }

        NodeSnap best = default;
        double bestD = tol;
        foreach (var q in Paths)
        {
            if (q == p || q.Nodes.Count == 0) continue;
            for (int j = 0; j < q.Nodes.Count; j++)
            {
                bool qEnd = !q.Closed && (j == 0 || j == q.Nodes.Count - 1);
                double d = Vec2.Distance(pos, q.Nodes[j].Pos);
                // Prefer joining end to end over the other options.
                if (isEnd && qEnd && q.Nodes.Count >= 2) d -= tol * 0.5;
                if (d > bestD) continue;
                bestD = d;
                var kind = !isEnd ? NodeSnapKind.Snap
                    : qEnd && q.Nodes.Count >= 2 ? NodeSnapKind.Join
                    : NodeSnapKind.Attach; // an end dropped on a node in the middle of another line
                best = new NodeSnap(kind, q, j, q.Nodes[j].Pos);
            }
        }
        if (best.Kind != NodeSnapKind.None || !isEnd) return best;

        // An end dropped on the middle of another line's curve: attach there.
        double bestSeg = tol;
        foreach (var q in Paths)
        {
            if (q == p || q.SegmentCount == 0) continue;
            if (!Entry(q).Bounds.Inflate(tol).Contains(new Point(pos.X, pos.Y))) continue;
            var (seg, t, d) = q.Nearest(pos);
            if (seg < 0 || d > bestSeg) continue;
            bestSeg = d;
            var (p0, p1, p2, p3) = q.Segment(seg);
            best = new NodeSnap(NodeSnapKind.Attach, q, -1, BezierPath.Eval(p0, p1, p2, p3, t), seg, t);
        }
        return best;
    }

    private void ApplyNodeSnap(bool splitAndContinue)
    {
        var snap = FindNodeSnap();
        if (snap.Kind == NodeSnapKind.None || !HasSelectedNode || Paths == null) return;
        var p = _selPath!;
        int i = _selNode;
        // Land exactly on the target node.
        p.Nodes[i].MoveBy(snap.Pos - p.Nodes[i].Pos);

        switch (snap.Kind)
        {
            case NodeSnapKind.Close:
            {
                // The dragged end now sits on the other end: merge the two into one corner node.
                if (i == p.Nodes.Count - 1)
                {
                    p.Nodes[0].In = p.Nodes[i].In;
                    p.Nodes.RemoveAt(i);
                    _selNode = 0;
                }
                else
                {
                    var last = p.Nodes[^1];
                    last.Out = p.Nodes[0].Out;
                    p.Nodes.RemoveAt(0);
                    _selNode = p.Nodes.Count - 1;
                }
                p.Nodes[_selNode].Kind = NodeKind.Corner;
                p.Closed = true;
                _cache.Remove(p);
                break;
            }
            case NodeSnapKind.Join:
            {
                var q = snap.Target!;
                // Orient: dragged end last in 'head', target end first in 'tail'.
                var head = (i == 0 ? p.Reversed() : p.Clone()).Nodes;
                var tail = (snap.TargetNode == 0 ? q.Clone() : q.Reversed()).Nodes;
                int jointIndex = head.Count - 1;
                Join(head, tail);
                head[0].In = head[0].Pos;
                head[^1].Out = head[^1].Pos;
                var joined = new BezierPath(head, false) { UserAdded = p.UserAdded && q.UserAdded };
                int at = Math.Min(Paths.IndexOf(p), Paths.IndexOf(q));
                Paths.Remove(p);
                Paths.Remove(q);
                Paths.Insert(Math.Clamp(at, 0, Paths.Count), joined);
                _cache.Clear();
                _selPath = joined;
                _selNode = jointIndex;
                break;
            }
            case NodeSnapKind.Snap:
                _cache.Remove(p);
                break;
            case NodeSnapKind.Attach:
            {
                var q = snap.Target!;
                if (!splitAndContinue)
                {
                    // Attach: the end sits exactly on the other line's curve; separate cuts, the other line untouched.
                    _cache.Remove(p);
                    break;
                }
                // Splitting needs a node on the other line exactly where the end landed.
                int k = snap.TargetNode >= 0 ? snap.TargetNode : q.InsertNode(snap.Segment, snap.T);
                p.Nodes[i].MoveBy(q.Nodes[k].Pos - p.Nodes[i].Pos);
                // Shift: split the other line there and carry on along its straighter half.
                var (joined, rest) = PathOps.SplitAndContinue(p, pEndIsLast: i == p.Nodes.Count - 1, q, k);
                int at = Math.Min(Paths.IndexOf(p), Paths.IndexOf(q));
                Paths.Remove(p);
                Paths.Remove(q);
                at = Math.Clamp(at, 0, Paths.Count);
                Paths.Insert(at, joined);
                if (rest != null) Paths.Insert(at + 1, rest);
                _cache.Clear();
                _selPath = joined;
                _selNode = p.Nodes.Count - 1; // the junction node in the joined line
                break;
            }
        }
        InvalidateVisual();
    }

    private void DrawCursorLabel(DrawingContext ctx, string text, Color background)
    {
        var ft = new FormattedText(text, System.Globalization.CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight, Typeface.Default, 12, Brushes.White);
        var pos = new Point(_cursorScreen.X + 14, _cursorScreen.Y + 16);
        ctx.DrawRectangle(new SolidColorBrush(background), null, new Rect(pos.X - 5, pos.Y - 3, ft.Width + 10, ft.Height + 6), 4, 4);
        ctx.DrawText(ft, pos);
    }

    private void DrawDrawSnapLabel(DrawingContext ctx)
    {
        if (!DrawMode || !_hoverSnap.Any || _suggestion != null) return;
        var green = Color.FromArgb(225, 0, 130, 60);
        bool starting = !HasDraft && _drag != DragMode.Draw;
        var (text, color) =
            _hoverSnap.IsDraftStart ? ("Close shape", green)
            : _hoverSnap.IsEndpoint ? (starting ? "Continue this line" : "Join lines", green)
            : _shiftHeld ? ("Split & continue", Color.FromArgb(230, 210, 100, 0))
            : ("Attach to line  (Shift: split & continue)", green);
        DrawCursorLabel(ctx, text, color);
    }

    private void DrawNodeSnapLabel(DrawingContext ctx)
    {
        if (_drag != DragMode.Node || _nodeSnap.Kind == NodeSnapKind.None) return;
        var (text, color) = _nodeSnap.Kind switch
        {
            NodeSnapKind.Join => ("Join lines", Color.FromArgb(225, 0, 130, 60)),
            NodeSnapKind.Close => ("Close shape", Color.FromArgb(225, 0, 130, 60)),
            NodeSnapKind.Attach when _shiftHeld => ("Split & continue", Color.FromArgb(230, 210, 100, 0)),
            NodeSnapKind.Attach => ("Attach  (Shift: split & continue)", Color.FromArgb(225, 0, 130, 60)),
            _ => ("Snap to node", Color.FromArgb(225, 0, 130, 60)),
        };
        DrawCursorLabel(ctx, text, color);
    }

    private void DrawEditOverlay(DrawingContext ctx, BezierPath p, double s)
    {
        if (_nodeSnap.Kind != NodeSnapKind.None)
        {
            // Ring where the node will land: green = join/attach/snap, orange = split & continue (Shift).
            var ring = _nodeSnap.Kind == NodeSnapKind.Attach && _shiftHeld ? NodeSelected : StartBrush;
            ctx.DrawEllipse(null, new Pen(ring, 2.5 * s), P(_nodeSnap.Pos), 10 * s, 10 * s);
        }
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
