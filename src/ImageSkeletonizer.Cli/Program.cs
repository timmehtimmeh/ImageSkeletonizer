using System.Diagnostics;
using System.Globalization;
using ImageSkeletonizer.Core;

// Minimal command-line front end, handy for batch conversion and scripting.
// Usage: imgskel input.png [output.svg] [--width-mm 100] [--no-smooth] [--no-join] [--invert] [--threshold N]
if (args.Length == 0 || args[0] is "-h" or "--help")
{
    Console.WriteLine("Usage: imgskel <input image> [output.svg] [options]");
    Console.WriteLine("  --width-mm <mm>      physical width of the SVG (default 100)");
    Console.WriteLine("  --threshold <0-255>  manual threshold (default: automatic/Otsu)");
    Console.WriteLine("  --invert             light lines on a dark background");
    Console.WriteLine("  --blur <sigma>       pre-blur in px (default 0)");
    Console.WriteLine("  --spur <px>          prune side branches shorter than this (default 8)");
    Console.WriteLine("  --fit <px>           curve fit tolerance (default 1); larger = fewer nodes");
    Console.WriteLine("  --corner <deg>       turns sharper than this stay corners (default 60, 180 = never)");
    Console.WriteLine("  --no-smooth          output the raw traced pixel paths (straight segments)");
    Console.WriteLine("  --outline            cut around the edges of the ink instead of along the middle of each line");
    Console.WriteLine("  --no-join            don't join strokes through junctions");
    Console.WriteLine("  --no-join-ends       don't join lines whose ends touch into single cuts after tracing");
    Console.WriteLine("  --snap-ends <px>     move loose ends within this distance onto the nearest line (default 3, 0 = off)");
    Console.WriteLine("  --suggest-at <x,y>   also add the line the app would suggest near this pixel");
    Console.WriteLine("  --fill-holes <px²>   fill gaps inside strokes smaller than this (default 12)");
    Console.WriteLine("  --no-dots            don't cut dots (eyes etc.)");
    Console.WriteLine("  --round-dots         cut dots as perfect circles instead of following their shape");
    return 0;
}

string input = args[0];
string output = args.Length > 1 && !args[1].StartsWith("--") ? args[1] : Path.ChangeExtension(input, ".svg");
var ro = new RasterOptions();
var vo = new VectorOptions();
var so = new SvgOptions();
for (int i = 1; i < args.Length; i++)
{
    double Next() => double.Parse(args[++i], CultureInfo.InvariantCulture);
    switch (args[i])
    {
        case "--width-mm": so = so with { WidthMm = Next() }; break;
        case "--threshold": ro = ro with { AutoThreshold = false, Threshold = (int)Next() }; break;
        case "--invert": ro = ro with { Invert = true }; break;
        case "--blur": ro = ro with { BlurSigma = Next() }; break;
        case "--spur": vo = vo with { MinSpurLength = Next() }; break;
        case "--no-smooth": vo = vo with { Smooth = false }; break;
        case "--no-join": vo = vo with { JoinAtJunctions = false }; break;
        case "--outline": vo = vo with { TraceOutlines = true }; break;
        case "--snap-ends": vo = vo with { SnapEndsDistance = Next() }; break;
        case "--no-join-ends": vo = vo with { JoinTouchingEnds = false }; break;
        case "--fit": vo = vo with { FitTolerance = Next() }; break;
        case "--fill-holes": ro = ro with { FillHolesArea = (int)Next() }; break;
        case "--no-dots": vo = vo with { DotsAsCircles = false }; break;
        case "--round-dots": vo = vo with { DotsFollowOutline = false }; break;
        case "--corner": vo = vo with { CornerAngle = Next() }; break;
    }
}

Vec2? suggestAt = null;
for (int i = 1; i < args.Length - 1; i++)
    if (args[i] == "--suggest-at")
    {
        var xy = args[i + 1].Split(',');
        suggestAt = new Vec2(double.Parse(xy[0], CultureInfo.InvariantCulture), double.Parse(xy[1], CultureInfo.InvariantCulture));
    }

var sw = Stopwatch.StartNew();
var img = GrayImage.Load(input);
var raster = Raster.Process(img, ro);
var strokes = Vectorizer.Vectorize(raster, vo);
if (suggestAt is { } at)
{
    // Debug aid: add the line the app would suggest near this point.
    var sg = new LineSuggester(raster, vo);
    var sug = sg.SuggestAt(strokes, at, 12);
    Console.WriteLine(sug == null ? "no suggestion" :
        $"suggestion: {sug.Nodes.Count} nodes, length {sug.Length:0.0}px, from {sug.Start} to {sug.End}");
    if (sug != null) strokes.Add(sug);
}
File.WriteAllText(output, SvgWriter.Write(strokes, raster.Width, raster.Height, new ExportSettings
{
    Raster = ro, Vector = vo, Svg = so, SourceFile = Path.GetFileName(input),
    ThresholdUsed = raster.ThresholdUsed, AppVersion = SvgMetadata.EngineVersion, Created = DateTimeOffset.Now,
}));
Console.WriteLine($"{img.Width}x{img.Height}, threshold {raster.ThresholdUsed}: {strokes.Count} strokes " +
                  $"({strokes.Count(s => s.Closed)} closed), {strokes.Sum(s => s.Nodes.Count)} nodes, {sw.ElapsedMilliseconds} ms -> {output}");
return 0;
