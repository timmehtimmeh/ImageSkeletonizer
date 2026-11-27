namespace ImageSkeletonizer.Core;

/// <summary>A filled dot (an eye, a nostril, a full stop) found in the drawing.</summary>
/// <param name="Outline">The dot's edge as a closed sub-pixel polyline, or null if it couldn't be traced.</param>
public readonly record struct Dot(Vec2 Center, double Radius, int Area, List<Vec2>? Outline);

/// <summary>
/// Finds separate ink blobs that are dots rather than lines. A line's centre line is much longer than the
/// line is thick; a dot's centre line is a point or a short stub, so skeletonizing it loses it. Dots are
/// recognised by comparing the skeleton length inside each blob with the blob's thickness (from the
/// distance transform) and are cut around their outline instead.
/// </summary>
public static class DotDetector
{
    /// <param name="maxElongation">A blob is a dot when its skeleton is no longer than this many times its
    /// inscribed radius. About 2.5 accepts round and slightly oval dots but not short dashes.</param>
    /// <param name="skeleton">Skeleton mask; pixels belonging to dots are cleared from it.</param>
    public static List<Dot> FindAndRemove(RasterResult r, double maxElongation, byte[] skeleton)
    {
        int w = r.Width, h = r.Height;
        // Label the dark core rather than the full ink so a dot touching a line only through faint
        // anti-aliased pixels is still found as its own blob.
        var core = r.Core;
        var label = new int[w * h];
        var dots = new List<Dot>();
        var stack = new Stack<int>();
        var pixels = new List<int>();
        int next = 0;

        for (int start = 0; start < core.Length; start++)
        {
            if (core[start] == 0 || label[start] != 0) continue;
            next++;
            pixels.Clear();
            label[start] = next;
            stack.Push(start);
            long sx = 0, sy = 0;
            int skel = 0;
            float rMax = 0;
            while (stack.Count > 0)
            {
                int p = stack.Pop();
                pixels.Add(p);
                int x = p % w, y = p / w;
                sx += x; sy += y;
                if (skeleton[p] != 0) skel++;
                if (r.Distance[p] > rMax) rMax = r.Distance[p];
                for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int nx = x + dx, ny = y + dy;
                    if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                    int q = ny * w + nx;
                    if (core[q] == 0 || label[q] != 0) continue;
                    label[q] = next;
                    stack.Push(q);
                }
            }

            int area = pixels.Count;
            if (area < 4 || rMax < 1.5f) continue; // too small to be a deliberate dot

            // Skeleton pixel count approximates its length.
            if (skel > maxElongation * rMax) continue;

            var center = new Vec2(sx / (double)area + 0.5, sy / (double)area + 0.5);
            var outline = TraceOutline(r, pixels);
            // rMax is measured on the full ink, from a pixel centre: +0.5 reaches the dot's edge.
            dots.Add(new Dot(center, rMax + 0.5, area, outline));
            foreach (int p in pixels) skeleton[p] = 0;
        }
        return dots;
    }

    /// <summary>
    /// Traces the dot's edge at sub-pixel precision (marching squares on the grey levels, at the ink
    /// threshold). Only the dot's core plus one ring of surrounding ink is considered, so a line the dot
    /// touches is not included.
    /// </summary>
    private static List<Vec2>? TraceOutline(RasterResult r, List<int> corePixels)
    {
        int w = r.Width, h = r.Height;
        int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue;
        foreach (int p in corePixels)
        {
            int x = p % w, y = p / w;
            minX = Math.Min(minX, x); maxX = Math.Max(maxX, x);
            minY = Math.Min(minY, y); maxY = Math.Max(maxY, y);
        }
        // Window: core bbox plus the 1-px ring plus 1 px of guaranteed background padding.
        int x0 = minX - 2, y0 = minY - 2, gw = maxX - minX + 5, gh = maxY - minY + 5;
        var mask = new bool[gw * gh];
        foreach (int p in corePixels) mask[(p / w - y0) * gw + (p % w - x0)] = true;
        // Grow by one ring, but only into ink pixels.
        var grown = (bool[])mask.Clone();
        for (int gy = 1; gy < gh - 1; gy++)
        for (int gx = 1; gx < gw - 1; gx++)
        {
            if (!mask[gy * gw + gx]) continue;
            for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
            {
                int ix = x0 + gx + dx, iy = y0 + gy + dy;
                if (ix < 0 || iy < 0 || ix >= w || iy >= h) continue;
                if (r.Binary[iy * w + ix] != 0) grown[(gy + dy) * gw + gx + dx] = true;
            }
        }

        // Ink strength field: higher = more ink. Outside the mask counts as paper.
        int t = r.ThresholdUsed;
        double iso = r.Invert ? t + 0.5 : 255 - t - 0.5;
        var f = new double[gw * gh];
        for (int gy = 0; gy < gh; gy++)
        for (int gx = 0; gx < gw; gx++)
        {
            if (!grown[gy * gw + gx]) continue;
            int ix = x0 + gx, iy = y0 + gy;
            if (ix < 0 || iy < 0 || ix >= w || iy >= h) continue;
            byte g = r.Gray[iy * w + ix];
            f[gy * gw + gx] = r.Invert ? g : 255 - g;
        }

        var loops = Contour.MarchingSquares(f, gw, gh, iso);
        if (loops.Count == 0) return null;
        var best = loops.OrderByDescending(l => Math.Abs(Contour.SignedArea(l))).First();
        if (best.Count < 4) return null;
        // Grid point (gx, gy) is the centre of pixel (x0+gx, y0+gy).
        return best.Select(v => new Vec2(v.X + x0 + 0.5, v.Y + y0 + 0.5)).ToList();
    }

    /// <summary>
    /// The cut path for a dot: a smooth closed curve fitted to its outline (or a circle), scaled about its
    /// centre by <paramref name="sizePercent"/>.
    /// </summary>
    public static BezierPath ToPath(Dot d, bool followOutline, double sizePercent)
    {
        double scale = sizePercent / 100.0;
        if (followOutline && d.Outline is { Count: >= 4 } outline)
        {
            // Light smoothing removes the remaining pixel-grid wobble; the fit tolerance scales with the dot.
            var pts = Smoothing.Taubin(outline, closed: true, passes: 2);
            double tol = Math.Clamp(d.Radius * 0.08, 0.15, 0.6);
            var path = BezierFitter.Fit(pts, closed: true, tolerance: tol, cornerAngle: 180);
            if (path.Closed && path.Nodes.Count >= 2)
            {
                if (Math.Abs(scale - 1) > 1e-9) Scale(path, d.Center, scale);
                return path;
            }
        }
        return Circle(d.Center, Math.Max(0.5, d.Radius * scale));
    }

    private static void Scale(BezierPath p, Vec2 c, double s)
    {
        foreach (var n in p.Nodes)
        {
            n.Pos = c + (n.Pos - c) * s;
            n.In = c + (n.In - c) * s;
            n.Out = c + (n.Out - c) * s;
        }
    }

    /// <summary>A circle as a closed path of four smooth Bézier arcs, starting at the top and running clockwise.</summary>
    public static BezierPath Circle(Vec2 c, double radius)
    {
        const double k = 0.5522847498; // control-point distance for a quarter circle
        double r = radius, kr = k * radius;
        var nodes = new List<BezierNode>
        {
            new(new Vec2(c.X, c.Y - r), new Vec2(c.X - kr, c.Y - r), new Vec2(c.X + kr, c.Y - r), NodeKind.Smooth),
            new(new Vec2(c.X + r, c.Y), new Vec2(c.X + r, c.Y - kr), new Vec2(c.X + r, c.Y + kr), NodeKind.Smooth),
            new(new Vec2(c.X, c.Y + r), new Vec2(c.X + kr, c.Y + r), new Vec2(c.X - kr, c.Y + r), NodeKind.Smooth),
            new(new Vec2(c.X - r, c.Y), new Vec2(c.X - r, c.Y + kr), new Vec2(c.X - r, c.Y - kr), NodeKind.Smooth),
        };
        return new BezierPath(nodes, closed: true);
    }
}

/// <summary>Iso-contour extraction on a scalar grid.</summary>
public static class Contour
{
    /// <summary>
    /// Marching squares. Grid samples are at integer coordinates (gx, gy); values above <paramref name="iso"/>
    /// are inside. The grid border should be outside so every contour closes. Returns closed loops
    /// (first point not repeated) in grid coordinates.
    /// </summary>
    public static List<List<Vec2>> MarchingSquares(double[] f, int gw, int gh, double iso)
    {
        // Each crossing lives on a grid edge; key = edge id. Horizontal edge (x,y)-(x+1,y): 2*(y*gw+x);
        // vertical edge (x,y)-(x,y+1): 2*(y*gw+x)+1.
        var pos = new Dictionary<int, Vec2>();
        var adj = new Dictionary<int, List<int>>();

        bool In(int x, int y) => f[y * gw + x] > iso;
        int H(int x, int y) => 2 * (y * gw + x);
        int V(int x, int y) => 2 * (y * gw + x) + 1;

        Vec2 Cross(int ax, int ay, int bx, int by)
        {
            double va = f[ay * gw + ax], vb = f[by * gw + bx];
            double t = Math.Abs(vb - va) < 1e-12 ? 0.5 : Math.Clamp((iso - va) / (vb - va), 0, 1);
            return new Vec2(ax + (bx - ax) * t, ay + (by - ay) * t);
        }

        void Link(int e1, Vec2 p1, int e2, Vec2 p2)
        {
            pos[e1] = p1; pos[e2] = p2;
            if (!adj.TryGetValue(e1, out var l1)) adj[e1] = l1 = new List<int>(2);
            if (!adj.TryGetValue(e2, out var l2)) adj[e2] = l2 = new List<int>(2);
            l1.Add(e2); l2.Add(e1);
        }

        for (int y = 0; y < gh - 1; y++)
        for (int x = 0; x < gw - 1; x++)
        {
            int c = (In(x, y) ? 1 : 0) | (In(x + 1, y) ? 2 : 0) | (In(x + 1, y + 1) ? 4 : 0) | (In(x, y + 1) ? 8 : 0);
            if (c == 0 || c == 15) continue;
            int eT = H(x, y), eB = H(x, y + 1), eL = V(x, y), eR = V(x + 1, y);
            Vec2 T() => Cross(x, y, x + 1, y);
            Vec2 B() => Cross(x, y + 1, x + 1, y + 1);
            Vec2 L() => Cross(x, y, x, y + 1);
            Vec2 R() => Cross(x + 1, y, x + 1, y + 1);
            double centre = (f[y * gw + x] + f[y * gw + x + 1] + f[(y + 1) * gw + x] + f[(y + 1) * gw + x + 1]) / 4;
            switch (c)
            {
                case 1: case 14: Link(eL, L(), eT, T()); break;
                case 2: case 13: Link(eT, T(), eR, R()); break;
                case 3: case 12: Link(eL, L(), eR, R()); break;
                case 4: case 11: Link(eR, R(), eB, B()); break;
                case 6: case 9: Link(eT, T(), eB, B()); break;
                case 7: case 8: Link(eL, L(), eB, B()); break;
                case 5: // TL and BR inside
                    if (centre > iso) { Link(eT, T(), eR, R()); Link(eB, B(), eL, L()); }
                    else { Link(eL, L(), eT, T()); Link(eR, R(), eB, B()); }
                    break;
                case 10: // TR and BL inside
                    if (centre > iso) { Link(eL, L(), eT, T()); Link(eR, R(), eB, B()); }
                    else { Link(eT, T(), eR, R()); Link(eB, B(), eL, L()); }
                    break;
            }
        }

        var loops = new List<List<Vec2>>();
        var used = new HashSet<int>();
        foreach (var start in adj.Keys)
        {
            if (used.Contains(start)) continue;
            var loop = new List<Vec2>();
            int prev = -1, cur = start;
            while (true)
            {
                used.Add(cur);
                loop.Add(pos[cur]);
                var nb = adj[cur];
                int nxt = nb[0] != prev ? nb[0] : (nb.Count > 1 ? nb[1] : -1);
                if (nxt < 0 || nxt == start || used.Contains(nxt)) break;
                prev = cur;
                cur = nxt;
            }
            if (loop.Count >= 3) loops.Add(loop);
        }
        return loops;
    }

    public static double SignedArea(List<Vec2> loop)
    {
        double a = 0;
        for (int i = 0; i < loop.Count; i++)
        {
            var p = loop[i];
            var q = loop[(i + 1) % loop.Count];
            a += p.X * q.Y - q.X * p.Y;
        }
        return a / 2;
    }
}
