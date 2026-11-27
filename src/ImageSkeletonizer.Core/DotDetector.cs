namespace ImageSkeletonizer.Core;

/// <summary>A filled dot (an eye, a nostril, a full stop) found in the drawing.</summary>
public readonly record struct Dot(Vec2 Center, double Radius, int Area);

/// <summary>
/// Finds separate ink blobs that are dots rather than lines. A line's centre line is much longer than the
/// line is thick; a dot's centre line is a point or a short stub, so skeletonizing it loses it. Dots are
/// recognised by comparing the skeleton length inside each blob with the blob's thickness (from the
/// distance transform) and are drawn as circles instead.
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
        var bin = r.Core;
        var label = new int[w * h];
        var dots = new List<Dot>();
        var stack = new Stack<int>();
        var pixels = new List<int>();
        int next = 0;

        for (int start = 0; start < bin.Length; start++)
        {
            if (bin[start] == 0 || label[start] != 0) continue;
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
                    if (bin[q] == 0 || label[q] != 0) continue;
                    label[q] = next;
                    stack.Push(q);
                }
            }

            int area = pixels.Count;
            if (area < 4 || rMax < 1.5f) continue; // too small to be a deliberate dot

            // Skeleton pixel count approximates its length.
            if (skel > maxElongation * rMax) continue;

            var center = new Vec2(sx / (double)area + 0.5, sy / (double)area + 0.5);
            // rMax is measured on the full ink, from a pixel centre: +0.5 reaches the dot's edge.
            dots.Add(new Dot(center, rMax + 0.5, area));
            foreach (int p in pixels) skeleton[p] = 0;
        }
        return dots;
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
