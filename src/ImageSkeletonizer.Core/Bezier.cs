namespace ImageSkeletonizer.Core;

public enum NodeKind
{
    /// <summary>Handles stay in line: the curve passes through the node without a kink.</summary>
    Smooth,
    /// <summary>Handles move independently: the curve can turn sharply at the node.</summary>
    Corner,
}

/// <summary>
/// An anchor point of a path with its two control handles, all in absolute image coordinates.
/// A handle equal to <see cref="Pos"/> is "retracted" (that side of the node is a straight line).
/// </summary>
public sealed class BezierNode
{
    public BezierNode(Vec2 pos, Vec2 @in, Vec2 @out, NodeKind kind = NodeKind.Smooth)
    {
        Pos = pos; In = @in; Out = @out; Kind = kind;
    }

    public BezierNode(Vec2 pos, NodeKind kind = NodeKind.Corner) : this(pos, pos, pos, kind) { }

    public Vec2 Pos { get; set; }
    /// <summary>Handle controlling the segment that arrives at this node.</summary>
    public Vec2 In { get; set; }
    /// <summary>Handle controlling the segment that leaves this node.</summary>
    public Vec2 Out { get; set; }
    public NodeKind Kind { get; set; }

    public BezierNode Clone() => new(Pos, In, Out, Kind);

    public void MoveBy(Vec2 d)
    {
        Pos += d; In += d; Out += d;
    }
}

/// <summary>One continuous cut path made of cubic Bézier segments.</summary>
public sealed class BezierPath
{
    public BezierPath(List<BezierNode> nodes, bool closed)
    {
        Nodes = nodes;
        Closed = closed;
    }

    public List<BezierNode> Nodes { get; }
    public bool Closed { get; set; }

    /// <summary>
    /// True for lines the user added (drawn, Ctrl+clicked or accepted from a suggestion) rather than traced.
    /// These are kept when the drawing is re-traced with different settings.
    /// </summary>
    public bool UserAdded { get; set; }

    public int SegmentCount => Nodes.Count < 2 ? 0 : Closed ? Nodes.Count : Nodes.Count - 1;

    public (Vec2 P0, Vec2 P1, Vec2 P2, Vec2 P3) Segment(int i)
    {
        var a = Nodes[i];
        var b = Nodes[(i + 1) % Nodes.Count];
        return (a.Pos, a.Out, b.In, b.Pos);
    }

    public bool IsStraight(int i)
    {
        var (p0, p1, p2, p3) = Segment(i);
        return p1 == p0 && p2 == p3;
    }

    public BezierPath Clone() => new(Nodes.Select(n => n.Clone()).ToList(), Closed) { UserAdded = UserAdded };

    public BezierPath Reversed()
    {
        var nodes = Nodes.Select(n => new BezierNode(n.Pos, n.Out, n.In, n.Kind)).Reverse().ToList();
        return new BezierPath(nodes, Closed) { UserAdded = UserAdded };
    }

    public static Vec2 Eval(Vec2 p0, Vec2 p1, Vec2 p2, Vec2 p3, double t)
    {
        double mt = 1 - t;
        return p0 * (mt * mt * mt) + p1 * (3 * mt * mt * t) + p2 * (3 * mt * t * t) + p3 * (t * t * t);
    }

    /// <summary>Number of samples used to draw/measure segment i (about one every 2 px).</summary>
    public int SampleCount(int i)
    {
        var (p0, p1, p2, p3) = Segment(i);
        if (p1 == p0 && p2 == p3) return 1;
        double poly = Vec2.Distance(p0, p1) + Vec2.Distance(p1, p2) + Vec2.Distance(p2, p3);
        return Math.Clamp((int)Math.Ceiling(poly / 2), 2, 400);
    }

    /// <summary>Polyline approximation, including the closing segment for closed paths.</summary>
    public List<Vec2> Flatten()
    {
        var pts = new List<Vec2>();
        if (Nodes.Count == 0) return pts;
        pts.Add(Nodes[0].Pos);
        for (int i = 0; i < SegmentCount; i++)
        {
            var (p0, p1, p2, p3) = Segment(i);
            int n = SampleCount(i);
            for (int k = 1; k <= n; k++) pts.Add(Eval(p0, p1, p2, p3, (double)k / n));
        }
        return pts;
    }

    public double Length
    {
        get
        {
            var f = Flatten();
            double l = 0;
            for (int i = 1; i < f.Count; i++) l += Vec2.Distance(f[i - 1], f[i]);
            return l;
        }
    }

    public Vec2 Start => Nodes[0].Pos;
    public Vec2 End => Closed ? Nodes[0].Pos : Nodes[^1].Pos;

    /// <summary>
    /// A short hash of the exact geometry of <paramref name="paths"/> (rounded to 1/10000 px, the precision project
    /// files keep). Used to tell whether traced lines have been edited since they were traced.
    /// </summary>
    public static string Fingerprint(IEnumerable<BezierPath> paths)
    {
        var sb = new System.Text.StringBuilder();
        var ci = System.Globalization.CultureInfo.InvariantCulture;
        foreach (var p in paths)
        {
            sb.Append(p.Closed ? 'C' : 'O');
            foreach (var n in p.Nodes)
            {
                foreach (var v in new[] { n.Pos.X, n.Pos.Y, n.In.X, n.In.Y, n.Out.X, n.Out.Y })
                    sb.Append(Math.Round(v, 4).ToString("0.####", ci)).Append(',');
                sb.Append(n.Kind == NodeKind.Corner ? 'c' : 's').Append(';');
            }
            sb.Append('|');
        }
        var hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(sb.ToString()));
        return Convert.ToHexString(hash, 0, 12);
    }

    /// <summary>A path of straight segments through the given points (all corner nodes).</summary>
    public static BezierPath FromPolyline(IEnumerable<Vec2> points, bool closed)
        => new(points.Select(p => new BezierNode(p, NodeKind.Corner)).ToList(), closed);

    // ------------------------------------------------------------------ editing

    /// <summary>Closest point on the path to <paramref name="p"/>: segment index, parameter t and distance.</summary>
    public (int Segment, double T, double Distance) Nearest(Vec2 p)
    {
        int bestSeg = -1;
        double bestT = 0, best = double.MaxValue;
        for (int i = 0; i < SegmentCount; i++)
        {
            var (p0, p1, p2, p3) = Segment(i);
            int n = Math.Max(8, SampleCount(i) * 2);
            Vec2 prev = p0;
            for (int k = 1; k <= n; k++)
            {
                double t1 = (double)k / n;
                var cur = Eval(p0, p1, p2, p3, t1);
                // distance to the small chord prev..cur
                var ab = cur - prev;
                double len2 = ab.LengthSquared;
                double s = len2 < 1e-12 ? 0 : Math.Clamp(Vec2.Dot(p - prev, ab) / len2, 0, 1);
                double d = (prev + ab * s - p).Length;
                if (d < best)
                {
                    best = d;
                    bestSeg = i;
                    bestT = (k - 1 + s) / n;
                }
                prev = cur;
            }
        }
        if (bestSeg < 0) return (bestSeg, bestT, best);

        // The chord search finds the right spot, but maps it onto t only approximately (curves aren't evenly
        // parametrised); polish t with a few Newton steps on the squared distance.
        {
            var (p0, p1, p2, p3) = Segment(bestSeg);
            double t = bestT, bestD = (Eval(p0, p1, p2, p3, t) - p).Length;
            for (int it = 0; it < 8; it++)
            {
                var b = Eval(p0, p1, p2, p3, t) - p;
                var d1 = Derivative(p0, p1, p2, p3, t);
                var d2 = SecondDerivative(p0, p1, p2, p3, t);
                double f = Vec2.Dot(b, d1), fp = Vec2.Dot(d1, d1) + Vec2.Dot(b, d2);
                if (Math.Abs(fp) < 1e-12) break;
                double nt = Math.Clamp(t - f / fp, 0, 1);
                double nd = (Eval(p0, p1, p2, p3, nt) - p).Length;
                if (nd > bestD + 1e-12) break;
                bool done = Math.Abs(nt - t) < 1e-10;
                t = nt; bestD = nd;
                if (done) break;
            }
            bestT = t;
            best = bestD;
        }
        return (bestSeg, bestT, best);
    }

    private static Vec2 Derivative(Vec2 p0, Vec2 p1, Vec2 p2, Vec2 p3, double t)
    {
        double u = 1 - t;
        return (p1 - p0) * (3 * u * u) + (p2 - p1) * (6 * u * t) + (p3 - p2) * (3 * t * t);
    }

    private static Vec2 SecondDerivative(Vec2 p0, Vec2 p1, Vec2 p2, Vec2 p3, double t) =>
        (p2 - p1 * 2 + p0) * (6 * (1 - t)) + (p3 - p2 * 2 + p1) * (6 * t);

    /// <summary>
    /// Inserts a node on segment <paramref name="segment"/> at parameter <paramref name="t"/> without changing
    /// the shape (de Casteljau split). Returns the index of the new node.
    /// </summary>
    public int InsertNode(int segment, double t)
    {
        t = Math.Clamp(t, 0.001, 0.999);
        var (p0, p1, p2, p3) = Segment(segment);
        var a = Lerp(p0, p1, t); var b = Lerp(p1, p2, t); var c = Lerp(p2, p3, t);
        var d = Lerp(a, b, t); var e = Lerp(b, c, t);
        var m = Lerp(d, e, t);
        bool straight = p1 == p0 && p2 == p3;
        var startNode = Nodes[segment];
        var endNode = Nodes[(segment + 1) % Nodes.Count];
        BezierNode node;
        if (straight)
        {
            node = new BezierNode(m, NodeKind.Corner);
        }
        else
        {
            startNode.Out = a;
            endNode.In = c;
            node = new BezierNode(m, d, e, NodeKind.Smooth);
        }
        int index = segment + 1;
        Nodes.Insert(index, node);
        return index;
    }

    /// <summary>
    /// Removes node <paramref name="index"/>. For an interior node the two neighbouring segments are
    /// replaced by one curve fitted to their shape. Returns false if the path is now too short to keep.
    /// </summary>
    public bool DeleteNode(int index)
    {
        int n = Nodes.Count;
        bool interior = Closed || (index > 0 && index < n - 1);
        if (!interior || n <= 2)
        {
            Nodes.RemoveAt(index);
            if (Closed && Nodes.Count < 2) return false;
            if (Closed && Nodes.Count == 2) Closed = Nodes[0].Out != Nodes[0].Pos || Nodes[1].Out != Nodes[1].Pos;
            if (!Closed && Nodes.Count > 0)
            {
                // A free end has no use for an outer handle.
                Nodes[0].In = Nodes[0].Pos;
                Nodes[^1].Out = Nodes[^1].Pos;
            }
            return Nodes.Count >= 2;
        }

        int prevIdx = (index - 1 + n) % n, nextIdx = (index + 1) % n;
        var prev = Nodes[prevIdx];
        var next = Nodes[nextIdx];

        // Sample the two segments being merged.
        var samples = new List<Vec2>();
        foreach (int seg in new[] { prevIdx, index })
        {
            var (p0, p1, p2, p3) = Segment(seg);
            int s = Math.Max(8, SampleCount(seg));
            for (int k = samples.Count == 0 ? 0 : 1; k <= s; k++) samples.Add(Eval(p0, p1, p2, p3, (double)k / s));
        }
        bool bothStraight = IsStraight(prevIdx) && IsStraight(index);
        Nodes.RemoveAt(index);
        if (bothStraight) return true;

        Vec2 tan1 = (prev.Out - prev.Pos).Normalized();
        if (tan1.LengthSquared < 1e-12) tan1 = (samples[Math.Min(3, samples.Count - 1)] - samples[0]).Normalized();
        Vec2 tan2 = (next.In - next.Pos).Normalized();
        if (tan2.LengthSquared < 1e-12) tan2 = (samples[Math.Max(0, samples.Count - 4)] - samples[^1]).Normalized();
        var bez = BezierFitter.FitSingle(samples, tan1, tan2);
        prev.Out = bez.P1;
        next.In = bez.P2;
        return true;
    }

    /// <summary>Changes a node's kind. Making it smooth lines up (or creates) its handles.</summary>
    public void SetKind(int index, NodeKind kind)
    {
        var node = Nodes[index];
        node.Kind = kind;
        if (kind != NodeKind.Smooth) return;

        int n = Nodes.Count;
        bool hasPrev = Closed || index > 0, hasNext = Closed || index < n - 1;
        var inVec = node.Pos - node.In;
        var outVec = node.Out - node.Pos;
        double inLen = inVec.Length, outLen = outVec.Length;
        var prevPos = hasPrev ? Nodes[(index - 1 + n) % n].Pos : node.Pos;
        var nextPos = hasNext ? Nodes[(index + 1) % n].Pos : node.Pos;

        Vec2 dir;
        if (inLen > 1e-9 && outLen > 1e-9) dir = (inVec / inLen + outVec / outLen).Normalized();
        else if (outLen > 1e-9) dir = outVec / outLen;
        else if (inLen > 1e-9) dir = inVec / inLen;
        else dir = (nextPos - prevPos).Normalized();
        if (dir.LengthSquared < 1e-12) return;

        if (hasPrev) node.In = node.Pos - dir * (inLen > 1e-9 ? inLen : Vec2.Distance(node.Pos, prevPos) / 3);
        if (hasNext) node.Out = node.Pos + dir * (outLen > 1e-9 ? outLen : Vec2.Distance(node.Pos, nextPos) / 3);
    }

    /// <summary>
    /// Moves one handle of a node. On a smooth node the opposite handle turns with it (keeping its own
    /// length); pass <paramref name="independent"/> to break that link, which makes the node a corner.
    /// </summary>
    public void MoveHandle(int index, bool outHandle, Vec2 to, bool independent)
    {
        var node = Nodes[index];
        if (outHandle) node.Out = to; else node.In = to;
        if (independent)
        {
            node.Kind = NodeKind.Corner;
            return;
        }
        if (node.Kind != NodeKind.Smooth) return;
        var moved = (to - node.Pos);
        if (moved.LengthSquared < 1e-12) return;
        var dir = moved.Normalized();
        if (outHandle)
        {
            double len = Vec2.Distance(node.In, node.Pos);
            if (len > 1e-9) node.In = node.Pos - dir * len;
        }
        else
        {
            double len = Vec2.Distance(node.Out, node.Pos);
            if (len > 1e-9) node.Out = node.Pos - dir * len;
        }
    }

    private static Vec2 Lerp(Vec2 a, Vec2 b, double t) => a + (b - a) * t;
}
