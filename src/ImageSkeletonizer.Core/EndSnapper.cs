namespace ImageSkeletonizer.Core;

/// <summary>What happens to a loose line end that is close to another line.</summary>
public enum EndSnapKind
{
    /// <summary>The end moves onto the other line's curve; both stay separate cuts.</summary>
    Attach,
    /// <summary>The end meets another line's end: the end moves there and the two lines become one cut.</summary>
    Join,
    /// <summary>The end meets the other end of its own line: the line becomes a closed loop.</summary>
    Close,
    /// <summary>Not a move: two lines whose ends already meet (and nothing else ends there) become one cut.</summary>
    Combine,
    /// <summary>
    /// Not a move: a short line removed because, after a junction moved, it only doubled another line (or shrank to
    /// nothing). <see cref="EndSnap.From"/> marks where it was.
    /// </summary>
    Removed,
}

/// <summary>
/// One join planned by <see cref="EndSnapper.FindJoins"/>: two lines meeting at <see cref="At"/> become one cut.
/// <see cref="Through"/> is a short stretch of the resulting line around the joint (for previews); <see cref="Turn"/>
/// the change of direction there, in degrees.
/// </summary>
public sealed record EndJoin(Vec2 At, Vec2[] Through, double Turn);

/// <summary>One end move: a loose end at <see cref="From"/> goes to <see cref="To"/>.</summary>
public sealed record EndSnap(Vec2 From, Vec2 To, double Distance, EndSnapKind Kind);

/// <summary>
/// Closes small gaps the tracing leaves where a line runs into another one: each loose end (the first or last node of
/// an open path) that is within a given distance of another line is moved onto the closest line. Ends that meet
/// another line's end are joined into one cut; an end that meets the other end of its own line closes it.
/// </summary>
public static class EndSnapper
{
    /// <summary>Ends nearer than this (px) are treated as already touching (far below what a cutter resolves).</summary>
    private const double Touching = 0.25;

    /// <summary>Snapping one end can bring others into reach, so passes repeat until nothing moves (up to this many).</summary>
    private const int MaxPasses = 3;

    /// <summary>
    /// The moves <see cref="Apply"/> would make, without changing <paramref name="paths"/> (it runs on a copy, so the
    /// preview matches exactly).
    /// </summary>
    public static List<EndSnap> Find(IReadOnlyList<BezierPath> paths, double maxDistance) =>
        Run(paths.Select(p => p.Clone()).ToList(), maxDistance);

    /// <summary>
    /// Moves every loose end within <paramref name="maxDistance"/> of another line onto the closest line, changing
    /// <paramref name="paths"/> in place. Returns the moves made.
    /// </summary>
    public static List<EndSnap> Apply(List<BezierPath> paths, double maxDistance) => Run(paths, maxDistance);

    /// <summary>
    /// Ends are handled one at a time, nearest gap first, each against the lines as they are by then, so two ends that
    /// are near each other meet instead of swapping places.
    /// </summary>
    private static List<EndSnap> Run(List<BezierPath> paths, double maxDistance)
    {
        var moves = new List<EndSnap>();
        if (maxDistance <= 0 || paths.Count == 0) return moves;
        // Lines that already meet end to end become one first, so snapping sees how things really connect.
        CombineMeetingEnds(paths, moves);
        var moved = new HashSet<BezierNode>(ReferenceEqualityComparer.Instance); // each end moves at most once
        var attached = new List<(BezierNode End, BezierNode OnTarget)>();
        for (int pass = 0; pass < MaxPasses; pass++)
        {
            int before = moves.Count(m => m.Kind != EndSnapKind.Combine);
            RunPass(paths, maxDistance, moves, moved, attached);
            if (moves.Count(m => m.Kind != EndSnapKind.Combine) == before) break;
        }
        Settle(paths, attached, maxDistance);
        CombineMeetingEnds(paths, moves);
        return moves;
    }

    /// <summary>
    /// An end attached to a line slips off it again when that line's own end is moved afterwards (that reshapes its
    /// last curve). Put such ends back onto their line; a few rounds settle chains of these.
    /// </summary>
    private static void Settle(List<BezierPath> paths, List<(BezierNode End, BezierNode OnTarget)> attached, double maxDistance)
    {
        if (attached.Count == 0) return;
        for (int round = 0; round < 4; round++)
        {
            var owner = new Dictionary<BezierNode, BezierPath>(ReferenceEqualityComparer.Instance);
            foreach (var p in paths) foreach (var n in p.Nodes) owner[n] = p;
            bool any = false;
            foreach (var (end, onTarget) in attached)
            {
                if (!owner.TryGetValue(end, out var p) || !owner.TryGetValue(onTarget, out var q) || ReferenceEquals(p, q)) continue;
                if (p.Closed || !(ReferenceEquals(p.Nodes[0], end) || ReferenceEquals(p.Nodes[^1], end))) continue;
                var (seg, t, d) = q.Nearest(end.Pos);
                if (d < 1e-4 || d > maxDistance) continue;
                var (p0, p1, p2, p3) = q.Segment(seg);
                end.MoveBy(BezierPath.Eval(p0, p1, p2, p3, t) - end.Pos);
                any = true;
            }
            if (!any) break;
        }
    }

    private static void RunPass(List<BezierPath> paths, double maxDistance, List<EndSnap> moves, HashSet<BezierNode> moved,
        List<(BezierNode End, BezierNode OnTarget)> attached)
    {

        var shapes = new Dictionary<BezierPath, Shape>(ReferenceEqualityComparer.Instance);
        Shape ShapeOf(BezierPath p)
        {
            if (!shapes.TryGetValue(p, out var sh)) shapes[p] = sh = new Shape(p, maxDistance);
            return sh;
        }

        // Order of work: nearest gap first, as measured at the start.
        var queue = new List<(BezierNode Node, double Distance)>();
        foreach (var p in paths)
        {
            if (p.Closed || p.Nodes.Count < 2) continue;
            foreach (bool atLast in new[] { false, true })
            {
                if (moved.Contains(atLast ? p.Nodes[^1] : p.Nodes[0])) continue;
                var best = Best(paths, p, atLast, maxDistance, ShapeOf);
                if (best != null) queue.Add((atLast ? p.Nodes[^1] : p.Nodes[0], best.Value.Distance));
            }
        }
        queue.Sort((a, b) => a.Distance.CompareTo(b.Distance));

        foreach (var (node, _) in queue)
        {
            var p = Owner(paths, node);
            if (p == null || p.Closed) continue; // joined away, or closed by an earlier move
            bool atLast = ReferenceEquals(p.Nodes[^1], node);
            if (moved.Contains(node)) continue; // moved along with its junction
            var c = Best(paths, p, atLast, maxDistance, ShapeOf);
            if (c is not { } snap) continue; // an earlier move already closed this gap
            var from = node.Pos;

            if (snap.Group.Count > 1)
            {
                // A loose junction: every end meeting here moves together, so the lines stay connected. (Lines aren't
                // merged into one cut: with three or more meeting there's no single way to do it.)
                var target = snap.Kind == EndSnapKind.Attach ? snap.To
                    : (snap.TargetAtLast ? snap.Target.Nodes[^1].Pos : snap.Target.Nodes[0].Pos);
                foreach (var (gp, gLast) in snap.Group)
                {
                    var n = gLast ? gp.Nodes[^1] : gp.Nodes[0];
                    if (moved.Contains(n)) continue;
                    var f = n.Pos;
                    n.MoveBy(target - n.Pos);
                    n.Kind = NodeKind.Corner;
                    moved.Add(n);
                    shapes.Remove(gp);
                    if (snap.Kind == EndSnapKind.Attach) attached.Add((n, snap.Target.Nodes[0]));
                    moves.Add(new EndSnap(f, n.Pos, Vec2.Distance(f, n.Pos), EndSnapKind.Attach));
                }
                // Moving a junction onto a nearby one can leave a short line that now just doubles another line
                // between the same two points (or has shrunk to nothing): it would be cut twice, so drop it.
                foreach (var (gp, _) in snap.Group)
                    if (RemoveIfRedundant(paths, gp, maxDistance, shapes) is { } gone)
                    {
                        var f = gone.Flatten();
                        var mid = f[f.Count / 2];
                        moves.Add(new EndSnap(mid, mid, 0, EndSnapKind.Removed));
                    }
                continue;
            }

            if (snap.Kind == EndSnapKind.Attach)
            {
                node.MoveBy(snap.To - node.Pos);
                node.Kind = NodeKind.Corner;
                shapes.Remove(p);
                attached.Add((node, snap.Target.Nodes[0])); // any node identifies the target line, even after joins
            }
            else
            {
                var q = snap.Target;
                var theirs = snap.TargetAtLast ? q.Nodes[^1] : q.Nodes[0];
                node.MoveBy(theirs.Pos - node.Pos);
                moved.Add(theirs);
                JoinEnds(paths, node, theirs);
                shapes.Remove(p);
                shapes.Remove(q);
            }
            moved.Add(node);
            moves.Add(new EndSnap(from, node.Pos, snap.Distance, snap.Kind));
        }
    }

    private readonly record struct Candidate(Vec2 To, double Distance, EndSnapKind Kind, BezierPath Target, bool TargetAtLast)
    {
        /// <summary>All line ends meeting at this end's spot (just this end if it is on its own).</summary>
        public List<(BezierPath Path, bool AtLast)> Group { get; init; } = new();
    }

    /// <summary>Line ends that sit at <paramref name="end"/> (within <see cref="Touching"/>), e.g. a junction.</summary>
    private static List<(BezierPath Path, bool AtLast)> EndsAt(List<BezierPath> paths, Vec2 end)
    {
        var group = new List<(BezierPath, bool)>();
        foreach (var q in paths)
        {
            if (q.Closed || q.Nodes.Count < 2) continue;
            if (Vec2.Distance(q.Nodes[0].Pos, end) <= Touching) group.Add((q, false));
            if (Vec2.Distance(q.Nodes[^1].Pos, end) <= Touching) group.Add((q, true));
        }
        return group;
    }

    /// <summary>The closest line for one end of <paramref name="p"/>, or null if none is within reach.</summary>
    private static Candidate? Best(List<BezierPath> paths, BezierPath p, bool atLast, double maxDistance, Func<BezierPath, Shape> shapeOf)
    {
        var end = atLast ? p.Nodes[^1].Pos : p.Nodes[0].Pos;
        // Ends that meet here (a junction) count as one loose end as long as they only touch each other: the
        // whole junction moves.
        var group = EndsAt(paths, end);
        if (group.Count == 0) group.Add((p, atLast));

        // Lines already connected to this spot, a short way along: snapping onto those would only short-circuit a
        // shape that's already joined up (e.g. the two forks of a crossing linked through a third point).
        var connected = Connected(paths, group, end, Math.Max(4 * maxDistance, 12), shapeOf);

        Candidate? best = null;
        foreach (var q in paths)
        {
            var t = shapeOf(q);
            if (!t.IsTarget || !t.Inflated.Contains(end)) continue;
            connected.TryGetValue(q, out var skip);
            bool inGroup = group.Any(g => ReferenceEquals(g.Path, q));
            var c = Nearest(end, t, maxDistance, skip, inGroup, ReferenceEquals(p, q) && group.Count == 1);
            if (c == null) continue;
            if (c.Value.Distance <= Touching) return null; // already touching a line: leave it where it is
            if (best == null || c.Value.Distance < best.Value.Distance) best = c;
        }
        return best is { } b ? b with { Group = group } : null;
    }

    /// <summary>
    /// For each line reachable from <paramref name="spot"/> by following lines for up to <paramref name="budget"/> px
    /// (through their ends, and through points where a line ends on another), the stretches of it within that reach,
    /// as distances along the line.
    /// </summary>
    private static Dictionary<BezierPath, List<(double A0, double A1)>> Connected(List<BezierPath> paths,
        List<(BezierPath Path, bool AtLast)> group, Vec2 spot, double budget, Func<BezierPath, Shape> shapeOf)
    {
        var result = new Dictionary<BezierPath, List<(double, double)>>(ReferenceEqualityComparer.Instance);
        void Mark(BezierPath q, double a0, double a1)
        {
            if (!result.TryGetValue(q, out var l)) result[q] = l = new List<(double, double)>();
            l.Add((a0, a1));
        }

        var queue = new Queue<(Vec2 At, double Left, bool Root)>();
        var seen = new List<(Vec2 At, double Left)>();
        queue.Enqueue((spot, budget, true));
        int steps = 0;
        while (queue.Count > 0 && steps++ < 64)
        {
            var (at, left, root) = queue.Dequeue();
            if (seen.Any(v => Vec2.Distance(v.At, at) <= Touching && v.Left >= left)) continue;
            seen.Add((at, left));
            foreach (var q in paths)
            {
                if (q.Closed || q.Nodes.Count < 2) continue;
                var t = shapeOf(q);
                if (!t.Inflated.Contains(at)) continue;
                double len = t.TotalLength;
                bool startHere = Vec2.Distance(q.Nodes[0].Pos, at) <= Touching;
                bool endHere = Vec2.Distance(q.Nodes[^1].Pos, at) <= Touching;
                if (root && !group.Any(g => ReferenceEquals(g.Path, q)))
                {
                    // From the snapping spot itself, only its own lines count (touching anything else means it
                    // isn't loose; the caller sees that as a zero distance).
                    continue;
                }
                if (startHere)
                {
                    Mark(q, 0, left);
                    if (len < left) queue.Enqueue((q.Nodes[^1].Pos, left - len, false));
                }
                if (endHere)
                {
                    Mark(q, len - left, len);
                    if (len < left) queue.Enqueue((q.Nodes[0].Pos, left - len, false));
                }
                if (!startHere && !endHere && !root)
                {
                    // A line passing through this point (another line ends on it).
                    double d = DistanceToPolyline(t, at, null, out _, out double s0);
                    if (d > Touching) continue;
                    Mark(q, s0 - left, s0 + left);
                    if (s0 < left) queue.Enqueue((q.Nodes[0].Pos, left - s0, false));
                    if (len - s0 < left) queue.Enqueue((q.Nodes[^1].Pos, left - (len - s0), false));
                }
            }
        }
        return result;
    }

    /// <param name="skip">Stretches of this line to ignore (connected to the snapping spot already).</param>
    /// <param name="inGroup">This line ends at the snapping spot.</param>
    /// <param name="mayClose">The snapping end is this line's own, on its own: meeting its other end closes it.</param>
    private static Candidate? Nearest(Vec2 end, Shape t, double maxDistance, List<(double A0, double A1)>? skip, bool inGroup, bool mayClose)
    {
        var q = t.Path;
        double d = DistanceToPolyline(t, end, skip, out var onPoly, out double along);
        if (d > maxDistance) return null;

        // Meeting another line near one of its ends goes to that end (rather than just beside it, which leaves two
        // ends tangled up together). "Near" = within 2 × the snap distance along the line.
        if (!q.Closed)
        {
            foreach (bool tLast in new[] { false, true })
            {
                double endAt = tLast ? t.TotalLength : 0;
                if (skip != null && skip.Any(iv => endAt >= iv.A0 - 1e-9 && endAt <= iv.A1 + 1e-9)) continue; // connected already
                double fromThatEnd = tLast ? t.TotalLength - along : along;
                var e = tLast ? q.Nodes[^1].Pos : q.Nodes[0].Pos;
                double de = Vec2.Distance(end, e);
                if (fromThatEnd <= 2 * maxDistance && de <= maxDistance)
                {
                    if (inGroup && !mayClose) return null; // a junction reaching round to its own line's other end
                    return new Candidate(e, de, inGroup ? EndSnapKind.Close : EndSnapKind.Join, q, tLast);
                }
            }
        }

        if (d <= Touching) return new Candidate(onPoly, d, EndSnapKind.Attach, q, false); // touching (caller leaves it)
        var to = onPoly;
        if (skip == null)
        {
            // Land exactly on the curve, not on its polyline approximation.
            var (seg, tt, _) = q.Nearest(end);
            var (p0, p1, p2, p3) = q.Segment(seg);
            to = BezierPath.Eval(p0, p1, p2, p3, tt);
            d = Vec2.Distance(end, to);
            if (d > maxDistance + 0.5) return null;
        }
        return new Candidate(to, d, EndSnapKind.Attach, q, false);
    }

    private static double DistanceToPolyline(Shape t, Vec2 p, List<(double A0, double A1)>? skip, out Vec2 closest, out double along)
    {
        double best = double.MaxValue;
        closest = p;
        along = 0;
        var pts = t.Points;
        for (int i = 1; i < pts.Count; i++)
        {
            double a0 = t.Cumulative[i - 1], a1 = t.Cumulative[i];
            var s0 = pts[i - 1];
            var s1 = pts[i];
            if (skip != null)
            {
                // Trim the part of this little segment that lies in a skipped stretch (they start at an end, or are
                // centred on a point, so a segment loses at most its start or its end).
                double lo = a0, hi = a1;
                foreach (var iv in skip)
                {
                    if (iv.A0 <= lo + 1e-9 && iv.A1 > lo) lo = Math.Max(lo, iv.A1);
                    if (iv.A1 >= hi - 1e-9 && iv.A0 < hi) hi = Math.Min(hi, iv.A0);
                }
                if (hi - lo <= 1e-9) continue;
                double len = a1 - a0;
                if (len > 1e-12)
                {
                    var dir = s1 - s0;
                    (s0, s1) = (pts[i - 1] + dir * ((lo - a0) / len), pts[i - 1] + dir * ((hi - a0) / len));
                }
                a0 = lo;
            }
            var c = ClosestOnSegment(s0, s1, p);
            double d = Vec2.Distance(c, p);
            if (d < best) { best = d; closest = c; along = a0 + Vec2.Distance(s0, c); }
        }
        return best;
    }

    private sealed class Shape
    {
        public Shape(BezierPath p, double d)
        {
            Path = p;
            Points = p.Flatten();
            Cumulative = new double[Points.Count];
            for (int i = 1; i < Points.Count; i++) Cumulative[i] = Cumulative[i - 1] + Vec2.Distance(Points[i - 1], Points[i]);
            double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
            foreach (var q in Points)
            {
                minX = Math.Min(minX, q.X); minY = Math.Min(minY, q.Y);
                maxX = Math.Max(maxX, q.X); maxY = Math.Max(maxY, q.Y);
            }
            Inflated = new Box(minX - d, minY - d, maxX + d, maxY + d);
            // Small closed shapes are cut-out dots (eyes, nostrils): never pull lines onto them.
            double diag = Math.Sqrt((maxX - minX) * (maxX - minX) + (maxY - minY) * (maxY - minY));
            IsTarget = Points.Count >= 2 && !(p.Closed && diag < Math.Max(4 * d, 12));
        }

        public BezierPath Path { get; }
        public List<Vec2> Points { get; }
        public double[] Cumulative { get; }
        public double TotalLength => Cumulative.Length == 0 ? 0 : Cumulative[^1];
        public Box Inflated { get; }
        public bool IsTarget { get; }
    }

    private readonly record struct Box(double MinX, double MinY, double MaxX, double MaxY)
    {
        public bool Contains(Vec2 p) => p.X >= MinX && p.X <= MaxX && p.Y >= MinY && p.Y <= MaxY;
    }

    private static Vec2 ClosestOnSegment(Vec2 a, Vec2 b, Vec2 p)
    {
        var ab = b - a;
        double len2 = ab.LengthSquared;
        if (len2 < 1e-12) return a;
        double t = Math.Clamp(((p.X - a.X) * ab.X + (p.Y - a.Y) * ab.Y) / len2, 0, 1);
        return a + ab * t;
    }

    // ------------------------------------------------------------------------------------------- bookkeeping

    private static BezierPath? RemoveIfRedundant(List<BezierPath> paths, BezierPath p, double maxDistance, Dictionary<BezierPath, Shape> shapes)
    {
        if (p.Closed || !paths.Contains(p)) return null;
        double len = p.Length;
        if (Vec2.Distance(p.Start, p.End) <= Touching && len < 4 * maxDistance)
        {
            paths.Remove(p); // a little loop left where a link between two junctions collapsed
            shapes.Remove(p);
            return p;
        }
        foreach (var r in paths)
        {
            if (ReferenceEquals(r, p) || r.Closed || r.Nodes.Count < 2) continue;
            bool sameEnds = (Vec2.Distance(p.Start, r.Start) <= Touching && Vec2.Distance(p.End, r.End) <= Touching)
                         || (Vec2.Distance(p.Start, r.End) <= Touching && Vec2.Distance(p.End, r.Start) <= Touching);
            if (!sameEnds) continue;
            // Same two end points; a duplicate if it never strays more than the snap distance from the other.
            if (p.Flatten().Max(q => r.Nearest(q).Distance) > maxDistance) continue;
            // Keep a line the user drew over a traced one.
            var drop = p.UserAdded && !r.UserAdded ? r : p;
            paths.Remove(drop);
            shapes.Remove(drop);
            return drop;
        }
        return null;
    }

    /// <summary>Reverses the direction of a node list in place (keeping the node objects).</summary>
    private static void ReverseInPlace(List<BezierNode> nodes)
    {
        nodes.Reverse();
        foreach (var n in nodes) (n.In, n.Out) = (n.Out, n.In);
    }

    // ------------------------------------------------------------------------------------------- planning

    /// <summary>
    /// Makes one cut of the two lines whose ends are <paramref name="a"/> and <paramref name="b"/> (which must already be
    /// at the same spot): the ends become one corner node. Two ends of the same line close it. Returns the resulting
    /// line, or null if the ends don't belong to open lines in <paramref name="paths"/>.
    /// </summary>
    public static BezierPath? JoinEnds(List<BezierPath> paths, BezierNode a, BezierNode b)
    {
        var p = Owner(paths, a);
        var q = Owner(paths, b);
        if (p == null || q == null || p.Closed || q.Closed || ReferenceEquals(a, b)) return null;
        if (ReferenceEquals(p, q))
        {
            if (p.Nodes.Count < 3) return null;
            if (!ReferenceEquals(p.Nodes[^1], a)) ReverseInPlace(p.Nodes); // a last, b first
            p.Nodes[0].In = a.In;
            p.Nodes[0].Kind = NodeKind.Corner;
            p.Nodes.RemoveAt(p.Nodes.Count - 1);
            p.Closed = true;
            return p;
        }
        var head = p.Nodes;
        var tail = q.Nodes;
        if (!ReferenceEquals(head[^1], a)) ReverseInPlace(head);
        if (!ReferenceEquals(tail[0], b)) ReverseInPlace(tail);
        var nodes = new List<BezierNode>(head);
        PathOps.Join(nodes, tail);
        nodes[0].In = nodes[0].Pos;
        nodes[^1].Out = nodes[^1].Pos;
        var joined = new BezierPath(nodes, false) { UserAdded = p.UserAdded && q.UserAdded };
        int at = Math.Min(paths.IndexOf(p), paths.IndexOf(q));
        paths.Remove(p);
        paths.Remove(q);
        paths.Insert(Math.Clamp(at, 0, paths.Count), joined);
        return joined;
    }

    /// <summary>
    /// Where exactly two line ends meet (and nothing else ends there), the two lines are really one: make them one cut.
    /// </summary>
    private static void CombineMeetingEnds(List<BezierPath> paths, List<EndSnap> moves)
    {
        var ends = new List<(BezierNode Node, Vec2 Pos)>();
        foreach (var p in paths)
        {
            if (p.Closed || p.Nodes.Count < 2) continue;
            ends.Add((p.Nodes[0], p.Nodes[0].Pos));
            ends.Add((p.Nodes[^1], p.Nodes[^1].Pos));
        }
        // Group the ends by position (a coarse grid, then exact distance).
        var grid = new Dictionary<(long, long), List<int>>();
        for (int i = 0; i < ends.Count; i++)
        {
            var k = ((long)Math.Floor(ends[i].Pos.X), (long)Math.Floor(ends[i].Pos.Y));
            if (!grid.TryGetValue(k, out var l)) grid[k] = l = new List<int>();
            l.Add(i);
        }
        var done = new bool[ends.Count];
        for (int i = 0; i < ends.Count; i++)
        {
            if (done[i]) continue;
            var here = new List<int>();
            var (cx, cy) = ((long)Math.Floor(ends[i].Pos.X), (long)Math.Floor(ends[i].Pos.Y));
            for (long gx = cx - 1; gx <= cx + 1; gx++)
                for (long gy = cy - 1; gy <= cy + 1; gy++)
                    if (grid.TryGetValue((gx, gy), out var l))
                        foreach (int j in l)
                            if (Vec2.Distance(ends[i].Pos, ends[j].Pos) <= Touching) here.Add(j);
            foreach (int j in here) done[j] = true;
            if (here.Count != 2) continue;
            var a = ends[here[0]].Node;
            var b = ends[here[1]].Node;
            var pa = Owner(paths, a);
            // A line whose two ends touch is only closed if it's a real loop, not a crumb.
            if (pa != null && ReferenceEquals(pa, Owner(paths, b)) && pa.Length < 4) continue;
            if (JoinEnds(paths, a, b) != null)
                moves.Add(new EndSnap(ends[i].Pos, ends[i].Pos, 0, EndSnapKind.Combine));
        }
    }

    /// <summary>
    /// Joins <paramref name="p"/> through its ends: at each end where other lines end too, it is joined with the one
    /// that continues it most smoothly. Returns the resulting line (p itself if nothing joined).
    /// </summary>
    public static BezierPath JoinAtEnds(List<BezierPath> paths, BezierPath p)
    {
        if (p.Closed || p.Nodes.Count < 2) return p;
        var ends = new[] { p.Nodes[0], p.Nodes[^1] };
        RunJoins(paths, ends);
        return Owner(paths, ends[0]) ?? Owner(paths, ends[1]) ?? p;
    }

    /// <summary>
    /// Joins the line ending at <paramref name="endNode"/> with the line, among those ending at the same spot, that
    /// continues it most smoothly. Returns the joined line, or null if no other line ends there.
    /// </summary>
    public static BezierPath? JoinAtEnd(List<BezierPath> paths, BezierNode endNode)
    {
        var joins = RunJoins(paths, new[] { endNode });
        if (joins.Count == 0) return null;
        var at = joins[0].At;
        return paths.FirstOrDefault(x => x.Nodes.Any(n => Vec2.Distance(n.Pos, at) <= Touching) && !x.Closed)
            ?? paths.FirstOrDefault(x => x.Nodes.Any(n => Vec2.Distance(n.Pos, at) <= Touching));
    }

    /// <summary>
    /// The joins <see cref="JoinAllAtEnds"/> (or, with <paramref name="only"/>, the joins of just those ends) would make,
    /// without changing <paramref name="paths"/>.
    /// </summary>
    public static List<EndJoin> FindJoins(IReadOnlyList<BezierPath> paths, IEnumerable<BezierNode>? only = null)
    {
        // Work on a copy; map the chosen end nodes to their copies.
        var map = new Dictionary<BezierNode, BezierNode>(ReferenceEqualityComparer.Instance);
        var copy = new List<BezierPath>(paths.Count);
        foreach (var p in paths)
        {
            var c = p.Clone();
            for (int i = 0; i < p.Nodes.Count && i < c.Nodes.Count; i++) map[p.Nodes[i]] = c.Nodes[i];
            copy.Add(c);
        }
        var onlyCopies = only?.Select(n => map.TryGetValue(n, out var c) ? c : n).ToList();
        return RunJoins(copy, onlyCopies);
    }

    /// <summary>
    /// Everywhere two or more line ends meet, joins them in pairs into single cuts, smoothest continuation first
    /// (e.g. at a T where three lines end, the two that line up best become one line and the third stays
    /// separate). Returns the joins made.
    /// </summary>
    public static List<EndJoin> JoinAllAtEnds(List<BezierPath> paths) => RunJoins(paths, null);

    /// <summary>The joins of only these ends (each with its smoothest partner).</summary>
    public static List<EndJoin> JoinEndsOf(List<BezierPath> paths, IEnumerable<BezierNode> ends) => RunJoins(paths, ends.ToList());

    private static List<EndJoin> RunJoins(List<BezierPath> paths, IReadOnlyCollection<BezierNode>? only)
    {
        var result = new List<EndJoin>();
        var allowed = only == null ? null : new HashSet<BezierNode>(only, ReferenceEqualityComparer.Instance);

        // Every open line's ends, grouped by where they are.
        var ends = new List<(BezierNode Node, BezierPath Path, bool Last)>();
        foreach (var p in paths)
        {
            if (p.Closed || p.Nodes.Count < 2) continue;
            ends.Add((p.Nodes[0], p, false));
            ends.Add((p.Nodes[^1], p, true));
        }
        var grid = new Dictionary<(long, long), List<int>>();
        for (int i = 0; i < ends.Count; i++)
        {
            var k = ((long)Math.Floor(ends[i].Node.Pos.X), (long)Math.Floor(ends[i].Node.Pos.Y));
            if (!grid.TryGetValue(k, out var l)) grid[k] = l = new List<int>();
            l.Add(i);
        }

        // Plan every spot first (on the geometry as it is), then join.
        var plans = new List<(BezierNode A, BezierNode B, EndJoin Join)>();
        var grouped = new bool[ends.Count];
        for (int i = 0; i < ends.Count; i++)
        {
            if (grouped[i]) continue;
            var at = ends[i].Node.Pos;
            var here = new List<int>();
            var (cx, cy) = ((long)Math.Floor(at.X), (long)Math.Floor(at.Y));
            for (long gx = cx - 1; gx <= cx + 1; gx++)
                for (long gy = cy - 1; gy <= cy + 1; gy++)
                    if (grid.TryGetValue((gx, gy), out var l))
                        foreach (int j in l)
                            if (!grouped[j] && Vec2.Distance(at, ends[j].Node.Pos) <= Touching) here.Add(j);
            foreach (int j in here) grouped[j] = true;
            if (here.Count < 2) continue;
            if (allowed != null && !here.Any(j => allowed.Contains(ends[j].Node))) continue;

            // Each end's direction leaving the spot, and a short stretch of its line to show in the preview.
            var leave = here.ToDictionary(j => j, j => PointAlong(ends[j].Path, ends[j].Last, 4) - at);
            var pairs = new List<(int A, int B, double Turn)>();
            for (int x = 0; x < here.Count; x++)
                for (int y = x + 1; y < here.Count; y++)
                {
                    int a = here[x], b = here[y];
                    if (allowed != null && !allowed.Contains(ends[a].Node) && !allowed.Contains(ends[b].Node)) continue;
                    // The two ends of one line: only a real loop is closed, not a crumb.
                    if (ReferenceEquals(ends[a].Path, ends[b].Path) && ends[a].Path.Length < 4) continue;
                    // Arriving along a and carrying on along b: the change of direction.
                    pairs.Add((a, b, Angle(-1 * leave[a], leave[b])));
                }
            var used = new HashSet<int>();
            foreach (var (a, b, turn) in pairs.OrderBy(x => x.Turn))
            {
                if (used.Contains(a) || used.Contains(b)) continue;
                used.Add(a);
                used.Add(b);
                // The joined line around the joint: back along a, then on along b (following their curves).
                var sa = StretchAlong(ends[a].Path, ends[a].Last, 12);
                sa.Reverse();
                var through = sa.Concat(StretchAlong(ends[b].Path, ends[b].Last, 12).Skip(1)).ToArray();
                plans.Add((ends[a].Node, ends[b].Node, new EndJoin(at, through, turn)));
            }
        }

        foreach (var (a, b, join) in plans)
            if (JoinEnds(paths, a, b) != null) result.Add(join);
        return result;
    }

    /// <summary>How many other line ends sit at the spot of <paramref name="endNode"/> (an end of an open line).</summary>
    public static int OtherEndsAt(IReadOnlyList<BezierPath> paths, BezierNode endNode)
    {
        int n = 0;
        foreach (var q in paths)
        {
            if (q.Closed || q.Nodes.Count < 2) continue;
            if (!ReferenceEquals(q.Nodes[0], endNode) && Vec2.Distance(q.Nodes[0].Pos, endNode.Pos) <= Touching) n++;
            if (!ReferenceEquals(q.Nodes[^1], endNode) && Vec2.Distance(q.Nodes[^1].Pos, endNode.Pos) <= Touching) n++;
        }
        return n;
    }

    /// <summary>The first <paramref name="distance"/> px of a line from one of its ends, as points (starting at the end).</summary>
    private static List<Vec2> StretchAlong(BezierPath p, bool fromLast, double distance)
    {
        var pts = p.Flatten();
        if (fromLast) pts.Reverse();
        var outPts = new List<Vec2> { pts[0] };
        double walked = 0;
        for (int i = 1; i < pts.Count; i++)
        {
            double seg = Vec2.Distance(pts[i - 1], pts[i]);
            if (walked + seg >= distance && seg > 0)
            {
                outPts.Add(pts[i - 1] + (pts[i] - pts[i - 1]) * ((distance - walked) / seg));
                return outPts;
            }
            walked += seg;
            outPts.Add(pts[i]);
        }
        return outPts;
    }

    /// <summary>The point <paramref name="distance"/> px along a line from one of its ends (or its far end if shorter).</summary>
    private static Vec2 PointAlong(BezierPath p, bool fromLast, double distance)
    {
        var pts = p.Flatten();
        if (fromLast) pts.Reverse();
        double walked = 0;
        for (int i = 1; i < pts.Count; i++)
        {
            double seg = Vec2.Distance(pts[i - 1], pts[i]);
            if (walked + seg >= distance && seg > 0) return pts[i - 1] + (pts[i] - pts[i - 1]) * ((distance - walked) / seg);
            walked += seg;
        }
        return pts[^1];
    }

    private static double Angle(Vec2 a, Vec2 b)
    {
        double la = a.Length, lb = b.Length;
        if (la < 1e-9 || lb < 1e-9) return 180;
        return Math.Acos(Math.Clamp(Vec2.Dot(a, b) / (la * lb), -1, 1)) * 180 / Math.PI;
    }

    private static BezierPath? Owner(List<BezierPath> paths, BezierNode n)
    {
        foreach (var p in paths)
            if (p.Nodes.Count > 0 && (ReferenceEquals(p.Nodes[0], n) || ReferenceEquals(p.Nodes[^1], n))) return p;
        return null;
    }
}
