using ImageSkeletonizer.Core;
using Xunit;

namespace ImageSkeletonizer.Tests;

public class BezierTests
{
    private static List<Vec2> Arc(double cx, double cy, double r, double a0, double a1, int n) =>
        Enumerable.Range(0, n + 1).Select(i =>
        {
            double a = a0 + (a1 - a0) * i / n;
            return new Vec2(cx + r * Math.Cos(a), cy + r * Math.Sin(a));
        }).ToList();

    private static double MaxDeviation(BezierPath path, List<Vec2> points) =>
        points.Max(p => path.Nearest(p).Distance);

    [Fact]
    public void FitStaysWithinTolerance()
    {
        var pts = Arc(100, 100, 80, 0, Math.PI * 1.5, 400);
        var path = BezierFitter.Fit(pts, closed: false, tolerance: 0.5, cornerAngle: 180);
        Assert.True(MaxDeviation(path, pts) < 0.6);
        Assert.InRange(path.Nodes.Count, 2, 8); // a smooth arc needs only a few nodes
        Assert.Equal(pts[0], path.Start);
        Assert.Equal(pts[^1], path.End);
    }

    [Fact]
    public void ClosedCircleIsSmoothLoop()
    {
        var pts = Arc(100, 100, 60, 0, Math.PI * 2, 380);
        pts.RemoveAt(pts.Count - 1);
        var path = BezierFitter.Fit(pts, closed: true, tolerance: 0.5, cornerAngle: 60);
        Assert.True(path.Closed);
        Assert.All(path.Nodes, n => Assert.Equal(NodeKind.Smooth, n.Kind));
        Assert.True(MaxDeviation(path, pts) < 0.6);
    }

    [Fact]
    public void SharpTurnBecomesCornerNode()
    {
        // A "V": down-right then up-right with a sharp turn at (50, 50).
        var pts = new List<Vec2>();
        for (int i = 0; i <= 50; i++) pts.Add(new Vec2(i, i));
        for (int i = 1; i <= 50; i++) pts.Add(new Vec2(50 + i, 50 - i));
        var path = BezierFitter.Fit(pts, false, 0.5, cornerAngle: 60);
        var corner = Assert.Single(path.Nodes.Skip(1).SkipLast(1));
        Assert.Equal(NodeKind.Corner, corner.Kind);
        Assert.True(Vec2.Distance(corner.Pos, new Vec2(50, 50)) < 1.5);
    }

    [Fact]
    public void InsertingANodeKeepsTheShape()
    {
        var pts = Arc(0, 0, 50, 0, Math.PI, 200);
        var path = BezierFitter.Fit(pts, false, 0.3, 180);
        var before = path.Flatten();
        int count = path.Nodes.Count;
        int idx = path.InsertNode(0, 0.37);
        Assert.Equal(count + 1, path.Nodes.Count);
        Assert.Equal(1, idx);
        Assert.Equal(NodeKind.Smooth, path.Nodes[idx].Kind);
        Assert.True(before.Max(p => path.Nearest(p).Distance) < 0.05);
    }

    [Fact]
    public void DeletingANodeRefitsCloselyAndKeepsEnds()
    {
        var pts = Arc(0, 0, 50, 0, Math.PI, 200);
        var path = BezierFitter.Fit(pts, false, 0.3, 180);
        path.InsertNode(0, 0.5);
        int count = path.Nodes.Count;
        var start = path.Start;
        var end = path.End;
        Assert.True(path.DeleteNode(1));
        Assert.Equal(count - 1, path.Nodes.Count);
        Assert.Equal(start, path.Start);
        Assert.Equal(end, path.End);
        Assert.True(MaxDeviation(path, pts) < 1.5);
    }

    [Fact]
    public void DeletingDownToOneNodeReportsPathGone()
    {
        var path = BezierPath.FromPolyline(new[] { new Vec2(0, 0), new Vec2(10, 0) }, false);
        Assert.False(path.DeleteNode(0));
    }

    [Fact]
    public void SmoothHandleDragMirrorsDirectionButKeepsLength()
    {
        var node = new BezierNode(new Vec2(10, 10), new Vec2(5, 10), new Vec2(20, 10), NodeKind.Smooth);
        var path = new BezierPath(new List<BezierNode>
        {
            new(new Vec2(0, 10), NodeKind.Corner), node, new(new Vec2(30, 10), NodeKind.Corner),
        }, false);
        path.MoveHandle(1, outHandle: true, to: new Vec2(10, 20), independent: false);
        Assert.Equal(new Vec2(10, 20), node.Out);
        Assert.True(Vec2.Distance(node.In, new Vec2(10, 5)) < 1e-9); // opposite direction, original length 5

        path.MoveHandle(1, outHandle: true, to: new Vec2(20, 20), independent: true);
        Assert.Equal(NodeKind.Corner, node.Kind);
        Assert.True(Vec2.Distance(node.In, new Vec2(10, 5)) < 1e-9); // untouched when independent
    }

    [Fact]
    public void MakingACornerSmoothCreatesHandles()
    {
        var path = BezierPath.FromPolyline(new[] { new Vec2(0, 0), new Vec2(10, 10), new Vec2(20, 0) }, false);
        path.SetKind(1, NodeKind.Smooth);
        var n = path.Nodes[1];
        Assert.NotEqual(n.Pos, n.In);
        Assert.NotEqual(n.Pos, n.Out);
        var a = (n.Pos - n.In).Normalized();
        var b = (n.Out - n.Pos).Normalized();
        Assert.True(Vec2.Dot(a, b) > 0.999); // collinear
    }

    [Fact]
    public void ReversedSwapsHandles()
    {
        var path = BezierFitter.Fit(Arc(0, 0, 30, 0, 2, 100), false, 0.5, 180);
        var r = path.Reversed();
        Assert.Equal(path.Start, r.End);
        Assert.Equal(path.Nodes[0].Out, r.Nodes[^1].In);
        Assert.True(path.Flatten().Max(p => r.Nearest(p).Distance) < 0.05);
    }

    [Fact]
    public void SvgUsesCurvesAndStraightLines()
    {
        var curved = BezierFitter.Fit(Arc(50, 50, 30, 0, 2, 100), false, 0.5, 180);
        var straight = BezierPath.FromPolyline(new[] { new Vec2(0, 0), new Vec2(10, 0), new Vec2(10, 10) }, true);
        var svg = SvgWriter.Write(new List<BezierPath> { curved, straight }, 100, 100, new SvgOptions());
        Assert.Contains(" C", svg);
        Assert.Contains("M0 0 L10 0 L10 10 Z", svg);
    }
}
