namespace ImageSkeletonizer.Core;

/// <summary>
/// Turns a one-pixel-wide skeleton into a graph: nodes are line ends and
/// junctions, edges are the pixel runs between them. Each skeleton pixel is
/// visited exactly once, so a line becomes one edge, never two parallel
/// contours (which is what tracing the boundary of a thin line would give).
/// </summary>
public sealed class SkeletonGraph
{
    public sealed class Node
    {
        public Vec2 Pos;
        /// <summary>Half the local stroke width at this node (from the distance transform), 0 if unknown.</summary>
        public double Radius;
        public readonly List<EdgeEnd> Ends = new();
        public int Degree => Ends.Count(e => !e.Edge.Removed);
    }

    public sealed class Edge
    {
        public int A, B;                 // node indices
        public List<Vec2> Points = new(); // from node A to node B, both included
        public bool Removed;
        public bool IsLoop => A == B;

        public double Length
        {
            get
            {
                double l = 0;
                for (int i = 1; i < Points.Count; i++) l += Vec2.Distance(Points[i - 1], Points[i]);
                return l;
            }
        }
    }

    /// <summary>One end of an edge as seen from a node.</summary>
    public sealed class EdgeEnd
    {
        public required Edge Edge;
        public required bool AtStart; // true: this end is Points[0] (node A)
        public EdgeEnd? Partner;      // the end it continues into through the node
    }

    public List<Node> Nodes { get; } = new();
    public List<Edge> Edges { get; } = new();

    // 4-neighbours first so that walks prefer orthogonal steps.
    private static readonly (int dx, int dy)[] Dirs =
    {
        (0, -1), (1, 0), (0, 1), (-1, 0), (1, -1), (1, 1), (-1, 1), (-1, -1)
    };

    public static SkeletonGraph Build(byte[] skel, int w, int h, float[]? distance = null)
    {
        var g = new SkeletonGraph();
        int Deg(int x, int y)
        {
            int d = 0;
            foreach (var (dx, dy) in Dirs)
            {
                int nx = x + dx, ny = y + dy;
                if (nx >= 0 && ny >= 0 && nx < w && ny < h && skel[ny * w + nx] != 0) d++;
            }
            return d;
        }

        var deg = new byte[w * h];
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
            if (skel[y * w + x] != 0) deg[y * w + x] = (byte)Deg(x, y);

        // Cluster node pixels (degree != 2). Adjacent junction pixels form one node.
        var cluster = new int[w * h];
        Array.Fill(cluster, -1);
        var clusterPixels = new List<List<int>>();
        var stack = new Stack<int>();
        for (int i = 0; i < w * h; i++)
        {
            if (skel[i] == 0 || deg[i] == 2 || deg[i] == 0 || cluster[i] >= 0) continue;
            int id = clusterPixels.Count;
            var px = new List<int>();
            clusterPixels.Add(px);
            cluster[i] = id;
            stack.Push(i);
            bool isJunction = deg[i] >= 3;
            while (stack.Count > 0)
            {
                int p = stack.Pop();
                px.Add(p);
                if (!isJunction) continue; // endpoints are single-pixel nodes
                int x = p % w, y = p / w;
                foreach (var (dx, dy) in Dirs)
                {
                    int nx = x + dx, ny = y + dy;
                    if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                    int q = ny * w + nx;
                    if (skel[q] == 0 || cluster[q] >= 0 || deg[q] < 3) continue;
                    cluster[q] = id;
                    stack.Push(q);
                }
            }
            double sx = 0, sy = 0, rad = 0;
            foreach (var p in px)
            {
                sx += p % w; sy += p / w;
                if (distance != null) rad = Math.Max(rad, distance[p]);
            }
            g.Nodes.Add(new Node { Pos = new Vec2(sx / px.Count, sy / px.Count), Radius = rad });
        }

        Vec2 P(int i) => new(i % w, i / w);
        var visited = new bool[w * h];
        var directPairs = new HashSet<(int, int)>();

        // Trace every edge leaving every node.
        for (int c = 0; c < clusterPixels.Count; c++)
        {
            foreach (int p in clusterPixels[c])
            {
                int x = p % w, y = p / w;
                foreach (var (dx, dy) in Dirs)
                {
                    int nx = x + dx, ny = y + dy;
                    if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                    int q = ny * w + nx;
                    if (skel[q] == 0) continue;
                    int cq = cluster[q];
                    if (cq >= 0)
                    {
                        // Two different nodes touching directly (e.g. 1-px spur next to a junction).
                        if (cq != c && directPairs.Add((Math.Min(c, cq), Math.Max(c, cq))))
                            g.AddEdge(c, cq, new List<Vec2> { g.Nodes[c].Pos, g.Nodes[cq].Pos });
                        continue;
                    }
                    if (visited[q]) continue;
                    g.TraceFrom(c, q, skel, deg, cluster, visited, w, h, P);
                }
            }
        }

        // Whatever is left is closed loops with no junction or end (e.g. the letter O).
        for (int i = 0; i < w * h; i++)
        {
            if (skel[i] == 0 || visited[i] || cluster[i] >= 0 || deg[i] != 2) continue;
            var pts = new List<Vec2> { P(i) };
            visited[i] = true;
            int cur = i;
            while (true)
            {
                int next = -1;
                int x = cur % w, y = cur / w;
                foreach (var (dx, dy) in Dirs)
                {
                    int nx = x + dx, ny = y + dy;
                    if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                    int q = ny * w + nx;
                    if (skel[q] != 0 && !visited[q] && cluster[q] < 0) { next = q; break; }
                }
                if (next < 0) break;
                visited[next] = true;
                pts.Add(P(next));
                cur = next;
            }
            if (pts.Count < 3) continue;
            int node = g.Nodes.Count;
            g.Nodes.Add(new Node { Pos = pts[0] });
            pts.Add(pts[0]);
            g.AddEdge(node, node, pts);
        }

        return g;
    }

    private void TraceFrom(int c, int first, byte[] skel, byte[] deg, int[] cluster, bool[] visited, int w, int h, Func<int, Vec2> P)
    {
        var pts = new List<Vec2> { Nodes[c].Pos, P(first) };
        visited[first] = true;
        int cur = first, steps = 1;
        while (true)
        {
            int x = cur % w, y = cur / w;
            int otherNode = -1, next = -1;
            bool touchesStart = false;
            foreach (var (dx, dy) in Dirs)
            {
                int nx = x + dx, ny = y + dy;
                if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                int q = ny * w + nx;
                if (skel[q] == 0) continue;
                int cq = cluster[q];
                if (cq >= 0)
                {
                    if (cq != c) { if (otherNode < 0) otherNode = cq; }
                    else touchesStart = true;
                }
                else if (!visited[q] && next < 0) next = q;
            }

            if (otherNode >= 0)
            {
                pts.Add(Nodes[otherNode].Pos);
                AddEdge(c, otherNode, pts);
                return;
            }
            if (next < 0)
            {
                if (touchesStart && steps > 2)
                {
                    pts.Add(Nodes[c].Pos); // loop back into the same junction
                    AddEdge(c, c, pts);
                }
                else
                {
                    // Dead end that was not marked as a node (shouldn't happen); make it one.
                    int n = Nodes.Count;
                    Nodes.Add(new Node { Pos = P(cur) });
                    AddEdge(c, n, pts);
                }
                return;
            }
            visited[next] = true;
            pts.Add(P(next));
            cur = next;
            steps++;
        }
    }

    private void AddEdge(int a, int b, List<Vec2> pts)
    {
        var e = new Edge { A = a, B = b, Points = pts };
        Edges.Add(e);
        Nodes[a].Ends.Add(new EdgeEnd { Edge = e, AtStart = true });
        Nodes[b].Ends.Add(new EdgeEnd { Edge = e, AtStart = false });
    }

    /// <summary>
    /// Removes short side branches ("spurs") that end in a free end and attach to a
    /// junction. Thinning produces these at stroke ends (a forked "fishtail" on thick
    /// strokes) and at corners. A branch counts as a spur when it is shorter than
    /// <paramref name="minLength"/> or shorter than <paramref name="widthFactor"/> times
    /// the stroke half-width at its junction, so thick marker lines are cleaned up too.
    /// </summary>
    public void PruneSpurs(double minLength, double widthFactor)
    {
        if (minLength <= 0 && widthFactor <= 0) return;
        bool changed = true;
        while (changed)
        {
            changed = false;
            // Snapshot candidates per junction so both prongs of a fork are judged together.
            var byJunction = new Dictionary<int, List<Edge>>();
            foreach (var e in Edges)
            {
                if (e.Removed || e.IsLoop) continue;
                int da = Nodes[e.A].Degree, db = Nodes[e.B].Degree;
                int junction = da == 1 && db >= 3 ? e.B : db == 1 && da >= 3 ? e.A : -1;
                if (junction < 0) continue;
                double limit = Math.Max(minLength, widthFactor * Nodes[junction].Radius);
                if (e.Length >= limit) continue;
                if (!byJunction.TryGetValue(junction, out var list)) byJunction[junction] = list = new List<Edge>();
                list.Add(e);
            }
            foreach (var (junction, candidates) in byJunction)
            {
                int degree = Nodes[junction].Degree;
                IEnumerable<Edge> toRemove = candidates;
                // Every branch is short (a tiny isolated mark): keep the two longest as a line.
                if (candidates.Count >= degree)
                    toRemove = candidates.OrderByDescending(e => e.Length).Skip(2);
                foreach (var e in toRemove) { e.Removed = true; changed = true; }
            }
        }
    }

    /// <summary>
    /// Where two thick lines cross, thinning often produces two junctions joined by a short
    /// link instead of a single crossing point. This collapses such links so the crossing can be
    /// paired up correctly (each line continuing straight through).
    /// </summary>
    public void MergeCloseJunctions(double widthFactor, double minLength = 3)
    {
        bool changed = true;
        while (changed)
        {
            changed = false;
            foreach (var e in Edges.Where(x => !x.Removed && !x.IsLoop).OrderBy(x => x.Length).ToList())
            {
                if (e.Removed || e.IsLoop) continue;
                var a = Nodes[e.A];
                var b = Nodes[e.B];
                if (a.Degree < 3 || b.Degree < 3) continue;
                double limit = Math.Max(minLength, widthFactor * Math.Max(a.Radius, b.Radius));
                if (e.Length > limit) continue;

                // Merge b into a at the midpoint of the link.
                e.Removed = true;
                var mid = e.Points[e.Points.Count / 2];
                int ia = e.A, ib = e.B;
                foreach (var end in b.Ends.Where(x => !x.Edge.Removed).ToList())
                {
                    if (end.AtStart) end.Edge.A = ia; else end.Edge.B = ia;
                    a.Ends.Add(end);
                }
                b.Ends.Clear();
                a.Pos = mid;
                a.Radius = Math.Max(a.Radius, b.Radius);
                // Make every edge at the merged node start/finish exactly at the new position.
                foreach (var end in a.Ends.Where(x => !x.Edge.Removed))
                {
                    var pts = end.Edge.Points;
                    if (end.AtStart) pts.Insert(0, mid); else pts.Add(mid);
                }
                changed = true;
                break; // degrees changed; rescan
            }
        }
    }

    /// <summary>
    /// Decides, at every node, which edge continues into which. Degree-2 nodes always join.
    /// At junctions, the straightest pairs are joined (if allowed) so that crossing lines
    /// stay single continuous strokes.
    /// </summary>
    public void PairEnds(bool joinJunctions, double maxTurnDegrees)
    {
        foreach (var n in Nodes)
        {
            var ends = n.Ends.Where(e => !e.Edge.Removed).ToList();
            foreach (var e in ends) e.Partner = null;
            if (ends.Count == 2)
            {
                ends[0].Partner = ends[1];
                ends[1].Partner = ends[0];
                continue;
            }
            if (ends.Count < 3 || !joinJunctions) continue;

            var dirs = ends.Select(e => Direction(e, n.Pos)).ToList();
            var pairs = new List<(double dev, int i, int j)>();
            for (int i = 0; i < ends.Count; i++)
            for (int j = i + 1; j < ends.Count; j++)
            {
                // Going in along i and out along j: straight when dir_i == -dir_j.
                double cos = -Vec2.Dot(dirs[i], dirs[j]);
                double dev = Math.Acos(Math.Clamp(cos, -1, 1)) * 180 / Math.PI;
                pairs.Add((dev, i, j));
            }
            foreach (var (dev, i, j) in pairs.OrderBy(p => p.dev))
            {
                if (dev > maxTurnDegrees) break;
                if (ends[i].Partner != null || ends[j].Partner != null) continue;
                ends[i].Partner = ends[j];
                ends[j].Partner = ends[i];
            }
        }
    }

    /// <summary>Unit direction pointing away from the node along the edge, measured a few pixels out.</summary>
    private static Vec2 Direction(EdgeEnd end, Vec2 nodePos)
    {
        var pts = end.Edge.Points;
        const double sample = 8.0;
        double travelled = 0;
        Vec2 prev = nodePos, target = nodePos;
        int count = pts.Count;
        for (int k = 1; k < count; k++)
        {
            var p = end.AtStart ? pts[k] : pts[count - 1 - k];
            travelled += Vec2.Distance(prev, p);
            prev = p;
            target = p;
            if (travelled >= sample) break;
        }
        return (target - nodePos).Normalized();
    }

    /// <summary>Walks the paired edges into continuous strokes.</summary>
    public List<Stroke> BuildStrokes()
    {
        var used = new HashSet<Edge>();
        var strokes = new List<Stroke>();

        EdgeEnd OtherEnd(EdgeEnd end)
        {
            var node = end.AtStart ? Nodes[end.Edge.B] : Nodes[end.Edge.A];
            // For a self-loop both ends are on the same node; pick the one that isn't 'end'.
            return node.Ends.First(x => x.Edge == end.Edge && x.AtStart != end.AtStart);
        }

        void Append(List<Vec2> pts, EdgeEnd from)
        {
            var src = from.Edge.Points;
            if (from.AtStart)
            {
                for (int i = pts.Count == 0 ? 0 : 1; i < src.Count; i++) pts.Add(src[i]);
            }
            else
            {
                for (int i = src.Count - (pts.Count == 0 ? 1 : 2); i >= 0; i--) pts.Add(src[i]);
            }
        }

        Stroke Walk(EdgeEnd start)
        {
            var pts = new List<Vec2>();
            var cur = start;
            bool closed = false;
            while (true)
            {
                used.Add(cur.Edge);
                Append(pts, cur);
                var arrive = OtherEnd(cur);
                var next = arrive.Partner;
                if (next == null) break;
                if (next == start) { closed = true; break; }
                if (used.Contains(next.Edge)) break;
                cur = next;
            }
            if (closed && pts.Count > 1 && Vec2.Distance(pts[0], pts[^1]) < 1e-9) pts.RemoveAt(pts.Count - 1);
            return new Stroke(pts, closed);
        }

        // Open strokes start at ends that have no partner.
        foreach (var n in Nodes)
            foreach (var end in n.Ends)
                if (!end.Edge.Removed && !used.Contains(end.Edge) && end.Partner == null)
                    strokes.Add(Walk(end));

        // Remaining edges are on cycles.
        foreach (var n in Nodes)
            foreach (var end in n.Ends)
                if (!end.Edge.Removed && !used.Contains(end.Edge))
                    strokes.Add(Walk(end));

        return strokes;
    }
}
