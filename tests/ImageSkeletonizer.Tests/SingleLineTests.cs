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
    private static List<BezierPath> Run(Action<SKCanvas, SKPaint> draw, int w = 400, int h = 400, VectorOptions? vo = null)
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

    [Fact]
    public void OutlineModeCutsAroundTheInkAndItsHoles()
    {
        // A ring (circle drawn with a 12 px pen, radius 60) and a separate straight stroke.
        var paths = Run((c, p) =>
        {
            p.StrokeWidth = 12;
            c.DrawCircle(200, 200, 60, p);
            c.DrawLine(50, 350, 350, 350, p);
        }, vo: new VectorOptions { TraceOutlines = true });

        Assert.All(paths, x => Assert.True(x.Closed));
        Assert.Equal(3, paths.Count); // ring outside, ring inside, around the stroke

        double Radius(BezierPath x) => x.Flatten().Average(q => Vec2.Distance(q, new Vec2(200, 200)));
        var ring = paths.Where(x => x.Flatten().All(q => q.Y < 300)).OrderBy(Radius).ToList();
        Assert.Equal(2, ring.Count);
        Assert.InRange(Radius(ring[0]), 52, 56); // inner edge: 60 - 6
        Assert.InRange(Radius(ring[1]), 64, 68); // outer edge: 60 + 6
        // The stroke's outline goes round it: ~ 2 × 300 long sides + round caps.
        var stroke = paths.Single(x => x.Flatten().All(q => q.Y > 300));
        Assert.InRange(stroke.Length, 620, 660);
    }

    [Fact]
    public void OutlineModeIsStoredWithTheSettings()
    {
        var settings = new ExportSettings { Vector = new VectorOptions { TraceOutlines = true } };
        var svg = SvgWriter.Write(new List<BezierPath>(), 10, 10, settings);
        var read = SvgMetadata.Read(svg);
        Assert.True(read!.Vector.TraceOutlines);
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
        }, vo: new VectorOptions { JoinAtJunctions = false, JoinTouchingEnds = false });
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
            var fb = b.Flatten();
            int close = a.Flatten().Count(pa => fb.Any(pb => Vec2.Distance(pa, pb) < 3));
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

    [Theory]
    [InlineData(SKEncodedImageFormat.Png)]
    [InlineData(SKEncodedImageFormat.Jpeg)]
    [InlineData(SKEncodedImageFormat.Webp)]
    public void DecodesCommonFormatsIncludingTransparency(SKEncodedImageFormat format)
    {
        // A transparent canvas with a black ring: must load as dark ink on white paper.
        using var bmp = new SKBitmap(new SKImageInfo(200, 200, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(bmp))
        using (var paint = new SKPaint { Color = SKColors.Black, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 12 })
        {
            canvas.Clear(format == SKEncodedImageFormat.Jpeg ? SKColors.White : SKColors.Transparent);
            canvas.DrawCircle(100, 100, 60, paint);
        }
        using var data = bmp.Encode(format, 95);
        Assert.NotNull(data);
        var img = GrayImage.Load(new MemoryStream(data.ToArray()));
        Assert.True(img[5, 5] > 230, "background should be white");
        Assert.True(img[160, 100] < 60, "ring should be dark");
        var strokes = Vectorizer.Vectorize(Raster.Process(img, new RasterOptions()), new VectorOptions());
        Assert.True(Assert.Single(strokes).Closed);
    }

    [Fact]
    public void DecodesTransparentAndAnimatedGif()
    {
        // Hand-built GIF89a: 2 frames 8x8, frame 1 has a black 2x8 bar on a transparent background,
        // frame 2 is all black. Only the first frame should be used.
        var gif = BuildTwoFrameGif();
        var img = GrayImage.Load(new MemoryStream(gif));
        Assert.Equal(8, img.Width);
        Assert.True(img[0, 0] > 230, "transparent background should become white");
        Assert.True(img[3, 4] < 30, "bar should be black");
        Assert.True(img[7, 7] > 230, "second (all-black) frame must not be used");
    }

    private static byte[] BuildTwoFrameGif()
    {
        var b = new List<byte>();
        b.AddRange("GIF89a"u8.ToArray());
        b.AddRange(new byte[] { 8, 0, 8, 0, 0x80, 0, 0 });                 // 8x8, global table of 2 colours
        b.AddRange(new byte[] { 255, 255, 255, 0, 0, 0 });               // 0 = white, 1 = black
        b.AddRange(new byte[] { 0x21, 0xFF, 11 }); b.AddRange("NETSCAPE2.0"u8.ToArray()); b.AddRange(new byte[] { 3, 1, 0, 0, 0 });
        void Frame(byte[] indices, bool transparent0)
        {
            b.AddRange(new byte[] { 0x21, 0xF9, 4, (byte)(transparent0 ? 0x05 : 0x04), 10, 0, 0, 0 }); // GCE
            b.AddRange(new byte[] { 0x2C, 0, 0, 0, 0, 8, 0, 8, 0, 0 });  // image descriptor
            b.Add(2);                                                     // LZW min code size
            // Uncompressed-style LZW: clear code before every pixel keeps codes 3 bits wide.
            var bits = new List<bool>();
            void Code(int c) { for (int i = 0; i < 3; i++) bits.Add(((c >> i) & 1) == 1); }
            foreach (var px in indices) { Code(4); Code(px); }
            Code(5);
            var bytes = new List<byte>();
            for (int i = 0; i < bits.Count; i += 8)
            {
                byte v = 0;
                for (int k = 0; k < 8 && i + k < bits.Count; k++) if (bits[i + k]) v |= (byte)(1 << k);
                bytes.Add(v);
            }
            for (int i = 0; i < bytes.Count; i += 255)
            {
                var chunk = bytes.Skip(i).Take(255).ToArray();
                b.Add((byte)chunk.Length); b.AddRange(chunk);
            }
            b.Add(0);
        }
        var f1 = new byte[64];
        for (int y = 0; y < 8; y++) { f1[y * 8 + 3] = 1; f1[y * 8 + 4] = 1; }
        Frame(f1, transparent0: true);
        Frame(Enumerable.Repeat((byte)1, 64).ToArray(), transparent0: false);
        b.Add(0x3B);
        return b.ToArray();
    }

    [Fact]
    public void SettingsAreEmbeddedAndRoundTrip()
    {
        var strokes = new List<BezierPath> { BezierPath.FromPolyline(new List<Vec2> { new(0, 0), new(10, 10) }, false) };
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
        var svg = SvgWriter.Write(new List<BezierPath>(), 10, 10, new SvgOptions());
        Assert.Null(SvgMetadata.Read(svg));
    }

    [Fact]
    public void SvgHasOnePathPerStrokeAndMillimetreSize()
    {
        var strokes = new List<BezierPath>
        {
            BezierPath.FromPolyline(new List<Vec2> { new(0, 0), new(10, 10) }, false),
            BezierPath.FromPolyline(new List<Vec2> { new(5, 5), new(9, 5), new(9, 9) }, true),
        };
        var svg = SvgWriter.Write(strokes, 200, 100, new SvgOptions { WidthMm = 50 });
        Assert.Contains("width=\"50mm\"", svg);
        Assert.Contains("height=\"25mm\"", svg);
        Assert.Equal(2, svg.Split("<path").Length - 1);
        Assert.Contains(" Z\"", svg);
    }
}
