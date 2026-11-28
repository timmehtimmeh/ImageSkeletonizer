namespace ImageSkeletonizer.Core;

/// <summary>
/// The alternative to centre lines: cuts around the edges of the ink. Every inked shape becomes a closed path along
/// its outline, and every hole in it another closed path, traced at sub-pixel precision from the grey levels.
/// </summary>
public static class Outliner
{
    public static List<BezierPath> Trace(RasterResult r, VectorOptions o, CancellationToken ct = default)
    {
        int w = r.Width, h = r.Height;
        // Ink strength field on a grid with one ring of paper around the image, so every contour closes.
        // Grid point (gx, gy) is the centre of pixel (gx - 1, gy - 1).
        int gw = w + 2, gh = h + 2;
        int t = r.ThresholdUsed;
        double iso = r.Invert ? t + 0.5 : 255 - t - 0.5;
        var f = new double[gw * gh];
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                int i = y * w + x;
                byte g = r.Gray[i];
                double ink = r.Invert ? g : 255 - g;
                // Follow the cleaned-up ink mask (filled holes, removed specks), but keep the grey levels near the
                // threshold so edges land between pixels where the drawing's edge really is.
                ink = r.Binary[i] != 0 ? Math.Max(ink, iso + 0.5) : Math.Min(ink, iso - 0.5);
                f[(y + 1) * gw + x + 1] = ink;
            }
            if ((y & 63) == 0) ct.ThrowIfCancellationRequested();
        }

        var loops = Contour.MarchingSquares(f, gw, gh, iso);
        ct.ThrowIfCancellationRequested();

        var paths = new List<BezierPath>();
        foreach (var raw in loops)
        {
            if (raw.Count < 4) continue;
            var loop = raw.Select(v => new Vec2(v.X - 0.5, v.Y - 0.5)).ToList(); // grid → image coordinates
            if (Perimeter(loop) < Math.Max(o.MinStrokeLength, 3)) continue;
            var path = ToPath(loop, o);
            if (path != null) paths.Add(path);
        }
        return o.OptimizeOrder ? Vectorizer.OrderPaths(paths) : paths;
    }

    private static BezierPath? ToPath(List<Vec2> loop, VectorOptions o)
    {
        if (o.Smooth)
        {
            // The contour follows the pixel grid closely; a little smoothing removes the stair-steps, then a curve fit
            // keeps real corners (Corner angle) sharp.
            var pts = Smoothing.Taubin(loop, closed: true, passes: Math.Max(1, o.SmoothPasses / 2));
            var fitted = BezierFitter.Fit(pts, closed: true, tolerance: Math.Max(0.15, o.FitTolerance * 0.6), cornerAngle: o.CornerAngle);
            if (fitted.Nodes.Count >= 2) return fitted;
        }
        var simple = Smoothing.Simplify(loop, closed: true, eps: o.SimplifyTolerance);
        return simple.Count >= 3 ? BezierPath.FromPolyline(simple, closed: true) : null;
    }

    private static double Perimeter(List<Vec2> loop)
    {
        double s = 0;
        for (int i = 0; i < loop.Count; i++) s += Vec2.Distance(loop[i], loop[(i + 1) % loop.Count]);
        return s;
    }
}
