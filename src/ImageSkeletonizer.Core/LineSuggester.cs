namespace ImageSkeletonizer.Core;

/// <summary>
/// Suggests lines for parts of the drawing that no cut path covers yet (for example a short mouth line that was
/// pruned as a spur, or a line the user deleted). It looks at the skeleton of the traced image, works out which
/// skeleton pixels are not near any existing path, and traces the uncovered piece nearest the cursor into a
/// smooth path whose loose ends are connected to the lines they touch.
/// </summary>
public sealed class LineSuggester
{
    private readonly RasterResult _r;
    private readonly VectorOptions _o;

    // Coverage state, rebuilt lazily after the paths change.
    private int[]? _label;          // component id of uncovered skeleton pixels (0 = none)
    private List<(int MinX, int MinY, int MaxX, int MaxY)> _bounds = new();
    private readonly Dictionary<int, List<BezierPath>> _traced = new();
    private IReadOnlyList<BezierPath>? _pathsForCoverage;

    public LineSuggester(RasterResult raster, VectorOptions options)
    {
        _r = raster;
        _o = options;
    }

    /// <summary>Call whenever the paths change.</summary>
    public void Invalidate()
    {
        _label = null;
        _traced.Clear();
        _pathsForCoverage = null;
    }

    /// <summary>
    /// The suggested line nearest <paramref name="p"/> (image coordinates), if an uncovered piece of skeleton lies
    /// within <paramref name="maxDistance"/> px. Returns a new path the caller may add.
    /// </summary>
    public BezierPath? SuggestAt(IReadOnlyList<BezierPath> paths, Vec2 p, double maxDistance)
    {
        if (_label == null || !ReferenceEquals(_pathsForCoverage, paths)) BuildCoverage(paths);
        int w = _r.Width, h = _r.Height;
        int cx = (int)Math.Floor(p.X), cy = (int)Math.Floor(p.Y);
        int rad = (int)Math.Ceiling(maxDistance);
        int bestComp = 0;
        double bestD2 = maxDistance * maxDistance;
        for (int y = Math.Max(0, cy - rad); y <= Math.Min(h - 1, cy + rad); y++)
        for (int x = Math.Max(0, cx - rad); x <= Math.Min(w - 1, cx + rad); x++)
        {
            int c = _label![y * w + x];
            if (c == 0) continue;
            double dx = x + 0.5 - p.X, dy = y + 0.5 - p.Y, d2 = dx * dx + dy * dy;
            if (d2 <= bestD2) { bestD2 = d2; bestComp = c; }
        }
        if (bestComp == 0) return null;

        if (!_traced.TryGetValue(bestComp, out var candidates))
        {
            candidates = TraceComponent(bestComp, paths);
            _traced[bestComp] = candidates;
        }
        BezierPath? best = null;
        double bestDist = double.MaxValue;
        foreach (var c in candidates)
        {
            double d = c.Nearest(p).Distance;
            if (d < bestDist) { bestDist = d; best = c; }
        }
        return best?.Clone();
    }

    /// <summary>Diagnostics: 1 for skeleton pixels not covered by <paramref name="paths"/>.</summary>
    public byte[] UncoveredSkeleton(IReadOnlyList<BezierPath> paths)
    {
        BuildCoverage(paths);
        return _label!.Select(l => (byte)(l != 0 ? 1 : 0)).ToArray();
    }

    // ------------------------------------------------------------------ coverage

    private void BuildCoverage(IReadOnlyList<BezierPath> paths)
    {
        int w = _r.Width, h = _r.Height;
        // Distance from each pixel to the nearest path, but only within the stroke each path runs in:
        // a path along a neighbouring stroke must not hide this one (e.g. a mouth line next to a jaw line).
        var near = new float[w * h];
        Array.Fill(near, float.MaxValue);
        foreach (var path in paths)
        {
            if (path.Nodes.Count == 0) continue;
            foreach (var q in DenseSamples(path))
            {
                int qx = (int)Math.Floor(q.X), qy = (int)Math.Floor(q.Y);
                if (qx < 0 || qy < 0 || qx >= w || qy >= h) continue;
                double rr = Math.Max(2.0, _r.Distance[qy * w + qx] + 1.5);
                int ri = (int)Math.Ceiling(rr);
                for (int y = Math.Max(0, qy - ri); y <= Math.Min(h - 1, qy + ri); y++)
                for (int x = Math.Max(0, qx - ri); x <= Math.Min(w - 1, qx + ri); x++)
                {
                    double dx = x + 0.5 - q.X, dy = y + 0.5 - q.Y;
                    float d = (float)Math.Sqrt(dx * dx + dy * dy);
                    if (d <= rr && d < near[y * w + x]) near[y * w + x] = d;
                }
            }
        }
        // A skeleton pixel is covered when a path passes within its own stroke's half-width (+1 px of slack).
        var covered = new bool[w * h];
        for (int i = 0; i < covered.Length; i++)
            if (_r.Skeleton[i] != 0) covered[i] = near[i] <= _r.Distance[i] + 1.0f;

        // Label the uncovered skeleton pixels (8-connected).
        var label = new int[w * h];
        var bounds = new List<(int, int, int, int)> { default };
        var stack = new Stack<int>();
        var skel = _r.Skeleton;
        for (int i = 0; i < skel.Length; i++)
        {
            if (skel[i] == 0 || covered[i] || label[i] != 0) continue;
            int id = bounds.Count;
            int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue;
            label[i] = id;
            stack.Push(i);
            while (stack.Count > 0)
            {
                int pp = stack.Pop();
                int x = pp % w, y = pp / w;
                minX = Math.Min(minX, x); maxX = Math.Max(maxX, x);
                minY = Math.Min(minY, y); maxY = Math.Max(maxY, y);
                for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int nx = x + dx, ny = y + dy;
                    if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                    int q = ny * w + nx;
                    if (skel[q] == 0 || covered[q] || label[q] != 0) continue;
                    label[q] = id;
                    stack.Push(q);
                }
            }
            bounds.Add((minX, minY, maxX, maxY));
        }
        _label = label;
        _bounds = bounds;
        _traced.Clear();
        _pathsForCoverage = paths;
    }

    /// <summary>Points along the path no more than ~1 px apart.</summary>
    private static IEnumerable<Vec2> DenseSamples(BezierPath p)
    {
        yield return p.Nodes[0].Pos;
        for (int i = 0; i < p.SegmentCount; i++)
        {
            var (p0, p1, p2, p3) = p.Segment(i);
            double len = Vec2.Distance(p0, p1) + Vec2.Distance(p1, p2) + Vec2.Distance(p2, p3);
            int n = Math.Clamp((int)Math.Ceiling(len), 1, 2000);
            for (int k = 1; k <= n; k++) yield return BezierPath.Eval(p0, p1, p2, p3, (double)k / n);
        }
    }

    // ------------------------------------------------------------------ tracing a component

    private List<BezierPath> TraceComponent(int comp, IReadOnlyList<BezierPath> paths)
    {
        int w = _r.Width;
        var (minX, minY, maxX, maxY) = _bounds[comp];
        // Crop with a 1 px border so the graph builder never touches the edge.
        int x0 = minX - 1, y0 = minY - 1, cw = maxX - minX + 3, ch = maxY - minY + 3;
        var mask = new byte[cw * ch];
        var dist = new float[cw * ch];
        for (int y = minY; y <= maxY; y++)
        for (int x = minX; x <= maxX; x++)
        {
            int i = y * w + x, j = (y - y0) * cw + (x - x0);
            if (_label![i] == comp) mask[j] = 1;
            dist[j] = _r.Distance[i];
        }

        var g = SkeletonGraph.Build(mask, cw, ch, dist);
        // Only trim tiny forks here; the piece itself may be short (that is often why it was missing).
        g.PruneSpurs(Math.Min(_o.MinSpurLength, 4), Math.Min(_o.SpurWidthFactor, 1.0));
        if (_o.MergeJunctionFactor > 0) g.MergeCloseJunctions(_o.MergeJunctionFactor);
        g.PairEnds(true, _o.JoinMaxTurnDegrees);

        // Ignore crumbs: leftovers of forks at line ends and the middles of dots are short compared with the
        // stroke's thickness; a real missing line (even a short mouth) is several times longer than it is thick.
        float thick = 0;
        for (int j = 0; j < mask.Length; j++) if (mask[j] != 0) thick = Math.Max(thick, dist[j]);
        double minLength = Math.Max(5.0, 2.5 * thick);

        var result = new List<BezierPath>();
        foreach (var s in g.BuildStrokes())
        {
            if (s.Points.Count < 2) continue;
            var path = Vectorizer.StrokeToPath(s, _o, new Vec2(x0, y0));
            if (path.Nodes.Count < 2) continue;
            // Measure after connecting to the line it grows from: a short mouth line is mostly hidden next to
            // the line it joins, so only the whole stroke shows its real length.
            if (!path.Closed) ConnectEnds(path, paths);
            if (path.Length < minLength) continue;
            result.Add(path);
        }
        return result;
    }

    /// <summary>Extends each loose end of the suggestion straight to an existing line it almost touches.</summary>
    private void ConnectEnds(BezierPath s, IReadOnlyList<BezierPath> paths)
    {
        foreach (bool atStart in new[] { true, false })
        {
            var end = atStart ? s.Nodes[0].Pos : s.Nodes[^1].Pos;
            int ex = Math.Clamp((int)end.X, 0, _r.Width - 1), ey = Math.Clamp((int)end.Y, 0, _r.Height - 1);
            double reach = Math.Max(3.5, _r.Distance[ey * _r.Width + ex] + 4.0);
            Vec2? best = null;
            double bestD = reach;
            foreach (var p in paths)
            {
                if (p.SegmentCount == 0) continue;
                var (seg, t, d) = p.Nearest(end);
                if (seg < 0 || d >= bestD) continue;
                var (p0, p1, p2, p3) = p.Segment(seg);
                best = BezierPath.Eval(p0, p1, p2, p3, t);
                bestD = d;
            }
            if (best is not { } q || bestD < 0.5) continue;
            var node = new BezierNode(q, NodeKind.Corner);
            if (atStart)
            {
                s.Nodes[0].Kind = NodeKind.Corner;
                s.Nodes.Insert(0, node);
            }
            else
            {
                s.Nodes[^1].Kind = NodeKind.Corner;
                s.Nodes.Add(node);
            }
        }
    }
}
