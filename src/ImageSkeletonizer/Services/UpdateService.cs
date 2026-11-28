using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using ImageSkeletonizer.Core;

namespace ImageSkeletonizer.Services;

public enum UpdateCheckStatus
{
    /// <summary>A newer release than the running version exists.</summary>
    Available,
    UpToDate,
    /// <summary>The releases can't be read: the repository is private or has no published releases yet.</summary>
    NotPublished,
    /// <summary>No connection, GitHub's rate limit, or an unexpected answer.</summary>
    Failed,
}

public sealed record UpdateCheckResult(UpdateCheckStatus Status, IReadOnlyList<ReleaseInfo> Newer, string? Error = null)
{
    public ReleaseInfo? Latest => Newer.Count > 0 ? Newer[0] : null;
}

/// <summary>
/// Asks GitHub for the project's releases, downloads an installer and starts it. Everything that doesn't need the
/// network lives in <see cref="Updates"/>.
/// </summary>
public static class UpdateService
{
    /// <summary>For testing against a local copy of the releases list: IMAGESKELETONIZER_UPDATE_FEED=http://…</summary>
    private static string FeedUrl =>
        Environment.GetEnvironmentVariable("IMAGESKELETONIZER_UPDATE_FEED") is { Length: > 0 } u ? u : Updates.ReleasesApiUrl;

    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        c.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("ImageSkeletonizer", Updates.CurrentVersion.ToString(3)));
        return c;
    }

    public static async Task<UpdateCheckResult> CheckAsync(CancellationToken ct = default)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, FeedUrl);
            req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
            req.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(20));
            using var resp = await Http.SendAsync(req, cts.Token);
            // GitHub answers 404 for a private repository (to anyone not signed in).
            if (resp.StatusCode == HttpStatusCode.NotFound) return new(UpdateCheckStatus.NotPublished, Array.Empty<ReleaseInfo>());
            if (!resp.IsSuccessStatusCode)
                return new(UpdateCheckStatus.Failed, Array.Empty<ReleaseInfo>(), $"GitHub answered {(int)resp.StatusCode} {resp.ReasonPhrase}");
            var releases = Updates.ParseReleases(await resp.Content.ReadAsStringAsync(cts.Token));
            if (releases.Count == 0) return new(UpdateCheckStatus.NotPublished, Array.Empty<ReleaseInfo>());
            var newer = Updates.NewerThan(releases, Updates.CurrentVersion);
            return new(newer.Count > 0 ? UpdateCheckStatus.Available : UpdateCheckStatus.UpToDate, newer);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or IOException)
        {
            return new(UpdateCheckStatus.Failed, Array.Empty<ReleaseInfo>(), ex.Message);
        }
    }

    /// <summary>Downloads <paramref name="asset"/> to a temporary folder, reporting progress (0–1).</summary>
    public static async Task<string> DownloadAsync(ReleaseAsset asset, IProgress<double> progress, CancellationToken ct)
    {
        var dir = Path.Combine(Path.GetTempPath(), "ImageSkeletonizer-update");
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, Path.GetFileName(asset.Name));
        using var resp = await Http.GetAsync(asset.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct);
        resp.EnsureSuccessStatusCode();
        long total = resp.Content.Headers.ContentLength ?? asset.Size;
        await using (var src = await resp.Content.ReadAsStreamAsync(ct))
        await using (var dst = File.Create(file))
        {
            var buf = new byte[1 << 16];
            long done = 0;
            int n;
            while ((n = await src.ReadAsync(buf, ct)) > 0)
            {
                await dst.WriteAsync(buf.AsMemory(0, n), ct);
                done += n;
                if (total > 0) progress.Report((double)done / total);
            }
        }
        if (total > 0 && new FileInfo(file).Length != total) throw new IOException("The download was incomplete.");
        return file;
    }

    /// <summary>
    /// Gets a downloaded installer ready and returns what to run once the app has closed (null if this kind of install
    /// isn't supported here, in which case the release page should be opened instead).
    /// </summary>
    public static async Task<Action?> PrepareInstallAsync(string downloaded)
    {
        if (OperatingSystem.IsWindows() && downloaded.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            // The setup upgrades the existing install in place; its last page offers to start the new version.
            return () => Process.Start(new ProcessStartInfo(downloaded) { UseShellExecute = true });
        }

        if (OperatingSystem.IsMacOS() && downloaded.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            // Only when running from an app bundle (not e.g. `dotnet run`).
            var bundle = CurrentAppBundle();
            if (bundle == null) return null;
            var unpack = Path.Combine(Path.GetDirectoryName(downloaded)!, "unpacked");
            if (Directory.Exists(unpack)) Directory.Delete(unpack, true);
            Directory.CreateDirectory(unpack);
            // ditto keeps permissions, symlinks and signatures intact.
            using (var p = Process.Start(new ProcessStartInfo("/usr/bin/ditto", new[] { "-x", "-k", downloaded, unpack })))
            {
                if (p == null) return null;
                await p.WaitForExitAsync();
                if (p.ExitCode != 0) return null;
            }
            var newApp = Directory.GetDirectories(unpack, "*.app").FirstOrDefault();
            if (newApp == null) return null;

            // After we quit: swap the bundles, clear the download quarantine flag and start the new version. If the
            // swap fails (no permission), restore the old app and show the new one in Finder to drag over by hand.
            var script = Path.Combine(Path.GetDirectoryName(downloaded)!, "install.sh");
            File.WriteAllText(script, $$"""
                #!/bin/sh
                while kill -0 {{Environment.ProcessId}} 2>/dev/null; do sleep 0.3; done
                APP='{{Esc(bundle)}}'
                NEW='{{Esc(newApp)}}'
                rm -rf "$APP.old"
                if mv "$APP" "$APP.old" && mv "$NEW" "$APP"; then
                  rm -rf "$APP.old"
                  xattr -dr com.apple.quarantine "$APP" 2>/dev/null
                  open "$APP"
                else
                  [ -d "$APP" ] || mv "$APP.old" "$APP"
                  open -R "$NEW"
                fi
                """);
            return () => Process.Start(new ProcessStartInfo("/bin/sh", new[] { script }) { UseShellExecute = false });
        }
        return null;

        static string Esc(string s) => s.Replace("'", "'\\''");
    }

    /// <summary>The .app bundle this process runs from, if any.</summary>
    private static string? CurrentAppBundle()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory.TrimEnd('/'));
        // …/ImageSkeletonizer.app/Contents/MacOS/
        var app = dir.Parent?.Parent;
        return app != null && app.Name.EndsWith(".app", StringComparison.OrdinalIgnoreCase) ? app.FullName : null;
    }
}
