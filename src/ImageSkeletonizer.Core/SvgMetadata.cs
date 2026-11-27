using System.Globalization;
using System.Reflection;
using System.Text;
using System.Xml.Linq;

namespace ImageSkeletonizer.Core;

/// <summary>Everything about how an SVG was produced, embedded in its &lt;metadata&gt; element.</summary>
public sealed record ExportSettings
{
    public RasterOptions Raster { get; init; } = new();
    public VectorOptions Vector { get; init; } = new();
    public SvgOptions Svg { get; init; } = new();

    /// <summary>File name (not full path) of the source image.</summary>
    public string? SourceFile { get; init; }
    public int? ThresholdUsed { get; init; }
    public string? AppVersion { get; init; }
    public DateTimeOffset? Created { get; init; }

    /// <summary>Number of manual node edits made after tracing (0 = output is exactly what the settings produce).</summary>
    public int ManualEdits { get; init; }
}

/// <summary>
/// Reads and writes the settings block. It lives in a private XML namespace inside the
/// standard SVG &lt;metadata&gt; element, which renderers and cutting software ignore.
/// Every public option property is written automatically, so new options are included
/// without touching this code.
/// </summary>
public static class SvgMetadata
{
    /// <summary>Version of the ImageSkeletonizer engine, e.g. "1.1.0".</summary>
    public static string EngineVersion =>
        typeof(SvgMetadata).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion?.Split('+')[0]
        ?? typeof(SvgMetadata).Assembly.GetName().Version?.ToString() ?? "unknown";

    public const string NamespaceUri = "https://github.com/timmehtimmeh/ImageSkeletonizer/settings/1";
    private static readonly XNamespace Ns = NamespaceUri;
    private static readonly CultureInfo Ci = CultureInfo.InvariantCulture;

    /// <summary>The &lt;metadata&gt; element as indented XML text.</summary>
    public static string ToXml(ExportSettings s, int imageWidth, int imageHeight, IReadOnlyList<BezierPath> strokes)
    {
        var root = new XElement(Ns + "settings",
            new XAttribute(XNamespace.Xmlns + "isk", NamespaceUri),
            new XAttribute("formatVersion", 1));
        if (s.AppVersion != null) root.Add(new XAttribute("generator", "ImageSkeletonizer " + s.AppVersion));
        if (s.Created is { } created) root.Add(new XAttribute("created", created.ToString("yyyy-MM-ddTHH:mm:sszzz", Ci)));

        var source = new XElement(Ns + "source");
        if (s.SourceFile != null) source.Add(new XAttribute("file", s.SourceFile));
        source.Add(new XAttribute("width", imageWidth), new XAttribute("height", imageHeight));
        if (s.ThresholdUsed is { } t) source.Add(new XAttribute("thresholdUsed", t));
        root.Add(source);

        root.Add(ToElement("raster", s.Raster));
        root.Add(ToElement("vector", s.Vector));
        root.Add(ToElement("svg", s.Svg));
        var result = new XElement(Ns + "result",
            new XAttribute("paths", strokes.Count),
            new XAttribute("closedPaths", strokes.Count(x => x.Closed)),
            new XAttribute("nodes", strokes.Sum(x => x.Nodes.Count)));
        if (s.ManualEdits > 0) result.Add(new XAttribute("manualEdits", s.ManualEdits));
        root.Add(result);

        var meta = new XElement("metadata", new XAttribute("id", "imageskeletonizer-settings"), root);
        return meta.ToString();
    }

    /// <summary>A short human-readable summary for an XML comment.</summary>
    public static string Summary(ExportSettings s)
    {
        var sb = new StringBuilder();
        sb.Append("Settings: ");
        sb.Append(string.Join(", ", Props(s.Raster).Concat(Props(s.Vector)).Concat(Props(s.Svg))
            .Select(p => $"{p.name}={p.value}")));
        // "--" is not allowed inside an XML comment.
        return sb.ToString().Replace("--", "- -");
    }

    /// <summary>Reads settings back from an SVG produced by this app. Returns null if there are none.</summary>
    public static ExportSettings? Read(string svgText)
    {
        XDocument doc;
        try { doc = XDocument.Parse(svgText); }
        catch { return null; }
        var root = doc.Descendants(Ns + "settings").FirstOrDefault();
        if (root == null) return null;

        var src = root.Element(Ns + "source");
        DateTimeOffset? created = DateTimeOffset.TryParse((string?)root.Attribute("created"), Ci, DateTimeStyles.None, out var c) ? c : null;
        return new ExportSettings
        {
            Raster = FromElement(root.Element(Ns + "raster"), new RasterOptions()),
            Vector = FromElement(root.Element(Ns + "vector"), new VectorOptions()),
            Svg = FromElement(root.Element(Ns + "svg"), new SvgOptions()),
            SourceFile = (string?)src?.Attribute("file"),
            ThresholdUsed = (int?)src?.Attribute("thresholdUsed"),
            AppVersion = ((string?)root.Attribute("generator"))?.Replace("ImageSkeletonizer ", ""),
            Created = created,
            ManualEdits = (int?)root.Element(Ns + "result")?.Attribute("manualEdits") ?? 0,
        };
    }

    private static IEnumerable<PropertyInfo> OptionProps(Type t) =>
        t.GetProperties(BindingFlags.Public | BindingFlags.Instance)
         .Where(p => p.CanRead && p.CanWrite && p.GetIndexParameters().Length == 0 && p.Name != "EqualityContract");

    private static string Camel(string n) => char.ToLowerInvariant(n[0]) + n[1..];

    private static IEnumerable<(string name, string value)> Props(object o) =>
        OptionProps(o.GetType()).Select(p => (Camel(p.Name), Format(p.GetValue(o))));

    private static string Format(object? v) => v switch
    {
        bool b => b ? "true" : "false",
        double d => d.ToString("0.###", Ci),
        IFormattable f => f.ToString(null, Ci),
        null => "",
        _ => v.ToString() ?? "",
    };

    private static XElement ToElement(string name, object options) =>
        new(Ns + name, Props(options).Select(p => new XAttribute(p.name, p.value)));

    private static T FromElement<T>(XElement? el, T defaults) where T : class
    {
        if (el == null) return defaults;
        // Records with init-only setters: clone via the copy constructor, then set by reflection.
        var clone = (T)typeof(T).GetMethod("<Clone>$")!.Invoke(defaults, null)!;
        foreach (var p in OptionProps(typeof(T)))
        {
            var a = el.Attribute(Camel(p.Name));
            if (a == null) continue;
            try
            {
                object value = p.PropertyType == typeof(bool) ? bool.Parse(a.Value)
                    : Convert.ChangeType(a.Value, p.PropertyType, Ci);
                p.SetValue(clone, value);
            }
            catch (FormatException) { /* keep default for unreadable values */ }
        }
        return clone;
    }
}
