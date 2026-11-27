namespace ImageSkeletonizer.Core;

/// <summary>Options for turning a grayscale drawing into a 1-pixel skeleton.</summary>
public sealed record RasterOptions
{
    /// <summary>Use Otsu's method to pick the threshold automatically.</summary>
    public bool AutoThreshold { get; init; } = true;

    /// <summary>Manual threshold (0-255). Pixels darker than this are ink.</summary>
    public int Threshold { get; init; } = 128;

    /// <summary>Treat light pixels as ink (for white-on-black drawings).</summary>
    public bool Invert { get; init; }

    /// <summary>Gaussian blur sigma in pixels before thresholding (0 = off). Smooths ragged stroke edges.</summary>
    public double BlurSigma { get; init; } = 0.0;

    /// <summary>
    /// Fill enclosed background holes smaller than this many pixels. Small holes inside a
    /// thick stroke would otherwise skeletonize into a loop, i.e. a doubled line.
    /// </summary>
    public int FillHolesArea { get; init; } = 12;

    /// <summary>Remove ink specks smaller than this many pixels.</summary>
    public int MinSpeckArea { get; init; } = 12;
}

/// <summary>Output of the raster stage. Masks are 1 for ink/skeleton, 0 otherwise.</summary>
public sealed class RasterResult
{
    public required int Width { get; init; }
    public required int Height { get; init; }
    public required byte[] Binary { get; init; }
    public required byte[] Skeleton { get; init; }
    public required int ThresholdUsed { get; init; }

    /// <summary>Approximate distance (px) from each ink pixel to the nearest background pixel, i.e. half the local stroke width.</summary>
    public required float[] Distance { get; init; }

    /// <summary>
    /// The dark core of the ink (ignoring the soft anti-aliased edge). A dot drawn close to a line is often
    /// joined to it only through faint edge pixels; in this mask they stay separate.
    /// </summary>
    public required byte[] Core { get; init; }

    /// <summary>The grayscale image that was thresholded (after any blur).</summary>
    public required byte[] Gray { get; init; }

    /// <summary>Whether ink is light-on-dark.</summary>
    public required bool Invert { get; init; }
}

public static class Raster
{
    public static RasterResult Process(GrayImage img, RasterOptions o, CancellationToken ct = default)
    {
        int w = img.Width, h = img.Height;
        var gray = img.Pixels;
        if (o.BlurSigma > 0.05) gray = GaussianBlur(gray, w, h, o.BlurSigma);
        ct.ThrowIfCancellationRequested();

        int t = o.AutoThreshold ? Otsu(gray) : Math.Clamp(o.Threshold, 0, 255);
        var bin = new byte[w * h];
        for (int i = 0; i < bin.Length; i++)
        {
            bool ink = o.Invert ? gray[i] > t : gray[i] <= t;
            bin[i] = ink ? (byte)1 : (byte)0;
        }
        if (o.MinSpeckArea > 0) RemoveSmallComponents(bin, w, h, value: 1, eightConnected: true, o.MinSpeckArea, keepBorderTouching: true);
        if (o.FillHolesArea > 0) RemoveSmallComponents(bin, w, h, value: 0, eightConnected: false, o.FillHolesArea, keepBorderTouching: true);
        ct.ThrowIfCancellationRequested();

        var skel = Thinning.Skeletonize(bin, w, h, ct);
        var dist = DistanceTransform(bin, w, h);
        int tc = o.Invert ? (t + 255) / 2 : t / 2;
        var core = new byte[w * h];
        for (int i = 0; i < core.Length; i++)
            if (bin[i] != 0 && (o.Invert ? gray[i] > tc : gray[i] <= tc)) core[i] = 1;
        return new RasterResult { Width = w, Height = h, Binary = bin, Skeleton = skel, ThresholdUsed = t, Distance = dist, Core = core, Gray = gray, Invert = o.Invert };
    }

    /// <summary>Two-pass 3-4 chamfer distance transform (distance to background, in px).</summary>
    public static float[] DistanceTransform(byte[] mask, int w, int h)
    {
        const int inf = int.MaxValue / 4;
        var d = new int[w * h];
        for (int i = 0; i < d.Length; i++) d[i] = mask[i] != 0 ? inf : 0;
        int Get(int x, int y) => x < 0 || y < 0 || x >= w || y >= h ? 0 : d[y * w + x];
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            int i = y * w + x;
            if (d[i] == 0) continue;
            int v = d[i];
            v = Math.Min(v, Get(x - 1, y) + 3);
            v = Math.Min(v, Get(x, y - 1) + 3);
            v = Math.Min(v, Get(x - 1, y - 1) + 4);
            v = Math.Min(v, Get(x + 1, y - 1) + 4);
            d[i] = v;
        }
        for (int y = h - 1; y >= 0; y--)
        for (int x = w - 1; x >= 0; x--)
        {
            int i = y * w + x;
            if (d[i] == 0) continue;
            int v = d[i];
            v = Math.Min(v, Get(x + 1, y) + 3);
            v = Math.Min(v, Get(x, y + 1) + 3);
            v = Math.Min(v, Get(x + 1, y + 1) + 4);
            v = Math.Min(v, Get(x - 1, y + 1) + 4);
            d[i] = v;
        }
        var r = new float[w * h];
        for (int i = 0; i < r.Length; i++) r[i] = d[i] / 3f;
        return r;
    }

    public static int Otsu(byte[] gray)
    {
        var hist = new long[256];
        foreach (var g in gray) hist[g]++;
        long total = gray.Length;
        double sum = 0;
        for (int i = 0; i < 256; i++) sum += i * (double)hist[i];
        double sumB = 0, best = -1;
        long wB = 0;
        int threshold = 128;
        for (int i = 0; i < 256; i++)
        {
            wB += hist[i];
            if (wB == 0) continue;
            long wF = total - wB;
            if (wF == 0) break;
            sumB += i * (double)hist[i];
            double mB = sumB / wB, mF = (sum - sumB) / wF;
            double between = (double)wB * wF * (mB - mF) * (mB - mF);
            if (between > best) { best = between; threshold = i; }
        }
        return threshold;
    }

    public static byte[] GaussianBlur(byte[] src, int w, int h, double sigma)
    {
        int r = Math.Max(1, (int)Math.Ceiling(sigma * 3));
        var k = new double[2 * r + 1];
        double ks = 0;
        for (int i = -r; i <= r; i++) { k[i + r] = Math.Exp(-(i * i) / (2 * sigma * sigma)); ks += k[i + r]; }
        for (int i = 0; i < k.Length; i++) k[i] /= ks;

        var tmp = new float[w * h];
        Parallel.For(0, h, y =>
        {
            int row = y * w;
            for (int x = 0; x < w; x++)
            {
                double acc = 0;
                for (int i = -r; i <= r; i++)
                {
                    int xx = Math.Clamp(x + i, 0, w - 1);
                    acc += k[i + r] * src[row + xx];
                }
                tmp[row + x] = (float)acc;
            }
        });
        var dst = new byte[w * h];
        Parallel.For(0, h, y =>
        {
            for (int x = 0; x < w; x++)
            {
                double acc = 0;
                for (int i = -r; i <= r; i++)
                {
                    int yy = Math.Clamp(y + i, 0, h - 1);
                    acc += k[i + r] * tmp[yy * w + x];
                }
                dst[y * w + x] = (byte)Math.Clamp((int)Math.Round(acc), 0, 255);
            }
        });
        return dst;
    }

    /// <summary>
    /// Flood-fills connected components of <paramref name="value"/> and flips those smaller than
    /// <paramref name="maxArea"/>. Components touching the image border are kept if requested
    /// (so the outside background is never "filled").
    /// </summary>
    public static void RemoveSmallComponents(byte[] mask, int w, int h, byte value, bool eightConnected, int maxArea, bool keepBorderTouching)
    {
        var seen = new bool[mask.Length];
        var stack = new Stack<int>();
        var comp = new List<int>();
        byte flip = (byte)(1 - value);
        for (int start = 0; start < mask.Length; start++)
        {
            if (seen[start] || mask[start] != value) continue;
            comp.Clear();
            bool border = false, tooBig = false;
            stack.Push(start);
            seen[start] = true;
            while (stack.Count > 0)
            {
                int p = stack.Pop();
                if (!tooBig) { comp.Add(p); if (comp.Count >= maxArea) tooBig = true; }
                int x = p % w, y = p / w;
                if (x == 0 || y == 0 || x == w - 1 || y == h - 1) border = true;
                for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dy == 0) continue;
                    if (!eightConnected && dx != 0 && dy != 0) continue;
                    int nx = x + dx, ny = y + dy;
                    if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                    int q = ny * w + nx;
                    if (seen[q] || mask[q] != value) continue;
                    seen[q] = true;
                    stack.Push(q);
                }
            }
            if (tooBig || (border && keepBorderTouching)) continue;
            foreach (var p in comp) mask[p] = flip;
        }
    }
}
