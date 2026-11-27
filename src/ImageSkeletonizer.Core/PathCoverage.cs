namespace ImageSkeletonizer.Core;

/// <summary>Checks whether a line is already drawn by other lines (so keeping it would make the cutter cut twice).</summary>
public static class PathCoverage
{
    /// <summary>
    /// True when at least <paramref name="fraction"/> of <paramref name="path"/> runs along <paramref name="others"/>:
    /// within the local stroke half-width (from <paramref name="raster"/>) plus 1.5 px, and at least 2.5 px.
    /// </summary>
    public static bool IsCoveredBy(BezierPath path, IReadOnlyList<BezierPath> others, RasterResult? raster, double fraction = 0.9)
    {
        var pts = Sample(path, 2.0);
        if (pts.Count == 0 || others.Count == 0) return false;

        // Spatial hash of the other lines' samples.
        const double cell = 6.0;
        var grid = new Dictionary<(int, int), List<Vec2>>();
        foreach (var o in others)
            foreach (var q in Sample(o, 1.0))
            {
                var key = ((int)Math.Floor(q.X / cell), (int)Math.Floor(q.Y / cell));
                if (!grid.TryGetValue(key, out var list)) grid[key] = list = new List<Vec2>();
                list.Add(q);
            }

        int covered = 0;
        foreach (var p in pts)
        {
            double reach = 2.5;
            if (raster != null)
            {
                int x = (int)Math.Floor(p.X), y = (int)Math.Floor(p.Y);
                if (x >= 0 && y >= 0 && x < raster.Width && y < raster.Height)
                    reach = Math.Max(2.5, raster.Distance[y * raster.Width + x] + 1.5);
            }
            double best = double.MaxValue;
            int cx = (int)Math.Floor(p.X / cell), cy = (int)Math.Floor(p.Y / cell);
            int span = (int)Math.Ceiling(reach / cell);
            for (int gy = cy - span; gy <= cy + span; gy++)
            for (int gx = cx - span; gx <= cx + span; gx++)
            {
                if (!grid.TryGetValue((gx, gy), out var list)) continue;
                foreach (var q in list) best = Math.Min(best, (q - p).LengthSquared);
            }
            if (best <= reach * reach) covered++;
        }
        return covered >= fraction * pts.Count;
    }

    /// <summary>Points along the path roughly <paramref name="step"/> px apart.</summary>
    private static List<Vec2> Sample(BezierPath p, double step)
    {
        var r = new List<Vec2>();
        if (p.Nodes.Count == 0) return r;
        r.Add(p.Nodes[0].Pos);
        for (int i = 0; i < p.SegmentCount; i++)
        {
            var (p0, p1, p2, p3) = p.Segment(i);
            double len = Vec2.Distance(p0, p1) + Vec2.Distance(p1, p2) + Vec2.Distance(p2, p3);
            int n = Math.Clamp((int)Math.Ceiling(len / step), 1, 4000);
            for (int k = 1; k <= n; k++) r.Add(BezierPath.Eval(p0, p1, p2, p3, (double)k / n));
        }
        return r;
    }
}
