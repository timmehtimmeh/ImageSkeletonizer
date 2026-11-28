namespace ImageSkeletonizer.Core;

public sealed record VectorOptions
{
    /// <summary>Side branches shorter than this (px) that end in a free end are removed.</summary>
    public double MinSpurLength { get; init; } = 8;

    /// <summary>Also prune side branches shorter than this multiple of the local stroke half-width.</summary>
    public double SpurWidthFactor { get; init; } = 2.0;

    /// <summary>Strokes shorter than this (px) are dropped.</summary>
    public double MinStrokeLength { get; init; } = 6;

    /// <summary>Junctions closer than this multiple of the local stroke half-width are treated as one crossing.</summary>
    public double MergeJunctionFactor { get; init; } = 2.0;

    /// <summary>At junctions, continue through the straightest pair of branches so crossings stay one stroke.</summary>
    /// <summary>
    /// Cut around the edges of the ink instead of along the middle of each line: every inked shape (and every hole in
    /// it) becomes a closed outline. The centre-line settings (branches, forks, crossings, snapping, dots) don't apply.
    /// </summary>
    public bool TraceOutlines { get; init; }

    public bool JoinAtJunctions { get; init; } = true;

    /// <summary>
    /// Loose line ends closer than this (px) to another line are moved onto the closest line; ends that meet another
    /// line's end are joined into one cut. 0 = off. See <see cref="EndSnapper"/>.
    /// </summary>
    public double SnapEndsDistance { get; init; } = 3;

    /// <summary>
    /// After tracing (and snapping), lines whose ends touch are joined into single cuts, smoothest continuation
    /// first, like the Join all at ends button. Ignores Max bend: it joins everything that touches.
    /// </summary>
    public bool JoinTouchingEnds { get; init; } = true;

    /// <summary>Max deviation from straight (degrees) for joining through a junction.</summary>
    public double JoinMaxTurnDegrees { get; init; } = 45;

    /// <summary>Apply smoothing to the traced strokes.</summary>
    public bool Smooth { get; init; } = true;

    /// <summary>Taubin smoothing passes (removes pixel stair-steps without shrinking shapes).</summary>
    public int SmoothPasses { get; init; } = 6;

    /// <summary>
    /// Max distance (px) between the fitted Bézier curves and the traced line. Larger = fewer nodes,
    /// smoother curves. Used when <see cref="Smooth"/> is on.
    /// </summary>
    public double FitTolerance { get; init; } = 1.0;

    /// <summary>Turns sharper than this (degrees) are kept as corner nodes instead of being rounded (180 = never).</summary>
    public double CornerAngle { get; init; } = 60;

    /// <summary>Douglas–Peucker tolerance in px used when smoothing is off (0 = keep every pixel).</summary>
    public double SimplifyTolerance { get; init; } = 0.6;

    /// <summary>
    /// Turn dots (separate blobs about as long as they are wide, such as eyes and nostrils) into small
    /// circles. Without this they skeletonize to a point and disappear.
    /// </summary>
    public bool DotsAsCircles { get; init; } = true;

    /// <summary>How elongated a blob may be and still count as a dot (centre-line length ÷ blob radius).</summary>
    public double DotMaxElongation { get; init; } = 2.5;

    /// <summary>Follow each dot's real outline (on) or use a perfect circle of the same size (off).</summary>
    public bool DotsFollowOutline { get; init; } = true;

    /// <summary>Dot size relative to the drawn dot (100 = the dot's own size).</summary>
    public double DotSizePercent { get; init; } = 100;

    /// <summary>Reorder/reverse strokes to reduce travel between cuts.</summary>
    public bool OptimizeOrder { get; init; } = true;
}

public static class Vectorizer
{
    public static List<BezierPath> Vectorize(RasterResult r, VectorOptions o, CancellationToken ct = default)
    {
        if (o.TraceOutlines) return Outliner.Trace(r, o, ct);
        if (!o.DotsAsCircles) return Vectorize(r.Skeleton, r.Width, r.Height, o, r.Distance, ct);

        // Take dots out of the skeleton, trace the lines, then add the dots back as circles.
        var skeleton = (byte[])r.Skeleton.Clone();
        var dots = DotDetector.FindAndRemove(r, o.DotMaxElongation, skeleton);
        ct.ThrowIfCancellationRequested();
        var paths = Vectorize(skeleton, r.Width, r.Height, o with { OptimizeOrder = false }, r.Distance, ct);
        // (Lines were already snapped to each other; dots are added afterwards so nothing is pulled onto them.)
        foreach (var d in dots)
            paths.Add(DotDetector.ToPath(d, o.DotsFollowOutline, o.DotSizePercent));
        return o.OptimizeOrder ? OrderPaths(paths) : paths;
    }

    public static List<BezierPath> Vectorize(byte[] skeleton, int w, int h, VectorOptions o, float[]? distance = null, CancellationToken ct = default)
    {
        var g = SkeletonGraph.Build(skeleton, w, h, distance);
        ct.ThrowIfCancellationRequested();
        g.PruneSpurs(o.MinSpurLength, o.SpurWidthFactor);
        if (o.MergeJunctionFactor > 0) g.MergeCloseJunctions(o.MergeJunctionFactor);
        g.PairEnds(o.JoinAtJunctions, o.JoinMaxTurnDegrees);
        var strokes = g.BuildStrokes();
        ct.ThrowIfCancellationRequested();

        var result = new List<BezierPath>(strokes.Count);
        foreach (var s in strokes)
        {
            if (s.Points.Count < 2) continue;
            if (s.Length < o.MinStrokeLength) continue;
            var path = StrokeToPath(s, o);
            if (path.Nodes.Count >= 2) result.Add(path);
            ct.ThrowIfCancellationRequested();
        }

        if (o.SnapEndsDistance > 0) EndSnapper.Apply(result, o.SnapEndsDistance);
        if (o.JoinTouchingEnds) EndSnapper.JoinAllAtEnds(result);
        if (o.OptimizeOrder) result = OrderPaths(result);
        return result;
    }

    /// <summary>Smooths and fits one traced pixel stroke (pixel coordinates) into a cut path.</summary>
    public static BezierPath StrokeToPath(Stroke s, VectorOptions o, Vec2 offset = default)
    {
        bool closed = s.Closed && s.Points.Count >= 3;
        // Sample at pixel centres.
        var pts = s.Points.Select(p => new Vec2(p.X + 0.5 + offset.X, p.Y + 0.5 + offset.Y)).ToList();
        if (o.Smooth)
        {
            if (o.SmoothPasses > 0) pts = Smoothing.Taubin(pts, closed, o.SmoothPasses);
            return BezierFitter.Fit(pts, closed, o.FitTolerance, o.CornerAngle);
        }
        if (o.SimplifyTolerance > 0) pts = Smoothing.Simplify(pts, closed, o.SimplifyTolerance);
        return BezierPath.FromPolyline(pts, closed);
    }

    /// <summary>Greedy nearest-neighbour ordering, reversing open paths where that's shorter.</summary>
    public static List<BezierPath> OrderPaths(List<BezierPath> paths)
    {
        var remaining = new List<BezierPath>(paths);
        var ordered = new List<BezierPath>(paths.Count);
        var pos = new Vec2(0, 0);
        while (remaining.Count > 0)
        {
            int best = -1;
            bool reverse = false;
            double bestD = double.MaxValue;
            for (int i = 0; i < remaining.Count; i++)
            {
                var s = remaining[i];
                double d0 = (s.Start - pos).LengthSquared;
                if (d0 < bestD) { bestD = d0; best = i; reverse = false; }
                if (!s.Closed)
                {
                    double d1 = (s.End - pos).LengthSquared;
                    if (d1 < bestD) { bestD = d1; best = i; reverse = true; }
                }
            }
            var pick = remaining[best];
            remaining.RemoveAt(best);
            if (reverse) pick = pick.Reversed();
            ordered.Add(pick);
            pos = pick.End;
        }
        return ordered;
    }
}

public static class Smoothing
{
    /// <summary>
    /// Taubin λ/μ smoothing: a Laplacian step followed by an inflating step, which
    /// removes high-frequency noise without the shrinkage of plain averaging.
    /// End points of open strokes stay fixed.
    /// </summary>
    public static List<Vec2> Taubin(List<Vec2> pts, bool closed, int passes, double lambda = 0.5, double mu = -0.53)
    {
        if (pts.Count < 3) return pts;
        var a = pts.ToArray();
        var b = new Vec2[a.Length];
        for (int k = 0; k < passes; k++)
        {
            Step(a, b, closed, lambda);
            Step(b, a, closed, mu);
        }
        return a.ToList();

        static void Step(Vec2[] src, Vec2[] dst, bool closed, double f)
        {
            int n = src.Length;
            for (int i = 0; i < n; i++)
            {
                if (!closed && (i == 0 || i == n - 1)) { dst[i] = src[i]; continue; }
                var prev = src[(i - 1 + n) % n];
                var next = src[(i + 1) % n];
                var lap = (prev + next) * 0.5 - src[i];
                dst[i] = src[i] + lap * f;
            }
        }
    }

    /// <summary>Ramer–Douglas–Peucker (iterative). Closed strokes are split at their farthest point.</summary>
    public static List<Vec2> Simplify(List<Vec2> pts, bool closed, double eps)
    {
        if (pts.Count < 3) return pts;
        if (!closed) return Rdp(pts, eps);

        // Split the loop into two open halves at the point farthest from pts[0].
        int far = 0;
        double fd = -1;
        for (int i = 1; i < pts.Count; i++)
        {
            double d = (pts[i] - pts[0]).LengthSquared;
            if (d > fd) { fd = d; far = i; }
        }
        var first = pts.GetRange(0, far + 1);
        var second = pts.GetRange(far, pts.Count - far);
        second.Add(pts[0]);
        var r1 = Rdp(first, eps);
        var r2 = Rdp(second, eps);
        r1.AddRange(r2.Skip(1).Take(r2.Count - 2)); // drop duplicate far point and closing point
        return r1.Count >= 3 ? r1 : pts;
    }

    private static List<Vec2> Rdp(List<Vec2> pts, double eps)
    {
        var keep = new bool[pts.Count];
        keep[0] = keep[^1] = true;
        var stack = new Stack<(int, int)>();
        stack.Push((0, pts.Count - 1));
        while (stack.Count > 0)
        {
            var (s, e) = stack.Pop();
            if (e - s < 2) continue;
            var a = pts[s];
            var ab = pts[e] - a;
            double len2 = ab.LengthSquared;
            int idx = -1;
            double maxD = -1;
            for (int i = s + 1; i < e; i++)
            {
                double d;
                var ap = pts[i] - a;
                if (len2 < 1e-12) d = ap.Length;
                else
                {
                    double t = Math.Clamp(Vec2.Dot(ap, ab) / len2, 0, 1);
                    d = (ap - ab * t).Length;
                }
                if (d > maxD) { maxD = d; idx = i; }
            }
            if (maxD > eps)
            {
                keep[idx] = true;
                stack.Push((s, idx));
                stack.Push((idx, e));
            }
        }
        var r = new List<Vec2>();
        for (int i = 0; i < pts.Count; i++) if (keep[i]) r.Add(pts[i]);
        return r;
    }

    /// <summary>Chaikin corner cutting. Unlike the original script, open strokes keep their end points.</summary>
    public static List<Vec2> Chaikin(List<Vec2> pts, bool closed, int rounds)
    {
        for (int r = 0; r < rounds; r++)
        {
            if (pts.Count < 3) return pts;
            var o = new List<Vec2>(pts.Count * 2);
            int n = pts.Count;
            if (closed)
            {
                for (int i = 0; i < n; i++)
                {
                    var p0 = pts[i];
                    var p1 = pts[(i + 1) % n];
                    o.Add(p0 * 0.75 + p1 * 0.25);
                    o.Add(p0 * 0.25 + p1 * 0.75);
                }
            }
            else
            {
                o.Add(pts[0]);
                for (int i = 0; i < n - 1; i++)
                {
                    var p0 = pts[i];
                    var p1 = pts[i + 1];
                    if (i > 0) o.Add(p0 * 0.75 + p1 * 0.25);
                    if (i < n - 2) o.Add(p0 * 0.25 + p1 * 0.75);
                }
                o.Add(pts[^1]);
            }
            pts = o;
        }
        return pts;
    }
}
