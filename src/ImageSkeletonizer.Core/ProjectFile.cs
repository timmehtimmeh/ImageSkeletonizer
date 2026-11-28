using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ImageSkeletonizer.Core;

/// <summary>
/// An ImageSkeletonizer project (<c>.isk</c>): the source image, the settings and the edited cut paths, so work can
/// be continued later. The file is a zip archive containing
/// <list type="bullet">
/// <item><c>project.json</c> – settings and every path with its exact nodes, handles and node kinds</item>
/// <item><c>image/&lt;original file name&gt;</c> – the source image, byte for byte</item>
/// <item><c>cut.svg</c> – the current cut as a ready-to-use SVG (for convenience; not read back)</item>
/// <item><c>thumbnail.png</c> – a small preview of the image, stored first and uncompressed so file managers
/// (Windows Explorer, Linux thumbnailers) can show it cheaply</item>
/// </list>
/// </summary>
public sealed class SkeletonProject
{
    public const string Extension = ".isk";
    public const int CurrentFormatVersion = 1;

    /// <summary>Original image file name, e.g. "goats.png".</summary>
    public required string ImageFileName { get; init; }

    /// <summary>The image file exactly as it was opened.</summary>
    public required byte[] ImageBytes { get; init; }

    public required int ImageWidth { get; init; }
    public required int ImageHeight { get; init; }

    /// <summary>Settings that produced the paths, export size, threshold used, edit count, version, time.</summary>
    public required ExportSettings Settings { get; init; }

    public required List<BezierPath> Paths { get; init; }

    /// <summary>
    /// Fingerprint (<see cref="BezierPath.Fingerprint"/>) of the traced lines as they came out of the last trace, so
    /// after reopening the app can still tell whether traced lines were edited. Null if unknown.
    /// </summary>
    public string? TracedFingerprint { get; init; }

    // ------------------------------------------------------------------ save

    public void Save(string path)
    {
        // Write to a temporary file first so a failed save never destroys the previous project.
        var tmp = path + ".tmp";
        using (var fs = File.Create(tmp)) Save(fs);
        File.Move(tmp, path, overwrite: true);
    }

    public void Save(Stream stream)
    {
        using var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true);

        // Preview first, stored (not compressed), so readers can find and use it without unpacking anything else.
        var thumb = ProjectThumbnail.Render(ImageBytes, ProjectThumbnail.StoredSize);
        if (thumb != null)
        {
            var t = zip.CreateEntry(ProjectThumbnail.EntryName, CompressionLevel.NoCompression);
            using var s = t.Open();
            s.Write(thumb);
        }

        var dto = new ProjectDto
        {
            FormatVersion = CurrentFormatVersion,
            ImageFile = ImageFileName,
            ImageWidth = ImageWidth,
            ImageHeight = ImageHeight,
            Raster = Settings.Raster,
            Vector = Settings.Vector,
            Svg = Settings.Svg,
            ThresholdUsed = Settings.ThresholdUsed,
            ManualEdits = Settings.ManualEdits,
            AppVersion = Settings.AppVersion,
            Saved = Settings.Created,
            TracedFingerprint = TracedFingerprint,
            Paths = Paths.Where(p => p.Nodes.Count > 0).Select(PathDto.From).ToList(),
        };
        var json = zip.CreateEntry("project.json", CompressionLevel.Optimal);
        using (var s = json.Open()) JsonSerializer.Serialize(s, dto, Json);

        // Images are already compressed; storing them avoids wasted time.
        var img = zip.CreateEntry("image/" + SafeName(ImageFileName), CompressionLevel.NoCompression);
        using (var s = img.Open()) s.Write(ImageBytes);

        var svg = zip.CreateEntry("cut.svg", CompressionLevel.Optimal);
        using (var s = svg.Open())
        using (var w = new StreamWriter(s))
            w.Write(SvgWriter.Write(Paths.Where(p => p.Nodes.Count >= 2).ToList(), ImageWidth, ImageHeight, Settings));
    }

    // ------------------------------------------------------------------ load

    public static SkeletonProject Load(string path)
    {
        using var fs = File.OpenRead(path);
        return Load(fs);
    }

    /// <summary>The stored preview PNG of a project file, or null if it has none (projects saved before v1.11).</summary>
    public static byte[]? ReadThumbnail(Stream stream)
    {
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
        var e = zip.GetEntry(ProjectThumbnail.EntryName);
        if (e == null) return null;
        using var s = e.Open();
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return ms.ToArray();
    }

    public static SkeletonProject Load(Stream stream)
    {
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
        var jsonEntry = zip.GetEntry("project.json") ?? throw new InvalidDataException("Not an ImageSkeletonizer project (project.json is missing).");
        ProjectDto dto;
        using (var s = jsonEntry.Open())
            dto = JsonSerializer.Deserialize<ProjectDto>(s, Json) ?? throw new InvalidDataException("project.json is empty.");
        if (dto.FormatVersion > CurrentFormatVersion)
            throw new InvalidDataException($"This project was saved by a newer version of ImageSkeletonizer (format {dto.FormatVersion}).");

        var imgEntry = (dto.ImageFile != null ? zip.GetEntry("image/" + SafeName(dto.ImageFile)) : null)
                       ?? zip.Entries.FirstOrDefault(e => e.FullName.StartsWith("image/", StringComparison.Ordinal) && e.Length > 0)
                       ?? throw new InvalidDataException("The project contains no image.");
        byte[] bytes;
        using (var s = imgEntry.Open())
        using (var ms = new MemoryStream())
        {
            s.CopyTo(ms);
            bytes = ms.ToArray();
        }

        return new SkeletonProject
        {
            ImageFileName = dto.ImageFile ?? imgEntry.Name,
            ImageBytes = bytes,
            ImageWidth = dto.ImageWidth,
            ImageHeight = dto.ImageHeight,
            Settings = new ExportSettings
            {
                Raster = dto.Raster ?? new RasterOptions(),
                Vector = dto.Vector ?? new VectorOptions(),
                Svg = dto.Svg ?? new SvgOptions(),
                SourceFile = dto.ImageFile,
                ThresholdUsed = dto.ThresholdUsed,
                ManualEdits = dto.ManualEdits,
                AppVersion = dto.AppVersion,
                Created = dto.Saved,
            },
            Paths = (dto.Paths ?? new()).Select(p => p.ToPath()).Where(p => p.Nodes.Count > 0).ToList(),
            TracedFingerprint = dto.TracedFingerprint,
        };
    }

    private static string SafeName(string name)
    {
        var n = Path.GetFileName(name);
        foreach (var c in Path.GetInvalidFileNameChars()) n = n.Replace(c, '_');
        return string.IsNullOrWhiteSpace(n) ? "image" : n;
    }

    // ------------------------------------------------------------------ JSON shape

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private sealed class ProjectDto
    {
        public int FormatVersion { get; set; }
        public string? AppVersion { get; set; }
        public DateTimeOffset? Saved { get; set; }
        public string? ImageFile { get; set; }
        public int ImageWidth { get; set; }
        public int ImageHeight { get; set; }
        public int? ThresholdUsed { get; set; }
        public int ManualEdits { get; set; }
        public string? TracedFingerprint { get; set; }
        public RasterOptions? Raster { get; set; }
        public VectorOptions? Vector { get; set; }
        public SvgOptions? Svg { get; set; }
        public List<PathDto>? Paths { get; set; }
    }

    /// <summary>
    /// A path as JSON: <c>{"closed": false, "nodes": [[x, y, inX, inY, outX, outY, kind], ...]}</c> where kind is
    /// 0 = smooth, 1 = corner. Compact so large drawings stay small and readable.
    /// </summary>
    private sealed class PathDto
    {
        public bool Closed { get; set; }

        /// <summary>Line added by the user (kept when re-tracing). Omitted when false.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool Added { get; set; }
        public List<double[]> Nodes { get; set; } = new();

        public static PathDto From(BezierPath p) => new()
        {
            Closed = p.Closed,
            Added = p.UserAdded,
            Nodes = p.Nodes.Select(n => new[]
            {
                R(n.Pos.X), R(n.Pos.Y), R(n.In.X), R(n.In.Y), R(n.Out.X), R(n.Out.Y), n.Kind == NodeKind.Corner ? 1.0 : 0.0,
            }).ToList(),
        };

        public BezierPath ToPath()
        {
            var nodes = new List<BezierNode>();
            foreach (var a in Nodes)
            {
                if (a.Length < 6) continue;
                var kind = a.Length > 6 && a[6] >= 0.5 ? NodeKind.Corner : NodeKind.Smooth;
                nodes.Add(new BezierNode(new Vec2(a[0], a[1]), new Vec2(a[2], a[3]), new Vec2(a[4], a[5]), kind));
            }
            return new BezierPath(nodes, Closed && nodes.Count >= 2) { UserAdded = Added };
        }

        // 4 decimals = 1/10000 px: exact for editing, keeps the file compact.
        private static double R(double v) => Math.Round(v, 4);
    }
}
