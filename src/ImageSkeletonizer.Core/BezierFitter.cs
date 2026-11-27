namespace ImageSkeletonizer.Core;

/// <summary>
/// Fits cubic Bézier curves to a dense polyline (Philip J. Schneider, "An Algorithm for
/// Automatically Fitting Digitized Curves", Graphics Gems, 1990), with corner detection so
/// sharp turns stay sharp instead of being rounded off.
/// </summary>
public static class BezierFitter
{
    /// <param name="points">Dense points (about 1 px apart) along the stroke.</param>
    /// <param name="closed">Whether the stroke is a loop.</param>
    /// <param name="tolerance">Max distance (px) between the curve and the points.</param>
    /// <param name="cornerAngle">Turns sharper than this (degrees) become corner nodes; 180 disables.</param>
    public static BezierPath Fit(List<Vec2> points, bool closed, double tolerance, double cornerAngle)
    {
        var pts = Dedupe(points, closed);
        if (pts.Count < 2) return BezierPath.FromPolyline(pts, false);
        if (pts.Count == 2 || (closed && pts.Count < 4)) return BezierPath.FromPolyline(pts, closed);
        tolerance = Math.Max(0.05, tolerance);
        double err2 = tolerance * tolerance;

        var corners = cornerAngle < 180 ? FindCorners(pts, closed, cornerAngle) : new List<int>();

        if (!closed)
        {
            var cut = new List<int> { 0 };
            cut.AddRange(corners.Where(c => c > 0 && c < pts.Count - 1));
            cut.Add(pts.Count - 1);
            return Assemble(pts, cut, err2, closed: false, closedSmoothSeam: false);
        }

        if (corners.Count == 0)
        {
            // Smooth loop: fit it as an open curve from point 0 back to point 0 with matching end tangents.
            var loop = new List<Vec2>(pts) { pts[0] };
            var tan = (pts[1] - pts[^1]).Normalized();
            var segs = new List<(Vec2, Vec2, Vec2, Vec2)>();
            FitCubic(loop, 0, loop.Count - 1, tan, tan * -1, err2, segs);
            var path = ToNodes(segs, closedLoop: true);
            path.Nodes[0].Kind = NodeKind.Smooth;
            return path;
        }

        // Loop with corners: rotate so it starts at a corner, then fit between corners.
        int start = corners[0];
        var rotated = pts.Skip(start).Concat(pts.Take(start)).ToList();
        var cutsRot = corners.Select(c => (c - start + pts.Count) % pts.Count).OrderBy(c => c).ToList();
        rotated.Add(rotated[0]);
        cutsRot.Add(rotated.Count - 1);
        return Assemble(rotated, cutsRot, err2, closed: true, closedSmoothSeam: false);
    }

    /// <summary>Fits one cubic to the points with fixed end tangents (used when deleting a node).</summary>
    public static (Vec2 P0, Vec2 P1, Vec2 P2, Vec2 P3) FitSingle(List<Vec2> pts, Vec2 tan1, Vec2 tan2)
    {
        if (pts.Count < 3)
        {
            double d = Vec2.Distance(pts[0], pts[^1]) / 3;
            return (pts[0], pts[0] + tan1 * d, pts[^1] + tan2 * d, pts[^1]);
        }
        var u = ChordLengthParameterize(pts, 0, pts.Count - 1);
        var bez = GenerateBezier(pts, 0, pts.Count - 1, u, tan1, tan2);
        for (int i = 0; i < 4; i++)
        {
            u = Reparameterize(pts, 0, pts.Count - 1, u, bez);
            bez = GenerateBezier(pts, 0, pts.Count - 1, u, tan1, tan2);
        }
        return bez;
    }

    private static BezierPath Assemble(List<Vec2> pts, List<int> cuts, double err2, bool closed, bool closedSmoothSeam)
    {
        var allNodes = new List<BezierNode>();
        for (int c = 0; c < cuts.Count - 1; c++)
        {
            int a = cuts[c], b = cuts[c + 1];
            if (b - a < 1) continue;
            var segs = new List<(Vec2, Vec2, Vec2, Vec2)>();
            if (b - a == 1)
            {
                segs.Add((pts[a], pts[a], pts[b], pts[b])); // straight
            }
            else
            {
                FitCubic(pts, a, b, LeftTangent(pts, a, b), RightTangent(pts, a, b), err2, segs);
            }
            var piece = ToNodes(segs, closedLoop: false).Nodes;
            if (allNodes.Count > 0)
            {
                // Join: the last node of the previous piece and the first of this one are the same corner.
                var joint = allNodes[^1];
                joint.Out = piece[0].Out;
                joint.Kind = NodeKind.Corner;
                piece.RemoveAt(0);
            }
            else
            {
                piece[0].Kind = NodeKind.Corner;
            }
            allNodes.AddRange(piece);
        }
        if (allNodes.Count > 0) allNodes[^1].Kind = NodeKind.Corner;

        if (closed && allNodes.Count > 1)
        {
            // Last node coincides with the first; merge them.
            var last = allNodes[^1];
            allNodes[0].In = last.In;
            allNodes[0].Kind = closedSmoothSeam ? NodeKind.Smooth : NodeKind.Corner;
            allNodes.RemoveAt(allNodes.Count - 1);
        }
        if (!closed && allNodes.Count > 0)
        {
            allNodes[0].In = allNodes[0].Pos;
            allNodes[^1].Out = allNodes[^1].Pos;
        }
        return new BezierPath(allNodes, closed && allNodes.Count >= 2);
    }

    private static BezierPath ToNodes(List<(Vec2 p0, Vec2 p1, Vec2 p2, Vec2 p3)> segs, bool closedLoop)
    {
        var nodes = new List<BezierNode>();
        for (int i = 0; i < segs.Count; i++)
        {
            var s = segs[i];
            if (i == 0) nodes.Add(new BezierNode(s.p0, s.p0, s.p1, NodeKind.Smooth));
            else nodes[^1].Out = s.p1;
            nodes.Add(new BezierNode(s.p3, s.p2, s.p3, NodeKind.Smooth));
        }
        if (closedLoop && nodes.Count > 1)
        {
            nodes[0].In = nodes[^1].In;
            nodes.RemoveAt(nodes.Count - 1);
            return new BezierPath(nodes, true);
        }
        return new BezierPath(nodes, false);
    }

    // ------------------------------------------------------------------ corner detection

    private static List<int> FindCorners(List<Vec2> pts, bool closed, double cornerAngle)
    {
        const int k = 4; // look this many points (~px) either side
        int n = pts.Count;
        var angle = new double[n];
        for (int i = 0; i < n; i++)
        {
            int a = i - k, b = i + k;
            if (!closed && (a < 0 || b >= n)) continue;
            var pa = pts[(a % n + n) % n];
            var pb = pts[b % n];
            var d1 = (pts[i] - pa).Normalized();
            var d2 = (pb - pts[i]).Normalized();
            if (d1.LengthSquared < 1e-12 || d2.LengthSquared < 1e-12) continue;
            angle[i] = Math.Acos(Math.Clamp(Vec2.Dot(d1, d2), -1, 1)) * 180 / Math.PI;
        }
        var corners = new List<int>();
        for (int i = 0; i < n; i++)
        {
            if (angle[i] < cornerAngle) continue;
            bool isMax = true;
            // Suppress weaker corners within 2k points so one bend gives one node.
            for (int j = -2 * k; j <= 2 * k && isMax; j++)
            {
                if (j == 0) continue;
                int q = i + j;
                if (!closed && (q < 0 || q >= n)) continue;
                q = (q % n + n) % n;
                if (angle[q] > angle[i] || (angle[q] == angle[i] && j < 0)) isMax = false;
            }
            if (isMax) corners.Add(i);
        }
        return corners;
    }

    // ------------------------------------------------------------------ Schneider

    private static void FitCubic(List<Vec2> d, int first, int last, Vec2 tHat1, Vec2 tHat2, double err2,
        List<(Vec2, Vec2, Vec2, Vec2)> output)
    {
        int nPts = last - first + 1;
        if (nPts == 2)
        {
            double dist = Vec2.Distance(d[first], d[last]) / 3;
            output.Add((d[first], d[first] + tHat1 * dist, d[last] + tHat2 * dist, d[last]));
            return;
        }

        var u = ChordLengthParameterize(d, first, last);
        var bez = GenerateBezier(d, first, last, u, tHat1, tHat2);
        var (maxErr, split) = ComputeMaxError(d, first, last, bez, u);
        if (maxErr < err2)
        {
            output.Add(bez);
            return;
        }

        if (maxErr < err2 * 16)
        {
            for (int i = 0; i < 6; i++)
            {
                var uPrime = Reparameterize(d, first, last, u, bez);
                bez = GenerateBezier(d, first, last, uPrime, tHat1, tHat2);
                (maxErr, split) = ComputeMaxError(d, first, last, bez, uPrime);
                if (maxErr < err2)
                {
                    output.Add(bez);
                    return;
                }
                u = uPrime;
            }
        }

        split = Math.Clamp(split, first + 1, last - 1);
        var tHatCenter = CenterTangent(d, split, first, last);
        FitCubic(d, first, split, tHat1, tHatCenter, err2, output);
        FitCubic(d, split, last, tHatCenter * -1, tHat2, err2, output);
    }

    private static Vec2 LeftTangent(List<Vec2> d, int first, int last)
    {
        int j = Math.Min(first + 3, last);
        return (d[j] - d[first]).Normalized();
    }

    private static Vec2 RightTangent(List<Vec2> d, int first, int last)
    {
        int j = Math.Max(last - 3, first);
        return (d[j] - d[last]).Normalized();
    }

    private static Vec2 CenterTangent(List<Vec2> d, int center, int first, int last)
    {
        int a = Math.Max(first, center - 2), b = Math.Min(last, center + 2);
        var v = (d[a] - d[b]).Normalized();
        return v.LengthSquared < 1e-12 ? (d[center - 1] - d[center + 1]).Normalized() : v;
    }

    private static double[] ChordLengthParameterize(List<Vec2> d, int first, int last)
    {
        var u = new double[last - first + 1];
        for (int i = first + 1; i <= last; i++) u[i - first] = u[i - first - 1] + Vec2.Distance(d[i], d[i - 1]);
        double total = u[^1];
        if (total < 1e-12) return u;
        for (int i = 1; i < u.Length; i++) u[i] /= total;
        return u;
    }

    private static (Vec2, Vec2, Vec2, Vec2) GenerateBezier(List<Vec2> d, int first, int last, double[] u, Vec2 tHat1, Vec2 tHat2)
    {
        double c00 = 0, c01 = 0, c11 = 0, x0 = 0, x1 = 0;
        var p0 = d[first];
        var p3 = d[last];
        for (int i = 0; i < u.Length; i++)
        {
            double t = u[i], mt = 1 - t;
            double b0 = mt * mt * mt, b1 = 3 * t * mt * mt, b2 = 3 * t * t * mt, b3 = t * t * t;
            var a1 = tHat1 * b1;
            var a2 = tHat2 * b2;
            c00 += Vec2.Dot(a1, a1);
            c01 += Vec2.Dot(a1, a2);
            c11 += Vec2.Dot(a2, a2);
            var tmp = d[first + i] - (p0 * (b0 + b1) + p3 * (b2 + b3));
            x0 += Vec2.Dot(a1, tmp);
            x1 += Vec2.Dot(a2, tmp);
        }
        double det = c00 * c11 - c01 * c01;
        double alphaL = 0, alphaR = 0;
        if (Math.Abs(det) > 1e-12)
        {
            alphaL = (x0 * c11 - x1 * c01) / det;
            alphaR = (c00 * x1 - c01 * x0) / det;
        }
        double segLength = Vec2.Distance(p0, p3);
        double eps = 1e-6 * segLength;
        if (alphaL < eps || alphaR < eps || alphaL > segLength * 3 || alphaR > segLength * 3)
        {
            double dist = segLength / 3;
            return (p0, p0 + tHat1 * dist, p3 + tHat2 * dist, p3);
        }
        return (p0, p0 + tHat1 * alphaL, p3 + tHat2 * alphaR, p3);
    }

    private static double[] Reparameterize(List<Vec2> d, int first, int last, double[] u, (Vec2 p0, Vec2 p1, Vec2 p2, Vec2 p3) bez)
    {
        var r = new double[u.Length];
        for (int i = 0; i < u.Length; i++) r[i] = NewtonRaphson(bez, d[first + i], u[i]);
        return r;
    }

    private static double NewtonRaphson((Vec2 p0, Vec2 p1, Vec2 p2, Vec2 p3) b, Vec2 p, double t)
    {
        var q = BezierPath.Eval(b.p0, b.p1, b.p2, b.p3, t);
        // First and second derivatives.
        var d1a = (b.p1 - b.p0) * 3; var d1b = (b.p2 - b.p1) * 3; var d1c = (b.p3 - b.p2) * 3;
        double mt = 1 - t;
        var q1 = d1a * (mt * mt) + d1b * (2 * mt * t) + d1c * (t * t);
        var d2a = (d1b - d1a) * 2; var d2b = (d1c - d1b) * 2;
        var q2 = d2a * mt + d2b * t;
        var diff = q - p;
        double num = Vec2.Dot(diff, q1);
        double den = Vec2.Dot(q1, q1) + Vec2.Dot(diff, q2);
        if (Math.Abs(den) < 1e-12) return t;
        return Math.Clamp(t - num / den, 0, 1);
    }

    private static (double, int) ComputeMaxError(List<Vec2> d, int first, int last, (Vec2 p0, Vec2 p1, Vec2 p2, Vec2 p3) b, double[] u)
    {
        int split = (last - first + 1) / 2 + first;
        double max = 0;
        for (int i = first + 1; i < last; i++)
        {
            var p = BezierPath.Eval(b.p0, b.p1, b.p2, b.p3, u[i - first]);
            double dist = (p - d[i]).LengthSquared;
            if (dist >= max) { max = dist; split = i; }
        }
        return (max, split);
    }

    private static List<Vec2> Dedupe(List<Vec2> pts, bool closed)
    {
        var r = new List<Vec2>(pts.Count);
        foreach (var p in pts)
            if (r.Count == 0 || (p - r[^1]).LengthSquared > 1e-10) r.Add(p);
        if (closed && r.Count > 2 && (r[0] - r[^1]).LengthSquared < 1e-10) r.RemoveAt(r.Count - 1);
        return r;
    }
}
