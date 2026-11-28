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

public class DotTests
{
    private static List<BezierPath> Run(Action<SkiaSharp.SKCanvas> draw, VectorOptions? vo = null)
    {
        using var bmp = new SkiaSharp.SKBitmap(new SkiaSharp.SKImageInfo(300, 200));
        using (var c = new SkiaSharp.SKCanvas(bmp))
        {
            c.Clear(SkiaSharp.SKColors.White);
            draw(c);
        }
        using var data = bmp.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        var img = GrayImage.Load(new MemoryStream(data.ToArray()));
        return Vectorizer.Vectorize(Raster.Process(img, new RasterOptions()), vo ?? new VectorOptions());
    }

    private static SkiaSharp.SKPaint Fill => new() { Color = SkiaSharp.SKColors.Black, IsAntialias = true };
    private static SkiaSharp.SKPaint Line => new() { Color = SkiaSharp.SKColors.Black, IsAntialias = true, Style = SkiaSharp.SKPaintStyle.Stroke, StrokeWidth = 5, StrokeCap = SkiaSharp.SKStrokeCap.Round };

    /// <summary>A small closed path: returns its centre and mean radius.</summary>
    private static bool IsDotCircle(BezierPath p, out Vec2 center, out double r)
    {
        center = default; r = 0;
        if (!p.Closed) return false;
        var pts = p.Flatten();
        center = new Vec2(pts.Average(v => v.X), pts.Average(v => v.Y));
        var c = center;
        r = pts.Average(v => Vec2.Distance(v, c));
        return r < 20;
    }

    private static bool IsPerfectCircle(BezierPath p)
    {
        if (!p.Closed || p.Nodes.Count != 4) return false;
        var c = new Vec2(p.Nodes.Average(n => n.Pos.X), p.Nodes.Average(n => n.Pos.Y));
        var rs = p.Nodes.Select(n => Vec2.Distance(n.Pos, c)).ToList();
        return rs.Max() - rs.Min() < 1e-6;
    }

    [Fact]
    public void FilledDotBecomesCircleOfTheSameSize()
    {
        var paths = Run(c => c.DrawCircle(100, 80, 6, Fill));
        var p = Assert.Single(paths);
        Assert.True(IsDotCircle(p, out var center, out var r));
        Assert.True(Vec2.Distance(center, new Vec2(100, 80)) < 0.75);
        Assert.InRange(r, 5, 7.5);
    }

    [Fact]
    public void DotsAreDroppedWhenTheOptionIsOff()
    {
        var paths = Run(c => c.DrawCircle(100, 80, 6, Fill), new VectorOptions { DotsAsCircles = false });
        Assert.DoesNotContain(paths, p => IsDotCircle(p, out _, out _));
    }

    [Fact]
    public void DotTouchingALineOnlyAtItsSoftEdgeIsStillADot()
    {
        // A dot whose anti-aliased edge just touches a line (like an eye drawn close to a head outline).
        void Draw(SkiaSharp.SKCanvas c)
        {
            c.DrawLine(40, 60, 260, 60, Line);
            c.DrawCircle(120, 66.6f, 3.4f, Fill);
        }
        // Precondition: in the full ink mask the dot and line are one blob; only the dark core separates them.
        using (var bmp = new SkiaSharp.SKBitmap(new SkiaSharp.SKImageInfo(300, 200)))
        {
            using (var c = new SkiaSharp.SKCanvas(bmp)) { c.Clear(SkiaSharp.SKColors.White); Draw(c); }
            using var data = bmp.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
            var r = Raster.Process(GrayImage.Load(new MemoryStream(data.ToArray())), new RasterOptions());
            Assert.Equal(1, Components(r.Binary, r.Width, r.Height));
            Assert.Equal(2, Components(r.Core, r.Width, r.Height));
        }

        var paths = Run(Draw);
        Assert.Single(paths, p => IsDotCircle(p, out _, out _));
        var line = Assert.Single(paths, p => !IsDotCircle(p, out _, out _));
        Assert.True(line.Length > 200); // the line itself is intact
    }

    private static int Components(byte[] m, int w, int h)
    {
        var seen = new bool[m.Length];
        int n = 0;
        var st = new Stack<int>();
        for (int i = 0; i < m.Length; i++)
        {
            if (m[i] == 0 || seen[i]) continue;
            n++;
            st.Push(i); seen[i] = true;
            while (st.Count > 0)
            {
                int p = st.Pop(), x = p % w, y = p / w;
                for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int nx = x + dx, ny = y + dy;
                    if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                    int q = ny * w + nx;
                    if (m[q] == 0 || seen[q]) continue;
                    seen[q] = true; st.Push(q);
                }
            }
        }
        return n;
    }

    [Fact]
    public void ShortDashesAndLinesStayLines()
    {
        var paths = Run(c =>
        {
            c.DrawLine(40, 60, 70, 60, Line);   // short dash, 6x as long as wide
            c.DrawLine(40, 120, 260, 120, Line);
        });
        Assert.Equal(2, paths.Count);
        Assert.DoesNotContain(paths, p => IsDotCircle(p, out _, out _));
    }

    [Fact]
    public void RoundDotOutlineIsRoundAndCloseToTheDotEdge()
    {
        var paths = Run(c => c.DrawCircle(100, 80, 6, Fill));
        var p = Assert.Single(paths);
        var pts = p.Flatten();
        var radii = pts.Select(v => Vec2.Distance(v, new Vec2(100, 80))).ToList();
        Assert.InRange(radii.Min(), 5.0, 7.0);
        Assert.InRange(radii.Max(), 5.0, 7.0);
    }

    [Fact]
    public void OvalDotKeepsItsShape()
    {
        var paths = Run(c => c.DrawOval(150, 100, 7, 3.5f, Fill));
        var p = Assert.Single(paths);
        Assert.True(p.Closed);
        var pts = p.Flatten();
        double w = pts.Max(v => v.X) - pts.Min(v => v.X);
        double h = pts.Max(v => v.Y) - pts.Min(v => v.Y);
        Assert.InRange(w, 12.5, 15.5);
        Assert.InRange(h, 6, 8.5);
        Assert.False(IsPerfectCircle(p));
    }

    [Fact]
    public void RoundDotsOptionGivesPerfectCircles()
    {
        var paths = Run(c => c.DrawOval(150, 100, 7, 3.5f, Fill), new VectorOptions { DotsFollowOutline = false });
        Assert.True(IsPerfectCircle(Assert.Single(paths)));
    }

    [Fact]
    public void CircleSizeFollowsPercentage()
    {
        var paths = Run(c => c.DrawCircle(100, 80, 6, Fill), new VectorOptions { DotSizePercent = 50 });
        Assert.True(IsDotCircle(Assert.Single(paths), out _, out var r));
        Assert.InRange(r, 2.5, 3.75);
    }
}

public class SuggestionTests
{
    private static RasterResult Raster(Action<SkiaSharp.SKCanvas, SkiaSharp.SKPaint> draw)
    {
        using var bmp = new SkiaSharp.SKBitmap(new SkiaSharp.SKImageInfo(300, 200));
        using (var c = new SkiaSharp.SKCanvas(bmp))
        using (var paint = new SkiaSharp.SKPaint { Color = SkiaSharp.SKColors.Black, IsAntialias = true, Style = SkiaSharp.SKPaintStyle.Stroke, StrokeWidth = 5, StrokeCap = SkiaSharp.SKStrokeCap.Round })
        {
            c.Clear(SkiaSharp.SKColors.White);
            draw(c, paint);
        }
        using var data = bmp.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        return ImageSkeletonizer.Core.Raster.Process(GrayImage.Load(new MemoryStream(data.ToArray())), new RasterOptions());
    }

    [Fact]
    public void ShortBranchThatWasPrunedIsSuggestedAndConnectsToTheLine()
    {
        // A long line with a short branch (like a mouth line off a snout); the branch is pruned as a spur.
        var r = Raster((c, p) =>
        {
            c.DrawLine(30, 100, 270, 100, p);
            c.DrawLine(150, 100, 160, 88, p);
        });
        var o = new VectorOptions { MinSpurLength = 20 }; // make sure the branch is pruned
        var paths = Vectorizer.Vectorize(r, o);
        var line = Assert.Single(paths);

        var sug = new LineSuggester(r, o).SuggestAt(paths, new Vec2(158, 90), 12);
        Assert.NotNull(sug);
        Assert.False(sug!.Closed);
        // One end reaches the existing line (y = 100.5), the other the branch tip.
        var ends = new[] { sug.Start, sug.End };
        Assert.Contains(ends, e => line.Nearest(e).Distance < 0.6);
        Assert.Contains(ends, e => Vec2.Distance(e, new Vec2(160.5, 88.5)) < 4);
    }

    [Fact]
    public void LineRunningCloseToAnotherIsStillSuggested()
    {
        // Two parallel strokes 9 px apart (centre to centre); only one has a path.
        var r = Raster((c, p) =>
        {
            c.DrawLine(30, 100, 270, 100, p);
            c.DrawLine(60, 109, 240, 109, p);
        });
        var o = new VectorOptions();
        var paths = Vectorizer.Vectorize(r, o);
        Assert.Equal(2, paths.Count);
        paths.RemoveAll(p => p.Start.Y > 105);
        var sug = new LineSuggester(r, o).SuggestAt(paths, new Vec2(150, 110), 12);
        Assert.NotNull(sug);
        Assert.True(sug!.Length > 150);
    }

    [Fact]
    public void NoSuggestionAlongACoveredLineOrInEmptySpace()
    {
        var r = Raster((c, p) => c.DrawLine(30, 100, 270, 100, p));
        var o = new VectorOptions();
        var paths = Vectorizer.Vectorize(r, o);
        var s = new LineSuggester(r, o);
        Assert.Null(s.SuggestAt(paths, new Vec2(150, 101), 12));
        Assert.Null(s.SuggestAt(paths, new Vec2(150, 40), 12));
    }

    [Fact]
    public void DeletedLineIsSuggestedAgainAndDisappearsOnceAdded()
    {
        var r = Raster((c, p) =>
        {
            c.DrawLine(30, 60, 270, 60, p);
            c.DrawLine(30, 140, 270, 140, p);
        });
        var o = new VectorOptions();
        var paths = Vectorizer.Vectorize(r, o);
        Assert.Equal(2, paths.Count);
        paths.RemoveAll(p => p.Start.Y > 100); // the user deleted the lower line

        var s = new LineSuggester(r, o);
        var sug = s.SuggestAt(paths, new Vec2(150, 142), 12);
        Assert.NotNull(sug);
        Assert.True(sug!.Length > 220);

        paths.Add(sug);
        s.Invalidate();
        Assert.Null(s.SuggestAt(paths, new Vec2(150, 142), 12));
    }
}

public class ProjectFileTests
{
    private static byte[] DrawingPng()
    {
        using var bmp = new SkiaSharp.SKBitmap(new SkiaSharp.SKImageInfo(240, 160));
        using (var c = new SkiaSharp.SKCanvas(bmp))
        using (var p = new SkiaSharp.SKPaint { Color = SkiaSharp.SKColors.Black, IsAntialias = true, Style = SkiaSharp.SKPaintStyle.Stroke, StrokeWidth = 5 })
        {
            c.Clear(SkiaSharp.SKColors.White);
            c.DrawLine(20, 80, 220, 80, p);
            c.DrawCircle(120, 80, 40, p);
        }
        using var data = bmp.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    [Fact]
    public void ProjectStoresUncompressedThumbnailAsFirstEntry()
    {
        var png = DrawingPng();
        var project = new SkeletonProject { ImageFileName = "d.png", ImageBytes = png, ImageWidth = 240, ImageHeight = 160, Paths = new(), Settings = new ExportSettings() };
        var ms = new MemoryStream();
        project.Save(ms);

        ms.Position = 0;
        using (var zip = new System.IO.Compression.ZipArchive(ms, System.IO.Compression.ZipArchiveMode.Read, leaveOpen: true))
        {
            var first = zip.Entries[0];
            Assert.Equal(ProjectThumbnail.EntryName, first.FullName);
            Assert.Equal(first.Length, first.CompressedLength); // stored, so native readers need no inflate
        }
        ms.Position = 0;
        var thumb = SkeletonProject.ReadThumbnail(ms);
        Assert.NotNull(thumb);
        using var bmp = SkiaSharp.SKBitmap.Decode(thumb);
        Assert.Equal(240, bmp.Width); // never upscaled
        Assert.Equal(160, bmp.Height);

        // External thumbnailer entry point honours the requested size.
        var dir = Directory.CreateTempSubdirectory().FullName;
        var isk = Path.Combine(dir, "t.isk");
        File.WriteAllBytes(isk, ms.ToArray());
        var outPng = Path.Combine(dir, "t.png");
        Assert.True(ProjectThumbnail.WriteThumbnail(isk, outPng, 64));
        using var small = SkiaSharp.SKBitmap.Decode(outPng);
        Assert.Equal(64, small.Width);
    }

    [Fact]
    public void ProjectRoundTripsImageSettingsAndEditedPathsExactly()
    {
        var png = DrawingPng();
        var raster = Raster.Process(GrayImage.Load(new MemoryStream(png)), new RasterOptions { FillHolesArea = 20 });
        var vo = new VectorOptions { FitTolerance = 0.8, JoinAtJunctions = false };
        var paths = Vectorizer.Vectorize(raster, vo);

        // Simulate hand edits: move a node, make one a corner, add a drawn straight line.
        paths[0].Nodes[0].MoveBy(new Vec2(3.25, -1.5));
        paths[0].SetKind(0, NodeKind.Corner);
        paths.Add(BezierPath.FromPolyline(new[] { new Vec2(10.123456, 10), new Vec2(50, 30), new Vec2(10, 60) }, true));

        var project = new SkeletonProject
        {
            ImageFileName = "drawing.png",
            ImageBytes = png,
            ImageWidth = raster.Width,
            ImageHeight = raster.Height,
            Paths = paths,
            Settings = new ExportSettings
            {
                Raster = new RasterOptions { FillHolesArea = 20 },
                Vector = vo,
                Svg = new SvgOptions { WidthMm = 87.5, StrokeWidthMm = 0.3 },
                ThresholdUsed = raster.ThresholdUsed,
                ManualEdits = 3,
                AppVersion = "1.7.0",
            },
        };

        var ms = new MemoryStream();
        project.Save(ms);
        ms.Position = 0;
        var back = SkeletonProject.Load(ms);

        Assert.Equal("drawing.png", back.ImageFileName);
        Assert.Equal(png, back.ImageBytes);
        Assert.Equal(240, back.ImageWidth);
        Assert.Equal(project.Settings.Raster, back.Settings.Raster);
        Assert.Equal(project.Settings.Vector, back.Settings.Vector);
        Assert.Equal(project.Settings.Svg, back.Settings.Svg);
        Assert.Equal(3, back.Settings.ManualEdits);
        Assert.Equal(raster.ThresholdUsed, back.Settings.ThresholdUsed);

        Assert.Equal(paths.Count, back.Paths.Count);
        for (int i = 0; i < paths.Count; i++)
        {
            Assert.Equal(paths[i].Closed, back.Paths[i].Closed);
            Assert.Equal(paths[i].Nodes.Count, back.Paths[i].Nodes.Count);
            for (int k = 0; k < paths[i].Nodes.Count; k++)
            {
                var a = paths[i].Nodes[k];
                var b = back.Paths[i].Nodes[k];
                Assert.Equal(a.Kind, b.Kind);
                Assert.True(Vec2.Distance(a.Pos, b.Pos) < 1e-4);
                Assert.True(Vec2.Distance(a.In, b.In) < 1e-4);
                Assert.True(Vec2.Distance(a.Out, b.Out) < 1e-4);
                // Straight (retracted) handles must stay exactly retracted so segments stay straight.
                Assert.Equal(a.In == a.Pos, b.In == b.Pos);
                Assert.Equal(a.Out == a.Pos, b.Out == b.Pos);
            }
        }
    }

    [Fact]
    public void ProjectContainsAReadyToUseSvg()
    {
        var png = DrawingPng();
        var project = new SkeletonProject
        {
            ImageFileName = "d.png", ImageBytes = png, ImageWidth = 240, ImageHeight = 160,
            Paths = new List<BezierPath> { BezierPath.FromPolyline(new[] { new Vec2(0, 0), new Vec2(10, 10) }, false) },
            Settings = new ExportSettings(),
        };
        var ms = new MemoryStream();
        project.Save(ms);
        ms.Position = 0;
        using var zip = new System.IO.Compression.ZipArchive(ms);
        var names = zip.Entries.Select(e => e.FullName).ToList();
        Assert.Contains("project.json", names);
        Assert.Contains("image/d.png", names);
        Assert.Contains("cut.svg", names);
        using var r = new StreamReader(zip.GetEntry("cut.svg")!.Open());
        Assert.Contains("M0 0 L10 10", r.ReadToEnd());
    }

    [Fact]
    public void NonProjectFileIsRejectedClearly()
    {
        var ms = new MemoryStream();
        using (var zip = new System.IO.Compression.ZipArchive(ms, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
            zip.CreateEntry("something.txt");
        ms.Position = 0;
        var ex = Assert.Throws<InvalidDataException>(() => SkeletonProject.Load(ms));
        Assert.Contains("project.json", ex.Message);
    }
}

public class EditTrackingTests
{
    [Fact]
    public void FingerprintChangesOnlyWhenGeometryChanges()
    {
        var a = BezierFitter.Fit(Enumerable.Range(0, 60).Select(i => new Vec2(i, Math.Sin(i / 9.0) * 10)).ToList(), false, 0.5, 60);
        var b = BezierPath.FromPolyline(new[] { new Vec2(0, 50), new Vec2(40, 50) }, false);
        var list = new List<BezierPath> { a, b };
        string f0 = BezierPath.Fingerprint(list);
        Assert.Equal(f0, BezierPath.Fingerprint(list.Select(p => p.Clone())));
        a.Nodes[1].MoveBy(new Vec2(0.5, 0));
        Assert.NotEqual(f0, BezierPath.Fingerprint(list));
        a.Nodes[1].MoveBy(new Vec2(-0.5, 0));
        Assert.Equal(f0, BezierPath.Fingerprint(list));
        Assert.NotEqual(f0, BezierPath.Fingerprint(new[] { a })); // a deleted line counts as a change
    }

    [Fact]
    public void UserAddedSurvivesCloneReverseAndProjectFiles()
    {
        var p = BezierPath.FromPolyline(new[] { new Vec2(1, 1), new Vec2(9, 9) }, false);
        p.UserAdded = true;
        Assert.True(p.Clone().UserAdded);
        Assert.True(p.Reversed().UserAdded);

        var traced = BezierPath.FromPolyline(new[] { new Vec2(1, 5), new Vec2(9, 5) }, false);
        var project = new SkeletonProject
        {
            ImageFileName = "x.png", ImageBytes = new byte[] { 1, 2, 3 }, ImageWidth = 10, ImageHeight = 10,
            Paths = new List<BezierPath> { traced, p }, Settings = new ExportSettings(),
            TracedFingerprint = BezierPath.Fingerprint(new[] { traced }),
        };
        var ms = new MemoryStream();
        project.Save(ms);
        ms.Position = 0;
        var back = SkeletonProject.Load(ms);
        Assert.False(back.Paths[0].UserAdded);
        Assert.True(back.Paths[1].UserAdded);
        Assert.Equal(project.TracedFingerprint, back.TracedFingerprint);
        Assert.Equal(back.TracedFingerprint, BezierPath.Fingerprint(back.Paths.Where(x => !x.UserAdded)));
    }

    [Fact]
    public void CoverageSpotsAnAddedLineThatTheTraceNowDraws()
    {
        var traced = new List<BezierPath> { BezierPath.FromPolyline(new[] { new Vec2(10, 50), new Vec2(200, 50) }, false) };
        var duplicate = BezierPath.FromPolyline(new[] { new Vec2(30, 51), new Vec2(150, 49.5) }, false);
        var elsewhere = BezierPath.FromPolyline(new[] { new Vec2(30, 80), new Vec2(150, 80) }, false);
        var partly = BezierPath.FromPolyline(new[] { new Vec2(150, 50), new Vec2(200, 50), new Vec2(200, 120) }, false);
        Assert.True(PathCoverage.IsCoveredBy(duplicate, traced, null));
        Assert.False(PathCoverage.IsCoveredBy(elsewhere, traced, null));
        Assert.False(PathCoverage.IsCoveredBy(partly, traced, null));
    }
}

public class PathOpsTests
{
    private static BezierPath Line(params (double x, double y)[] pts) =>
        BezierPath.FromPolyline(pts.Select(p => new Vec2(p.x, p.y)), false);

    [Fact]
    public void SplitContinuesIntoTheStraighterHalf()
    {
        // q runs left to right; p comes down and to the right, meeting q in the middle.
        var q = Line((0, 0), (100, 0));
        int k = q.InsertNode(0, 0.5);
        var p = Line((20, -30), (50, 0));
        var (joined, rest) = PathOps.SplitAndContinue(p, pEndIsLast: true, q, k);

        Assert.Equal(new Vec2(20, -30), joined.Start);
        Assert.Equal(new Vec2(100, 0), joined.End);       // carried on to the right
        Assert.NotNull(rest);
        Assert.Equal(new Vec2(0, 0), rest!.Start);         // the left half stays, in q's direction
        Assert.Equal(new Vec2(50, 0), rest.End);
        Assert.Equal(NodeKind.Corner, joined.Nodes[1].Kind);
    }

    [Fact]
    public void SplitWorksFromEitherEndAndEitherDirection()
    {
        var q = Line((0, 0), (100, 0));
        int k = q.InsertNode(0, 0.5);
        // p's *first* node touches q, coming from the lower right going left.
        var p = Line((50, 0), (90, 30));
        var (joined, rest) = PathOps.SplitAndContinue(p, pEndIsLast: false, q, k);
        Assert.Equal(new Vec2(90, 30), joined.Start);
        Assert.Equal(new Vec2(0, 0), joined.End);
        Assert.Equal(new Vec2(100, 0), rest!.End);
    }

    [Fact]
    public void SplittingALoopUsesItAllUp()
    {
        var square = BezierPath.FromPolyline(new[] { new Vec2(0, 0), new Vec2(100, 0), new Vec2(100, 100), new Vec2(0, 100) }, true);
        int k = square.InsertNode(0, 0.5); // middle of the top edge (50, 0)
        var p = Line((20, -30), (50, 0));
        var (joined, rest) = PathOps.SplitAndContinue(p, true, square, k);
        Assert.Null(rest);
        Assert.False(joined.Closed);
        Assert.Equal(new Vec2(50, 0), joined.End);          // went all the way round
        Assert.Equal(new Vec2(100, 0), joined.Nodes[2].Pos); // turned right first (straighter)
        Assert.Equal(7, joined.Nodes.Count); // p's start, junction, 4 corners, junction again
    }

    [Fact]
    public void AddedFlagOnlyIfBothWereAdded()
    {
        var q = Line((0, 0), (100, 0));
        int k = q.InsertNode(0, 0.5);
        var p = Line((20, -30), (50, 0));
        p.UserAdded = true;
        Assert.False(PathOps.SplitAndContinue(p, true, q.Clone(), k).Joined.UserAdded);
        q.UserAdded = true;
        Assert.True(PathOps.SplitAndContinue(p, true, q, k).Joined.UserAdded);
    }
}

public class EndSnapTests
{
    private static BezierPath Line(params (double X, double Y)[] pts) =>
        BezierPath.FromPolyline(pts.Select(p => new Vec2(p.X, p.Y)).ToList(), false);

    [Fact]
    public void EndShortOfALineIsMovedOntoIt()
    {
        var paths = new List<BezierPath> { Line((0, 0), (100, 0)), Line((50, 2.5), (50, 50)) };
        var moves = EndSnapper.Apply(paths, 3);
        Assert.Single(moves);
        Assert.Equal(EndSnapKind.Attach, moves[0].Kind);
        Assert.Equal(2, paths.Count); // separate cuts
        Assert.True(Vec2.Distance(paths[1].Start, new Vec2(50, 0)) < 1e-6);
    }

    [Fact]
    public void EndGoesToTheClosestOfSeveralLines()
    {
        // A short line between two long ones: 2 px from the first, 2.5 px from the second.
        var paths = new List<BezierPath> { Line((0, 0), (200, 0)), Line((0, 4.5), (200, 4.5)), Line((50, 2), (150, 2)) };
        Assert.Equal(2, EndSnapper.Apply(paths, 3).Count);
        Assert.Equal(3, paths.Count);
        Assert.True(Vec2.Distance(paths[2].Start, new Vec2(50, 0)) < 1e-6);
        Assert.True(Vec2.Distance(paths[2].End, new Vec2(150, 0)) < 1e-6);
    }

    [Fact]
    public void EndsOutOfReachAreLeftAlone()
    {
        var paths = new List<BezierPath> { Line((0, 0), (100, 0)), Line((50, 3.5), (50, 50)) };
        Assert.Empty(EndSnapper.Apply(paths, 3));
        Assert.Equal(new Vec2(50, 3.5), paths[1].Start);
    }

    [Fact]
    public void EndsThatMeetAreJoinedIntoOneCut()
    {
        var paths = new List<BezierPath> { Line((0, 0), (100, 0)), Line((102, 0), (200, 50)) };
        var moves = EndSnapper.Apply(paths, 3);
        Assert.Equal(EndSnapKind.Join, Assert.Single(moves).Kind);
        var joined = Assert.Single(paths);
        Assert.False(joined.Closed);
        Assert.Equal(3, joined.Nodes.Count);
        Assert.Equal(new Vec2(0, 0), joined.Start);
        Assert.Equal(new Vec2(200, 50), joined.End);
    }

    [Fact]
    public void NearlyClosedShapeIsClosed()
    {
        var paths = new List<BezierPath> { Line((0, 0), (40, 0), (40, 40), (0, 40), (0, 2)) };
        Assert.Equal(EndSnapKind.Close, Assert.Single(EndSnapper.Apply(paths, 3)).Kind);
        Assert.True(paths[0].Closed);
        Assert.Equal(4, paths[0].Nodes.Count);
    }

    [Fact]
    public void LinesAreNotPulledOntoCutOutDots()
    {
        var dot = DotDetector.Circle(new Vec2(50, 10), 3);
        var paths = new List<BezierPath> { dot, Line((50, 6), (50, -40)) };
        Assert.Empty(EndSnapper.Apply(paths, 3));
    }

    [Fact]
    public void PreviewMatchesApplyAndLeavesNothingToDo()
    {
        var paths = new List<BezierPath>
        {
            Line((0, 0), (100, 0)), Line((20, 2), (20, 40)), Line((60, -1.5), (60, -40)), Line((101.5, 0.5), (160, 30)),
            Line((30, 42), (100, 42)), Line((20, 41), (25, 80)),
        };
        var before = paths.Select(p => p.Clone()).ToList();
        var preview = EndSnapper.Find(paths, 3);
        Assert.Equal(BezierPath.Fingerprint(before), BezierPath.Fingerprint(paths)); // Find changes nothing
        var applied = EndSnapper.Apply(paths, 3);
        Assert.Equal(preview, applied);
        Assert.NotEmpty(applied);
        Assert.Empty(EndSnapper.Find(paths, 3));
    }

    [Fact]
    public void ForksAlreadyLinkedThroughANearbyPointAreLeftAloneButMeetingEndsCombine()
    {
        // Like the crab: two forks 2.7 px apart that are both linked to the claw's start, so the outline is connected.
        var paths = new List<BezierPath>
        {
            Line((0, 0), (50, 0)),          // body, top: ends at j2
            Line((50, 0), (60, -5)),        // j2 -> j1
            Line((60, -5), (100, -30)),     // claw from j1
            Line((51, 2.5), (60, 40)),      // body, side: starts at j3
            Line((51, 2.5), (60, -5)),      // j3 -> j1
        };
        var all = EndSnapper.Apply(paths, 3);
        Assert.DoesNotContain(all, m => m.Kind is EndSnapKind.Attach or EndSnapKind.Join or EndSnapKind.Removed);
        Assert.Equal(2, all.Count(m => m.Kind == EndSnapKind.Combine)); // at j2 and at j3 only two ends meet
        Assert.Equal(3, paths.Count);
        Assert.Contains(paths, p => p.Nodes.Count == 3 && new[] { p.Start, p.End }.Contains(new Vec2(0, 0)));
        Assert.Empty(EndSnapper.Find(paths, 3));
    }

    [Fact]
    public void LooseJunctionStillMovesAsOne()
    {
        // Three lines meeting 2 px short of an unrelated line: the whole junction moves onto it.
        var paths = new List<BezierPath>
        {
            Line((0, 0), (100, 0)),
            Line((50, 2), (20, 40)), Line((50, 2), (50, 40)), Line((50, 2), (80, 40)),
        };
        var moves = EndSnapper.Apply(paths, 3);
        Assert.Equal(3, moves.Count(m => m.Kind == EndSnapKind.Attach));
        Assert.All(paths.Skip(1), p => Assert.True(Vec2.Distance(p.Start, new Vec2(50, 0)) < 1e-6));
    }

    [Fact]
    public void JoinAtEndPicksTheSmoothestContinuation()
    {
        var a = Line((0, 0), (10, 0));           // the selected line, ending at (10,0) heading east
        var up = Line((10, 0), (20, -8));        // ~39° turn
        var back = Line((10, 0), (2, 6));        // sharp turn back
        var paths = new List<BezierPath> { a, up, back };
        var joined = EndSnapper.JoinAtEnd(paths, a.Nodes[^1]);
        Assert.NotNull(joined);
        Assert.Equal(2, paths.Count);
        Assert.Contains(back, paths);
        Assert.Equal(new[] { new Vec2(0, 0), new Vec2(10, 0), new Vec2(20, -8) },
            (joined!.Start == new Vec2(0, 0) ? joined.Nodes : Enumerable.Reverse(joined.Nodes)).Select(n => n.Pos));
        Assert.Null(EndSnapper.JoinAtEnd(paths, joined.Nodes[0].Pos == new Vec2(0, 0) ? joined.Nodes[0] : joined.Nodes[^1])); // nothing at (0,0)
    }

    [Fact]
    public void JoinAllPairsTheSmoothestContinuationsEverywhere()
    {
        var paths = new List<BezierPath>
        {
            // A T: west and east line up, south stays on its own.
            Line((0, 0), (10, 0)), Line((10, 0), (20, 0)), Line((10, 0), (10, 10)),
            // A cross elsewhere: two straight pairs.
            Line((50, 0), (60, 0)), Line((60, 0), (70, 0)), Line((60, -10), (60, 0)), Line((60, 0), (60, 10)),
            // A lone line.
            Line((100, 0), (110, 5)),
        };
        var before = BezierPath.Fingerprint(paths);
        var plan = EndSnapper.FindJoins(paths);
        Assert.Equal(before, BezierPath.Fingerprint(paths)); // planning changes nothing
        Assert.Equal(3, plan.Count);
        Assert.All(plan, j => Assert.True(j.Turn < 1));
        var done = EndSnapper.JoinAllAtEnds(paths);
        Assert.Equal(plan.Select(j => j.At), done.Select(j => j.At));
        Assert.Equal(5, paths.Count); // 8 lines, 3 joins
        Assert.Contains(paths, p => new[] { p.Start, p.End }.Contains(new Vec2(0, 0)) && new[] { p.Start, p.End }.Contains(new Vec2(20, 0)));
        Assert.Contains(paths, p => new[] { p.Start, p.End }.Contains(new Vec2(60, -10)) && new[] { p.Start, p.End }.Contains(new Vec2(60, 10)));
        Assert.Empty(EndSnapper.FindJoins(paths));
    }

    [Fact]
    public void JoinForASelectedLineOnlyTouchesThatLine()
    {
        var a = Line((0, 0), (10, 0));
        var paths = new List<BezierPath> { a, Line((10, 0), (20, -8)), Line((10, 0), (2, 6)), Line((50, 0), (60, 0)), Line((60, 0), (70, 0)) };
        var plan = EndSnapper.FindJoins(paths, new[] { a.Nodes[0], a.Nodes[^1] });
        Assert.Single(plan); // only at a's east end; the pair at (60,0) is left alone
        EndSnapper.JoinEndsOf(paths, new[] { a.Nodes[0], a.Nodes[^1] });
        Assert.Equal(4, paths.Count);
    }

    [Fact]
    public void TracingJoinsTouchingLinesWhenEnabled()
    {
        // A T traced with Max bend 0: three separate lines unless touching ends are joined afterwards.
        int w = 80, h = 60;
        var skel = new byte[w * h];
        for (int x = 5; x < 75; x++) skel[10 * w + x] = 1;
        for (int y = 11; y < 55; y++) skel[y * w + 40] = 1;
        var o = new VectorOptions { Smooth = false, JoinMaxTurnDegrees = 0, SnapEndsDistance = 0 };
        Assert.Equal(3, Vectorizer.Vectorize(skel, w, h, o with { JoinTouchingEnds = false }).Count);
        var joined = Vectorizer.Vectorize(skel, w, h, o);
        Assert.Equal(2, joined.Count);
        Assert.Contains(joined, p => Math.Abs(p.Start.Y - p.End.Y) < 1 && Math.Abs(p.Start.X - p.End.X) > 60); // the bar, straight through
    }

    [Fact]
    public void TracingSnapsEndsWhenEnabled()
    {
        // A T where the stem stops 2 px short of the bar.
        int w = 80, h = 60;
        var skel = new byte[w * h];
        for (int x = 5; x < 75; x++) skel[10 * w + x] = 1;
        for (int y = 13; y < 55; y++) skel[y * w + 40] = 1;
        var off = Vectorizer.Vectorize(skel, w, h, new VectorOptions { Smooth = false, SnapEndsDistance = 0 });
        var on = Vectorizer.Vectorize(skel, w, h, new VectorOptions { Smooth = false, SnapEndsDistance = 3 });
        Assert.Equal(2, off.Count);
        var stem = on.Single(p => Math.Abs(p.Start.X - p.End.X) < 1);
        var top = stem.Start.Y < stem.End.Y ? stem.Start : stem.End;
        Assert.True(Math.Abs(top.Y - 10.5) < 1e-6, $"stem top at {top}");
    }
}

public class UpdateTests
{
    private const string Json = """
    [
      {"tag_name":"v1.16.0","name":"ImageSkeletonizer 1.16.0","draft":false,"prerelease":false,"published_at":"2026-12-10T10:00:00Z",
       "html_url":"https://github.com/timmehtimmeh/ImageSkeletonizer/releases/tag/v1.16.0","body":"- Newest thing\r\n- **Bold** item",
       "assets":[{"name":"ImageSkeletonizer-1.16.0-Windows-Setup.exe","browser_download_url":"https://example/w.exe","size":100},
                 {"name":"ImageSkeletonizer-1.16.0-macOS-AppleSilicon.zip","browser_download_url":"https://example/a.zip","size":200},
                 {"name":"ImageSkeletonizer-1.16.0-macOS-Intel.zip","browser_download_url":"https://example/i.zip","size":300}]},
      {"tag_name":"v1.17.0-beta","draft":false,"prerelease":true,"body":"beta"},
      {"tag_name":"v1.18.0","draft":true,"prerelease":false,"body":"draft"},
      {"tag_name":"nightly","draft":false,"prerelease":false,"body":"not a version"},
      {"tag_name":"v1.15.2","name":"","draft":false,"prerelease":false,"published_at":"2026-12-01T10:00:00Z","body":"- Middle fix","assets":[]},
      {"tag_name":"v1.15.0","draft":false,"prerelease":false,"body":"- Current"},
      {"tag_name":"v1.14.1","draft":false,"prerelease":false,"body":"- Older"}
    ]
    """;

    [Theory]
    [InlineData("v1.14.1", 1, 14, 1)]
    [InlineData("1.15", 1, 15, 0)]
    [InlineData("V2.0.0-beta", 2, 0, 0)]
    [InlineData("1.14.1+abc123", 1, 14, 1)]
    public void ParsesVersionTags(string tag, int major, int minor, int patch)
    {
        Assert.True(Updates.TryParseVersion(tag, out var v));
        Assert.Equal(new Version(major, minor, patch), v);
    }

    [Theory]
    [InlineData("nightly")]
    [InlineData("")]
    [InlineData("v1.x")]
    public void RejectsNonVersionTags(string tag) => Assert.False(Updates.TryParseVersion(tag, out _));

    [Fact]
    public void ReadsReleasesSkippingDraftsPrereleasesAndOddTags()
    {
        var r = Updates.ParseReleases(Json);
        Assert.Equal(new[] { "1.16.0", "1.15.2", "1.15.0", "1.14.1" }, r.Select(x => x.Version.ToString(3)));
        Assert.Equal("v1.15.2", r[1].Name); // empty name falls back to the tag
        Assert.Equal("- Newest thing\n- **Bold** item", r[0].Notes);
        Assert.Equal(3, r[0].Assets.Count);
    }

    [Fact]
    public void ChangelogListsEveryNewerVersionNewestFirst()
    {
        var newer = Updates.NewerThan(Updates.ParseReleases(Json), new Version(1, 15, 0));
        Assert.Equal(new[] { "1.16.0", "1.15.2" }, newer.Select(x => x.Version.ToString(3)));
        var log = Updates.Changelog(newer);
        Assert.StartsWith("## 1.16.0 (10 Dec 2026)\n- Newest thing", log);
        Assert.Contains("## 1.15.2 (1 Dec 2026)\n- Middle fix", log);
        Assert.DoesNotContain("Current", log);
        Assert.Empty(Updates.NewerThan(Updates.ParseReleases(Json), new Version(1, 16, 0)));
    }

    [Fact]
    public void PicksTheInstallerForThisComputer()
    {
        var latest = Updates.ParseReleases(Json)[0];
        Assert.EndsWith("Windows-Setup.exe", Updates.PickAsset(latest, true, false, System.Runtime.InteropServices.Architecture.X64)!.Name);
        Assert.EndsWith("Windows-Setup.exe", Updates.PickAsset(latest, true, false, System.Runtime.InteropServices.Architecture.Arm64)!.Name);
        Assert.EndsWith("AppleSilicon.zip", Updates.PickAsset(latest, false, true, System.Runtime.InteropServices.Architecture.Arm64)!.Name);
        Assert.EndsWith("Intel.zip", Updates.PickAsset(latest, false, true, System.Runtime.InteropServices.Architecture.X64)!.Name);
        Assert.Null(Updates.PickAsset(latest, false, false, System.Runtime.InteropServices.Architecture.X64)); // Linux
        Assert.Null(Updates.PickAsset(Updates.ParseReleases(Json)[1], true, false, System.Runtime.InteropServices.Architecture.X64)); // no assets
    }
}
