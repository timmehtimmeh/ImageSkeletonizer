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
    /// <summary>
    /// Not a move: a short line removed because, after a junction moved, it only doubled another line (or shrank to
    /// nothing). <see cref="EndSnap.From"/> marks where it was.
    /// </summary>
    Removed,
}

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
        var moved = new HashSet<BezierNode>(ReferenceEqualityComparer.Instance); // each end moves at most once
        var attached = new List<(BezierNode End, BezierNode OnTarget)>();
        for (int pass = 0; pass < MaxPasses; pass++)
        {
            int before = moves.Count;
            RunPass(paths, maxDistance, moves, moved, attached);
            if (moves.Count == before) break;
        }
        Settle(paths, attached, maxDistance);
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
                if (ReferenceEquals(p, q))
                {
                    // Close the loop: the two ends become one corner node.
                    if (!ReferenceEquals(p.Nodes[^1], node)) ReverseInPlace(p.Nodes);
                    p.Nodes[0].In = node.In;
                    p.Nodes[0].Kind = NodeKind.Corner;
                    p.Nodes.RemoveAt(p.Nodes.Count - 1);
                    p.Closed = true;
                    shapes.Remove(p);
                }
                else
                {
                    // Join: this end last in head, theirs first in tail; they become one corner node.
                    var head = p.Nodes;
                    var tail = q.Nodes;
                    if (!ReferenceEquals(head[^1], node)) ReverseInPlace(head);
                    if (!ReferenceEquals(tail[0], theirs)) ReverseInPlace(tail);
                    var nodes = new List<BezierNode>(head);
                    PathOps.Join(nodes, tail);
                    nodes[0].In = nodes[0].Pos;
                    nodes[^1].Out = nodes[^1].Pos;
                    var joined = new BezierPath(nodes, false) { UserAdded = p.UserAdded && q.UserAdded };
                    int at = Math.Min(paths.IndexOf(p), paths.IndexOf(q));
                    paths.Remove(p);
                    paths.Remove(q);
                    paths.Insert(Math.Clamp(at, 0, paths.Count), joined);
                    shapes.Remove(p);
                    shapes.Remove(q);
                }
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
        // whole junction moves. Each of those lines is ignored near this spot (it starts here).
        var group = EndsAt(paths, end);
        if (group.Count == 0) group.Add((p, atLast));
        Candidate? best = null;
        foreach (var q in paths)
        {
            var t = shapeOf(q);
            if (!t.IsTarget || !t.Inflated.Contains(end)) continue;
            bool skipStart = group.Any(g => ReferenceEquals(g.Path, q) && !g.AtLast);
            bool skipEnd = group.Any(g => ReferenceEquals(g.Path, q) && g.AtLast);
            var c = Nearest(end, t, maxDistance, skipStart, skipEnd, ReferenceEquals(p, q) && group.Count == 1);
            if (c == null) continue;
            if (c.Value.Distance <= Touching) return null; // already touching a line: leave it where it is
            if (best == null || c.Value.Distance < best.Value.Distance) best = c;
        }
        return best is { } b ? b with { Group = group } : null;
    }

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

    /// <param name="skipStart">This line starts at the snapping spot: ignore it near its start.</param>
    /// <param name="skipEnd">Same for its end.</param>
    /// <param name="mayClose">The snapping end is this line's own, on its own: meeting its other end closes it.</param>
    private static Candidate? Nearest(Vec2 end, Shape t, double maxDistance, bool skipStart, bool skipEnd, bool mayClose)
    {
        var q = t.Path;
        // Near the snapping spot every line that starts there is "near": ignore that stretch of it.
        double skip = Math.Max(3 * maxDistance, 6);
        double d = DistanceToPolyline(t, end, skipStart, skipEnd, skip, out var onPoly, out double along);
        if (d > maxDistance) return null;
        bool partOfSpot = skipStart || skipEnd;

        // Meeting another line near one of its ends goes to that end (rather than just beside it, which leaves two
        // ends tangled up together). "Near" = within 2 × the snap distance along the line.
        if (!q.Closed)
        {
            foreach (bool tLast in new[] { false, true })
            {
                if (tLast ? skipEnd : skipStart) continue; // that end is at the snapping spot already
                double fromThatEnd = tLast ? t.TotalLength - along : along;
                var e = tLast ? q.Nodes[^1].Pos : q.Nodes[0].Pos;
                double de = Vec2.Distance(end, e);
                if (fromThatEnd <= 2 * maxDistance && de <= maxDistance)
                {
                    if (partOfSpot && !mayClose) return null; // a junction reaching round to its own line's other end
                    return new Candidate(e, de, partOfSpot ? EndSnapKind.Close : EndSnapKind.Join, q, tLast);
                }
            }
        }

        if (d <= Touching) return new Candidate(onPoly, d, EndSnapKind.Attach, q, false); // touching (caller leaves it)
        var to = onPoly;
        if (!partOfSpot)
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

    private static double DistanceToPolyline(Shape t, Vec2 p, bool skipStart, bool skipEnd, double skip, out Vec2 closest, out double along)
    {
        double best = double.MaxValue;
        closest = p;
        along = 0;
        var pts = t.Points;
        double total = t.TotalLength;
        for (int i = 1; i < pts.Count; i++)
        {
            // Distance along the line from a skipped end, for the far side of this little segment.
            if (skipStart && t.Cumulative[i - 1] < skip) continue;
            if (skipEnd && total - t.Cumulative[i] < skip) continue;
            var c = ClosestOnSegment(pts[i - 1], pts[i], p);
            double d = Vec2.Distance(c, p);
            if (d < best) { best = d; closest = c; along = t.Cumulative[i - 1] + Vec2.Distance(pts[i - 1], c); }
        }
        return best;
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

    private static BezierPath? Owner(List<BezierPath> paths, BezierNode n)
    {
        foreach (var p in paths)
            if (p.Nodes.Count > 0 && (ReferenceEquals(p.Nodes[0], n) || ReferenceEquals(p.Nodes[^1], n))) return p;
        return null;
    }
}
