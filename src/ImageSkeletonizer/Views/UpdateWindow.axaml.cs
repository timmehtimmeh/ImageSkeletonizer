using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;
using ImageSkeletonizer.Core;
using ImageSkeletonizer.Services;

namespace ImageSkeletonizer.Views;

public enum UpdateChoice { Later, Skip, Install }

/// <summary>
/// Offers an update: the changes since the running version, and buttons to install it, open the release page, skip
/// that version or decide later. "Update now" downloads the installer here (with progress) before closing.
/// Also used for the plain answers of a manual check ("you're up to date", "couldn't check").
/// </summary>
public partial class UpdateWindow : Window
{
    private UpdateChoice _choice = UpdateChoice.Later;
    private CancellationTokenSource? _download;
    private readonly AppSettings _settings;

    /// <summary>The prepared install step (set when the choice is <see cref="UpdateChoice.Install"/>).</summary>
    public Action? InstallAction { get; private set; }

    public UpdateWindow() : this(new AppSettings()) { } // designer

    public UpdateWindow(AppSettings settings)
    {
        _settings = settings;
        InitializeComponent();
        AutoCheck.IsChecked = settings.CheckForUpdates;
        AutoCheck.IsCheckedChanged += (_, _) =>
        {
            _settings.CheckForUpdates = AutoCheck.IsChecked == true;
            _settings.Save();
        };
        LaterButton.Click += (_, _) => Close();
        Closing += (_, _) => _download?.Cancel();
    }

    /// <summary>Shows the update offer; returns what the user chose.</summary>
    public static async Task<(UpdateChoice Choice, Action? Install)> OfferAsync(Window owner, AppSettings settings, UpdateCheckResult result)
    {
        var latest = result.Latest!;
        var w = new UpdateWindow(settings);
        w.Headline.Text = $"Image Skeletonizer {latest.Version.ToString(3)} is available";
        w.Detail.Text = $"You have version {Updates.CurrentVersion.ToString(3)}."
                        + (result.Newer.Count > 1 ? $" Here's what changed in the {result.Newer.Count} versions since then:" : " Here's what's new:");
        RenderMarkdown(w.Notes, Updates.Changelog(result.Newer));

        var asset = Updates.PickAsset(latest);
        if (asset == null)
        {
            // Nothing to install automatically here (e.g. Linux): offer the download page instead.
            w.InstallButton.IsVisible = false;
            w.PageButton.Classes.Add("accent");
            w.PageButton.Content = "Download page";
        }
        w.PageButton.Click += async (_, _) =>
        {
            await w.Launcher.LaunchUriAsync(new Uri(latest.PageUrl));
            if (asset == null) w.Close();
        };
        w.SkipButton.Click += (_, _) => { w._choice = UpdateChoice.Skip; w.Close(); };
        w.InstallButton.Click += async (_, _) => await w.DownloadAndPrepareAsync(asset!, latest);

        await w.ShowDialog(owner);
        return (w._choice, w.InstallAction);
    }

    /// <summary>A plain message (no changelog), e.g. the answer to a manual check.</summary>
    public static Task ShowMessageAsync(Window owner, AppSettings settings, string headline, string detail)
    {
        var w = new UpdateWindow(settings);
        w.Headline.Text = headline;
        w.Detail.Text = detail;
        w.NotesBorder.IsVisible = false;
        w.InstallButton.IsVisible = w.SkipButton.IsVisible = w.PageButton.IsVisible = false;
        w.LaterButton.Content = "OK";
        w.LaterButton.Classes.Add("accent");
        w.LaterButton.IsDefault = true;
        return w.ShowDialog(owner);
    }

    private async Task DownloadAndPrepareAsync(ReleaseAsset asset, ReleaseInfo release)
    {
        InstallButton.IsEnabled = SkipButton.IsEnabled = false;
        LaterButton.Content = "Cancel";
        ProgressPanel.IsVisible = true;
        ProgressText.Text = $"Downloading {asset.Name}…";
        _download = new CancellationTokenSource();
        try
        {
            var progress = new Progress<double>(f =>
            {
                Progress.Value = f;
                ProgressText.Text = asset.Size > 0
                    ? $"Downloading {asset.Name}… {f * asset.Size / 1048576.0:0.0} of {asset.Size / 1048576.0:0.0} MB"
                    : $"Downloading {asset.Name}… {f:P0}";
            });
            var file = await UpdateService.DownloadAsync(asset, progress, _download.Token);
            ProgressText.Text = "Preparing the update…";
            InstallAction = await UpdateService.PrepareInstallAsync(file);
            if (InstallAction == null)
            {
                // Couldn't set up an automatic install: show the download in the browser instead.
                await Launcher.LaunchUriAsync(new Uri(release.PageUrl));
                Close();
                return;
            }
            _choice = UpdateChoice.Install;
            Close();
        }
        catch (OperationCanceledException)
        {
            // closed or cancelled
        }
        catch (Exception ex)
        {
            ProgressText.Text = $"The download failed: {ex.Message}. Try again later, or use the release page.";
            InstallButton.IsEnabled = SkipButton.IsEnabled = true;
            LaterButton.Content = "Later";
        }
    }

    // ------------------------------------------------------------------ a little Markdown (as in CHANGELOG.md)

    private static readonly Regex Inline = new(@"\*\*(?<b>.+?)\*\*|`(?<c>[^`]+)`|(?<![\w*])\*(?<i>[^*\s][^*]*?)\*(?![\w*])", RegexOptions.Compiled);

    /// <summary>Headings ("## …"), bullets ("- …", continued on indented lines), **bold**, *italic* and `code`.</summary>
    public static void RenderMarkdown(Panel target, string markdown)
    {
        target.Children.Clear();
        var blocks = new List<(string Kind, string Text)>();
        foreach (var raw in markdown.Replace("\r\n", "\n").Split('\n'))
        {
            var line = raw.TrimEnd();
            if (line.Length == 0) { blocks.Add(("gap", "")); continue; }
            if (line.StartsWith('#')) { blocks.Add(("h", line.TrimStart('#').Trim())); continue; }
            var t = line.TrimStart();
            if (t.StartsWith("- ") || t.StartsWith("* ")) { blocks.Add(("li", t[2..].Trim())); continue; }
            // A wrapped continuation of the previous bullet or paragraph.
            if (blocks.Count > 0 && blocks[^1].Kind is "li" or "p") { blocks[^1] = (blocks[^1].Kind, blocks[^1].Text + " " + t); continue; }
            blocks.Add(("p", t));
        }

        bool first = true;
        foreach (var (kind, text) in blocks)
        {
            switch (kind)
            {
                case "h":
                    target.Children.Add(Rich(new TextBlock
                    {
                        FontSize = 15,
                        FontWeight = FontWeight.SemiBold,
                        Margin = new Thickness(0, first ? 6 : 14, 0, 2),
                    }, text));
                    break;
                case "li":
                {
                    var g = new Grid { ColumnDefinitions = new ColumnDefinitions("16,*") };
                    g.Children.Add(new TextBlock { Text = "•", VerticalAlignment = VerticalAlignment.Top });
                    var body = Rich(new TextBlock { TextWrapping = TextWrapping.Wrap }, text);
                    Grid.SetColumn(body, 1);
                    g.Children.Add(body);
                    target.Children.Add(g);
                    break;
                }
                case "p":
                    target.Children.Add(Rich(new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2) }, text));
                    break;
            }
            if (kind != "gap") first = false;
        }
    }

    private static TextBlock Rich(TextBlock tb, string text)
    {
        var inlines = new InlineCollection();
        int pos = 0;
        foreach (Match m in Inline.Matches(text))
        {
            if (m.Index > pos) inlines.Add(new Run(text[pos..m.Index]));
            if (m.Groups["b"].Success) inlines.Add(new Run(m.Groups["b"].Value) { FontWeight = FontWeight.SemiBold });
            else if (m.Groups["i"].Success) inlines.Add(new Run(m.Groups["i"].Value) { FontStyle = FontStyle.Italic });
            else inlines.Add(new Run(m.Groups["c"].Value) { FontFamily = new FontFamily("Consolas, Menlo, DejaVu Sans Mono, monospace") });
            pos = m.Index + m.Length;
        }
        if (pos < text.Length) inlines.Add(new Run(text[pos..]));
        tb.Inlines = inlines;
        return tb;
    }
}
