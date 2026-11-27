namespace ImageSkeletonizer.Core;

/// <summary>
/// Zhang–Suen thinning followed by a clean-up pass that removes the leftover
/// "staircase" pixels, so every line is exactly one pixel wide in the
/// 8-connected sense. That property is what lets the tracer follow each line
/// once (instead of walking around both sides of it like a contour finder does).
/// </summary>
public static class Thinning
{
    public static byte[] Skeletonize(byte[] mask, int w, int h, CancellationToken ct = default, bool removeStaircases = true)
    {
        // Work on a padded copy so neighbour lookups never go out of bounds.
        int pw = w + 2, ph = h + 2;
        var img = new byte[pw * ph];
        var fg = new List<int>();
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            if (mask[y * w + x] == 0) continue;
            int i = (y + 1) * pw + (x + 1);
            img[i] = 1;
            fg.Add(i);
        }

        // Neighbour offsets P2..P9 (clockwise from north).
        int[] nb = { -pw, -pw + 1, 1, pw + 1, pw, pw - 1, -1, -pw - 1 };
        var remove = new List<int>();
        bool changed = true;
        while (changed)
        {
            ct.ThrowIfCancellationRequested();
            changed = false;
            for (int pass = 0; pass < 2; pass++)
            {
                remove.Clear();
                foreach (int i in fg)
                {
                    if (img[i] == 0) continue;
                    int p2 = img[i + nb[0]], p3 = img[i + nb[1]], p4 = img[i + nb[2]], p5 = img[i + nb[3]];
                    int p6 = img[i + nb[4]], p7 = img[i + nb[5]], p8 = img[i + nb[6]], p9 = img[i + nb[7]];
                    int b = p2 + p3 + p4 + p5 + p6 + p7 + p8 + p9;
                    // Lu & Wang (1986): require 3+ neighbours (instead of Zhang–Suen's 2) so the tips of
                    // diagonal strokes are not eaten away pass after pass.
                    if (b < 3 || b > 6) continue;
                    int a = (p2 == 0 && p3 == 1 ? 1 : 0) + (p3 == 0 && p4 == 1 ? 1 : 0) + (p4 == 0 && p5 == 1 ? 1 : 0)
                          + (p5 == 0 && p6 == 1 ? 1 : 0) + (p6 == 0 && p7 == 1 ? 1 : 0) + (p7 == 0 && p8 == 1 ? 1 : 0)
                          + (p8 == 0 && p9 == 1 ? 1 : 0) + (p9 == 0 && p2 == 1 ? 1 : 0);
                    if (a != 1) continue;
                    if (pass == 0)
                    {
                        if (p2 * p4 * p6 != 0 || p4 * p6 * p8 != 0) continue;
                    }
                    else
                    {
                        if (p2 * p4 * p8 != 0 || p2 * p6 * p8 != 0) continue;
                    }
                    remove.Add(i);
                }
                foreach (int i in remove) img[i] = 0;
                if (remove.Count > 0) changed = true;
            }
            fg.RemoveAll(i => img[i] == 0);
        }

        if (removeStaircases) RemoveStaircases(img, pw, fg, nb);

        var result = new byte[w * h];
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
            result[y * w + x] = img[(y + 1) * pw + (x + 1)];
        return result;
    }

    /// <summary>
    /// Removes pixels that sit in the inside corner of an L (two 4-neighbours that
    /// are themselves diagonally adjacent) when removing them cannot break
    /// connectivity. Zhang–Suen leaves these behind on diagonal strokes and
    /// they look like tiny junctions to the tracer.
    /// </summary>
    private static void RemoveStaircases(byte[] img, int pw, List<int> fg, int[] nb)
    {
        bool changed = true;
        while (changed)
        {
            changed = false;
            foreach (int i in fg)
            {
                if (img[i] == 0) continue;
                bool n = img[i - pw] != 0, e = img[i + 1] != 0, s = img[i + pw] != 0, wv = img[i - 1] != 0;
                bool corner = (n && e) || (e && s) || (s && wv) || (wv && n);
                if (!corner) continue;
                int count = 0;
                for (int k = 0; k < 8; k++) count += img[i + nb[k]];
                if (count < 2) continue;
                if (NeighbourComponents(img, i, nb) != 1) continue;
                img[i] = 0;
                changed = true;
            }
            if (changed) fg.RemoveAll(i => img[i] == 0);
        }
    }

    // Positions of the 8 neighbours on a 3x3 grid, matching nb[] order.
    private static readonly (int x, int y)[] Pos = { (0, -1), (1, -1), (1, 0), (1, 1), (0, 1), (-1, 1), (-1, 0), (-1, -1) };

    /// <summary>Number of 8-connected groups formed by the set neighbours of pixel i (ignoring i itself).</summary>
    internal static int NeighbourComponents(byte[] img, int i, int[] nb)
    {
        int mask = 0;
        for (int k = 0; k < 8; k++) if (img[i + nb[k]] != 0) mask |= 1 << k;
        int comps = 0, seen = 0;
        Span<int> stack = stackalloc int[8];
        for (int k = 0; k < 8; k++)
        {
            if ((mask & (1 << k)) == 0 || (seen & (1 << k)) != 0) continue;
            comps++;
            int sp = 0;
            stack[sp++] = k;
            seen |= 1 << k;
            while (sp > 0)
            {
                int c = stack[--sp];
                for (int m = 0; m < 8; m++)
                {
                    if ((mask & (1 << m)) == 0 || (seen & (1 << m)) != 0) continue;
                    if (Math.Abs(Pos[c].x - Pos[m].x) <= 1 && Math.Abs(Pos[c].y - Pos[m].y) <= 1)
                    {
                        seen |= 1 << m;
                        stack[sp++] = m;
                    }
                }
            }
        }
        return comps;
    }
}
