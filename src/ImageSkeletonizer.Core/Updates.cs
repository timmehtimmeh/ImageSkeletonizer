using System.Runtime.InteropServices;
using System.Text.Json;

namespace ImageSkeletonizer.Core;

/// <summary>A downloadable file attached to a release.</summary>
public sealed record ReleaseAsset(string Name, string DownloadUrl, long Size);

/// <summary>One published release, as read from the GitHub releases API.</summary>
public sealed record ReleaseInfo(Version Version, string Tag, string Name, string Notes, string PageUrl,
    DateTimeOffset? Published, IReadOnlyList<ReleaseAsset> Assets);

/// <summary>
/// The update check's logic, without the network: reading GitHub's release list, comparing versions, putting the
/// changelog together and picking the installer for this computer.
/// </summary>
public static class Updates
{
    public const string Owner = "timmehtimmeh";
    public const string Repo = "ImageSkeletonizer";

    /// <summary>GitHub's (public) list of releases, newest first.</summary>
    public static string ReleasesApiUrl => $"https://api.github.com/repos/{Owner}/{Repo}/releases?per_page=30";

    public static string ReleasesPageUrl => $"https://github.com/{Owner}/{Repo}/releases";

    /// <summary>The running app's version (from the assembly's informational version, e.g. "1.14.1").</summary>
    public static Version CurrentVersion =>
        TryParseVersion(SvgMetadata.EngineVersion, out var v) ? v : new Version(0, 0);

    /// <summary>"v1.14.1", "1.14", "v2.0.0-beta" → 1.14.1, 1.14.0, 2.0.0. Missing parts count as 0.</summary>
    public static bool TryParseVersion(string? text, out Version version)
    {
        version = new Version(0, 0, 0);
        if (string.IsNullOrWhiteSpace(text)) return false;
        var t = text.Trim();
        if (t.StartsWith('v') || t.StartsWith('V')) t = t[1..];
        int cut = t.IndexOfAny(new[] { '-', '+', ' ' });
        if (cut >= 0) t = t[..cut];
        var parts = t.Split('.');
        if (parts.Length is < 1 or > 4) return false;
        var n = new int[3];
        for (int i = 0; i < parts.Length; i++)
        {
            if (!int.TryParse(parts[i], out int x) || x < 0) return false;
            if (i < 3) n[i] = x;
        }
        version = new Version(n[0], n[1], n[2]);
        return true;
    }

    /// <summary>
    /// Reads the JSON from <see cref="ReleasesApiUrl"/>. Drafts, pre-releases and releases whose tag isn't a version
    /// are left out. Newest version first.
    /// </summary>
    public static List<ReleaseInfo> ParseReleases(string json)
    {
        var list = new List<ReleaseInfo>();
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return list;
        foreach (var r in doc.RootElement.EnumerateArray())
        {
            if (Bool(r, "draft") || Bool(r, "prerelease")) continue;
            var tag = Str(r, "tag_name");
            if (!TryParseVersion(tag, out var version)) continue;
            var assets = new List<ReleaseAsset>();
            if (r.TryGetProperty("assets", out var a) && a.ValueKind == JsonValueKind.Array)
                foreach (var x in a.EnumerateArray())
                {
                    var name = Str(x, "name");
                    var url = Str(x, "browser_download_url");
                    if (name.Length > 0 && url.Length > 0)
                        assets.Add(new ReleaseAsset(name, url, x.TryGetProperty("size", out var sz) && sz.TryGetInt64(out var l) ? l : 0));
                }
            DateTimeOffset? published = DateTimeOffset.TryParse(Str(r, "published_at"), out var d) ? d : null;
            var title = Str(r, "name");
            list.Add(new ReleaseInfo(version, tag, title.Length > 0 ? title : tag, Str(r, "body").Replace("\r\n", "\n").Trim(),
                Str(r, "html_url") is { Length: > 0 } page ? page : ReleasesPageUrl, published, assets));
        }
        return list.OrderByDescending(x => x.Version).ToList();

        static bool Bool(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
        static string Str(JsonElement e, string name) =>
            e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
    }

    /// <summary>Releases newer than <paramref name="current"/>, newest first.</summary>
    public static List<ReleaseInfo> NewerThan(IEnumerable<ReleaseInfo> releases, Version current) =>
        releases.Where(r => r.Version > current).OrderByDescending(r => r.Version).ToList();

    /// <summary>
    /// What changed between the running version and the newest release: every newer release's notes, newest first,
    /// each under a "## version (date)" heading (Markdown, as written in CHANGELOG.md).
    /// </summary>
    public static string Changelog(IEnumerable<ReleaseInfo> newer)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var r in newer)
        {
            if (sb.Length > 0) sb.Append("\n\n");
            sb.Append("## ").Append(r.Version.ToString(3));
            if (r.Published is { } p) sb.Append(" (").Append(p.ToString("d MMM yyyy", System.Globalization.CultureInfo.InvariantCulture)).Append(')');
            sb.Append('\n');
            sb.Append(r.Notes.Length > 0 ? r.Notes : "- (no notes)");
        }
        return sb.ToString();
    }

    /// <summary>
    /// The installer to download for this computer: the Windows setup, or the macOS app for this Mac's processor.
    /// Null elsewhere (e.g. Linux), or if the release doesn't have one.
    /// </summary>
    public static ReleaseAsset? PickAsset(ReleaseInfo release) =>
        PickAsset(release, OperatingSystem.IsWindows(), OperatingSystem.IsMacOS(), RuntimeInformation.OSArchitecture);

    public static ReleaseAsset? PickAsset(ReleaseInfo release, bool windows, bool macOS, Architecture arch)
    {
        // The Windows build is x64, which also runs on ARM PCs. On a Mac, go by the machine (not the process, which
        // reports Intel when the Intel build runs under Rosetta) so Apple silicon gets the native app.
        string? suffix = windows ? "-Windows-Setup.exe"
            : macOS ? (arch == Architecture.Arm64 ? "-macOS-AppleSilicon.zip" : "-macOS-Intel.zip")
            : null;
        return suffix == null ? null
            : release.Assets.FirstOrDefault(a => a.Name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase));
    }
}
