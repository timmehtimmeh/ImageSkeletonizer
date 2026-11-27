using ImageSkeletonizer.Core;
using SkiaSharp;
using Xunit;

namespace ImageSkeletonizer.Tests;

/// <summary>
/// The key requirement: every drawn line, however thick, becomes ONE path.
/// These tests draw shapes with SkiaSharp, run the full pipeline, and count strokes.
/// </summary>
public class SingleLineTests
{
    private static List<Stroke> Run(Action<SKCanvas, SKPaint> draw, int w = 400, int h = 400, VectorOptions? vo = null)
    {
        using var bmp = new SKBitmap(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(bmp))
        using (var paint = new SKPaint { Color = SKColors.Black, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeCap = SKStrokeCap.Round })
        {
            canvas.Clear(SKColors.White);
            draw(canvas, paint);
        }
        using var data = bmp.Encode(SKEncodedImageFormat.Png, 100);
        using var ms = new MemoryStream(data.ToArray());
        var img = GrayImage.Load(ms);
        var raster = Raster.Process(img, new RasterOptions());
        return Vectorizer.Vectorize(raster, vo ?? new VectorOptions());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(8)]
    [InlineData(20)]
    [InlineData(40)]
    public void StraightLineOfAnyWidthIsOneOpenStroke(float width)
    {
        var strokes = Run((c, p) => { p.StrokeWidth = width; c.DrawLine(60, 120, 340, 280, p); });
        var s = Assert.Single(strokes);
        Assert.False(s.Closed);
        // Centre line of a 60..340 line, shortened by at most the round cap at each end.
        Assert.InRange(s.Length, 320 - 2 * width, 330);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(16)]
    [InlineData(36)]
    public void RingIsOneClosedStroke(float width)
    {
        var strokes = Run((c, p) => { p.StrokeWidth = width; c.DrawCircle(200, 200, 120, p); });
        var s = Assert.Single(strokes);
        Assert.True(s.Closed);
        Assert.InRange(s.Length, 2 * Math.PI * 120 * 0.95, 2 * Math.PI * 120 * 1.05);
    }

    [Theory]
    [InlineData(4)]
    [InlineData(24)]
    public void CrossingLinesStayTwoContinuousStrokes(float width)
    {
        var strokes = Run((c, p) =>
        {
            p.StrokeWidth = width;
            c.DrawLine(60, 60, 340, 340, p);
            c.DrawLine(60, 340, 340, 60, p);
        });
        Assert.Equal(2, strokes.Count);
        Assert.All(strokes, s => Assert.True(s.Length > 300));
    }

    [Fact]
    public void WithoutJoiningACrossingSplitsIntoFourBranches()
    {
        var strokes = Run((c, p) =>
        {
            p.StrokeWidth = 6;
            c.DrawLine(60, 60, 340, 340, p);
            c.DrawLine(60, 340, 340, 60, p);
        }, vo: new VectorOptions { JoinAtJunctions = false });
        Assert.Equal(4, strokes.Count);
    }

    [Fact]
    public void TextIsSingleLinePerStroke()
    {
        // "O" and "I" in a heavy font: O must be one closed loop, I one open stroke.
        var strokes = Run((c, p) =>
        {
            p.Style = SKPaintStyle.Fill;
            using var font = new SKFont(SKTypeface.FromFamilyName(null, SKFontStyle.Bold), 220);
            c.DrawText("O", 30, 290, font, p);
            c.DrawRect(300, 90, 34, 200, p);
        });
        Assert.Equal(2, strokes.Count);
        Assert.Equal(1, strokes.Count(s => s.Closed));
    }

    [Fact]
    public void NoTwoStrokesRunAlongsideEachOther()
    {
        // The original contour-based script produced two parallel paths per line.
        // Check that no point of one stroke lies on top of a different stroke.
        var strokes = Run((c, p) =>
        {
            p.StrokeWidth = 14;
            var path = new SKPath();
            path.MoveTo(40, 300);
            path.CubicTo(120, 40, 260, 380, 360, 80);
            c.DrawPath(path, p);
            c.DrawLine(40, 360, 360, 360, p);
        });
        Assert.Equal(2, strokes.Count);
        foreach (var a in strokes)
        foreach (var b in strokes)
        {
            if (ReferenceEquals(a, b)) continue;
            int close = a.Points.Count(pa => b.Points.Any(pb => Vec2.Distance(pa, pb) < 3));
            Assert.True(close < 3, $"strokes overlap at {close} points");
        }
    }

    [Fact]
    public void SmoothingKeepsEndPoints()
    {
        var pts = Enumerable.Range(0, 50).Select(i => new Vec2(i, (i % 2) * 1.0)).ToList();
        var t = Smoothing.Taubin(pts, false, 10);
        var c = Smoothing.Chaikin(t, false, 3);
        Assert.Equal(pts[0], c[0]);
        Assert.Equal(pts[^1], c[^1]);
    }

    [Fact]
    public void SettingsAreEmbeddedAndRoundTrip()
    {
        var strokes = new List<Stroke> { new(new List<Vec2> { new(0, 0), new(10, 10) }, false) };
        var settings = new ExportSettings
        {
            Raster = new RasterOptions { AutoThreshold = false, Threshold = 97, Invert = true, BlurSigma = 1.25 },
            Vector = new VectorOptions { Smooth = false, SmoothPasses = 11, JoinMaxTurnDegrees = 30, SpurWidthFactor = 2.5 },
            Svg = new SvgOptions { WidthMm = 123.4, StrokeWidthMm = 0.3 },
            SourceFile = "dragon & \"friends\".png",
            ThresholdUsed = 97,
            AppVersion = "1.1.0",
            Created = new DateTimeOffset(2026, 11, 26, 20, 30, 0, TimeSpan.FromHours(-8)),
        };
        var svg = SvgWriter.Write(strokes, 200, 100, settings);

        // Still a valid SVG with the drawing intact.
        var doc = System.Xml.Linq.XDocument.Parse(svg);
        Assert.Single(doc.Descendants(System.Xml.Linq.XName.Get("path", "http://www.w3.org/2000/svg")));
        Assert.Single(doc.Descendants(System.Xml.Linq.XName.Get("metadata", "http://www.w3.org/2000/svg")));

        var back = SvgMetadata.Read(svg);
        Assert.NotNull(back);
        Assert.Equal(settings.Raster, back!.Raster);
        Assert.Equal(settings.Vector, back.Vector);
        Assert.Equal(settings.Svg, back.Svg);
        Assert.Equal(settings.SourceFile, back.SourceFile);
        Assert.Equal(97, back.ThresholdUsed);
        Assert.Equal("1.1.0", back.AppVersion);
        Assert.Equal(settings.Created, back.Created);
    }

    [Fact]
    public void SvgWithoutSettingsReadsAsNull()
    {
        var svg = SvgWriter.Write(new List<Stroke>(), 10, 10, new SvgOptions());
        Assert.Null(SvgMetadata.Read(svg));
    }

    [Fact]
    public void SvgHasOnePathPerStrokeAndMillimetreSize()
    {
        var strokes = new List<Stroke>
        {
            new(new List<Vec2> { new(0, 0), new(10, 10) }, false),
            new(new List<Vec2> { new(5, 5), new(9, 5), new(9, 9) }, true),
        };
        var svg = SvgWriter.Write(strokes, 200, 100, new SvgOptions { WidthMm = 50 });
        Assert.Contains("width=\"50mm\"", svg);
        Assert.Contains("height=\"25mm\"", svg);
        Assert.Equal(2, svg.Split("<path").Length - 1);
        Assert.Contains(" Z\"", svg);
    }
}
