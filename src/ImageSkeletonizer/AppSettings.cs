using System.Text.Json;
using System.Text.Json.Serialization;
using ImageSkeletonizer.Core;

namespace ImageSkeletonizer;

/// <summary>
/// The settings remembered between sessions. Stored as JSON in the user's application-data folder
/// (%APPDATA%\ImageSkeletonizer\settings.json on Windows, ~/.config/ImageSkeletonizer/settings.json on Linux,
/// and also ~/.config/ImageSkeletonizer/settings.json on macOS, where .NET maps ApplicationData to ~/.config).
/// Missing values fall back to the defaults, so files from older versions still load.
/// </summary>
public sealed class AppSettings
{
    public int FormatVersion { get; set; } = 1;

    // Processing and export
    public RasterOptions Raster { get; set; } = new();
    public VectorOptions Vector { get; set; } = new();
    public SvgOptions Svg { get; set; } = new();

    // Preview
    public bool ShowOriginal { get; set; } = true;
    public bool ShowBinary { get; set; }
    public bool ShowSkeleton { get; set; }
    public bool ShowPaths { get; set; } = true;
    public bool ColorStrokes { get; set; } = true;
    public bool ShowEndpoints { get; set; } = true;
    public bool ShowSuggestions { get; set; } = true;

    /// <summary>Ask before a settings change re-traces over edits to traced lines.</summary>
    public bool AskBeforeRetrace { get; set; } = true;

    /// <summary>
    /// Register .isk files with the file manager (thumbnails, icon, open with) on start. Turned off by
    /// <c>--unregister-file-type</c>.
    /// </summary>
    public bool IntegrateWithFileManager { get; set; } = true;

    /// <summary>Look for a newer release on GitHub at start-up and every few hours.</summary>
    public bool CheckForUpdates { get; set; } = true;

    /// <summary>A release the user chose to skip: not offered again (a newer one still is).</summary>
    public string? SkippedUpdateVersion { get; set; }

    // Window
    public double? WindowWidth { get; set; }
    public double? WindowHeight { get; set; }
    public int? WindowX { get; set; }
    public int? WindowY { get; set; }
    public bool WindowMaximized { get; set; }

    /// <summary>Folder of the last image opened, used as the starting folder for Open and Export.</summary>
    public string? LastFolder { get; set; }

    // ------------------------------------------------------------------ storage

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static string FilePath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.Create),
        "ImageSkeletonizer", "settings.json");

    /// <summary>Loads the saved settings, or returns null if there are none (or the file can't be read).</summary>
    public static AppSettings? Load(string? path = null)
    {
        path ??= FilePath;
        try
        {
            if (!File.Exists(path)) return null;
            var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), Json);
            if (s == null) return null;
            // A hand-edited file could contain nulls; fall back to defaults for those parts.
            s.Raster ??= new RasterOptions();
            s.Vector ??= new VectorOptions();
            s.Svg ??= new SvgOptions();
            return s;
        }
        catch
        {
            return null; // corrupt or unreadable: start with defaults
        }
    }

    /// <summary>Saves atomically (write to a temporary file, then replace) so a crash never leaves half a file.</summary>
    public bool Save(string? path = null)
    {
        path ??= FilePath;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
            File.Move(tmp, path, overwrite: true);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
