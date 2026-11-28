using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using System.Text.RegularExpressions;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace ImageSkeletonizer.Views;

/// <summary>
/// Explains every option and interaction, one tab per section of <see cref="HelpContent"/>. Typing in the search box
/// replaces the tabs with the matching entries from all sections; clicking a section title there jumps to its tab.
/// </summary>
public partial class HelpWindow : Window
{
    /// <summary>The "Check for updates" button was clicked (the main window does the checking).</summary>
    public event EventHandler? CheckForUpdatesRequested;

    public HelpWindow()
    {
        InitializeComponent();
        VersionText.Text = $"Version {ImageSkeletonizer.Core.Updates.CurrentVersion.ToString(3)}";
        CheckUpdatesButton.Click += async (_, _) =>
        {
            CheckUpdatesButton.IsEnabled = false;
            CheckUpdatesButton.Content = "Checking…";
            CheckForUpdatesRequested?.Invoke(this, EventArgs.Empty);
            await Task.Delay(1500); // the main window shows the answer; avoid double clicks meanwhile
            CheckUpdatesButton.Content = "Check for updates";
            CheckUpdatesButton.IsEnabled = true;
        };
        BuildTabs();
        SearchBox.TextChanged += (_, _) => Filter(SearchBox.Text);
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                if (!string.IsNullOrEmpty(SearchBox.Text)) SearchBox.Text = "";
                else Close();
                e.Handled = true;
            }
            else if (e.KeyModifiers == KeyModifiers.Control && e.Key is Key.Tab or Key.PageDown or Key.PageUp)
            {
                // Ctrl+Tab / Ctrl+PageDown: next tab; Ctrl+PageUp: previous tab.
                int n = Tabs.ItemCount, step = e.Key == Key.PageUp ? -1 : 1;
                Tabs.SelectedIndex = ((Tabs.SelectedIndex + step) % n + n) % n;
                e.Handled = true;
            }
        };
        Opened += (_, _) => SearchBox.Focus();
    }

    /// <summary>Shows the tab whose section title or tab label contains <paramref name="name"/>.</summary>
    public void ShowSection(string name)
    {
        var i = HelpContent.Sections.ToList().FindIndex(s =>
            s.Title.Contains(name, StringComparison.OrdinalIgnoreCase) || s.Tab.Contains(name, StringComparison.OrdinalIgnoreCase));
        if (i >= 0)
        {
            SearchBox.Text = "";
            Tabs.SelectedIndex = i;
        }
    }

    private void BuildTabs()
    {
        var items = new List<TabItem>();
        foreach (var section in HelpContent.Sections)
        {
            var body = new StackPanel { Margin = new Thickness(20, 4, 20, 24), Spacing = 2 };
            AddSection(body, section, section.Entries, showIntro: true, jumpTo: null);
            items.Add(new TabItem
            {
                Header = section.Tab,
                Content = new ScrollViewer { HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, Content = body },
            });
        }
        Tabs.ItemsSource = items;
        Tabs.SelectedIndex = 0;
    }

    private static void AddSection(Panel target, HelpContent.Section section, IEnumerable<HelpContent.Entry> entries, bool showIntro, Action? jumpTo)
    {
        var header = new TextBlock
        {
            Text = section.Title,
            FontSize = 18,
            FontWeight = FontWeight.SemiBold,
            Margin = new Thickness(0, 14, 0, 6),
        };
        if (jumpTo != null)
        {
            header.Cursor = new Cursor(StandardCursorType.Hand);
            header.TextDecorations = TextDecorations.Underline;
            ToolTip.SetTip(header, "Open this section's tab");
            header.PointerPressed += (_, _) => jumpTo();
        }
        target.Children.Add(header);
        if (showIntro && section.Intro != null)
            target.Children.Add(WithKeys(new TextBlock { TextWrapping = TextWrapping.Wrap, Opacity = 0.8, Margin = new Thickness(0, 0, 0, 8) }, section.Intro));

        foreach (var entry in entries)
        {
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("210,*"), Margin = new Thickness(0, 4) };
            grid.Children.Add(WithKeys(new TextBlock
            {
                FontWeight = FontWeight.SemiBold,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 14, 0),
                VerticalAlignment = VerticalAlignment.Top,
            }, entry.Term));
            var text = WithKeys(new TextBlock { TextWrapping = TextWrapping.Wrap }, entry.Text);
            Grid.SetColumn(text, 1);
            grid.Children.Add(text);
            target.Children.Add(grid);
        }
    }

    // ------------------------------------------------------------------ keycaps

    private const string KeyName = @"(?:Ctrl|Shift|Alt|Option|Cmd|Esc|Enter|Backspace|Tab|F\d{1,2}|Delete(?! (?:node|path|the|a)\b))";

    /// <summary>
    /// Keys in help text: modifier and named keys (optionally chained with + to more keys or a single letter, e.g.
    /// Ctrl+Shift+S), and single-letter keys marked as [[D]] in <see cref="HelpContent"/>. "Ctrl+click" caps only Ctrl.
    /// </summary>
    private static readonly Regex KeyPattern = new(
        $@"\[\[(?<letter>[^\]]+)\]\]|(?<![\w+])(?<combo>{KeyName}(?:\+(?:{KeyName}|[A-Z0-9](?![\w])))*)(?![\w])",
        RegexOptions.Compiled);

    private static string PlainText(string text) => text.Replace("[[", "").Replace("]]", "");

    /// <summary>Fills <paramref name="tb"/> with <paramref name="text"/>, drawing each key as a grey keycap.</summary>
    private static TextBlock WithKeys(TextBlock tb, string text)
    {
        var inlines = new InlineCollection();
        int pos = 0;
        foreach (Match m in KeyPattern.Matches(text))
        {
            if (m.Index > pos) inlines.Add(new Run(text[pos..m.Index]));
            var keys = m.Groups["letter"].Success ? new[] { m.Groups["letter"].Value } : m.Groups["combo"].Value.Split('+');
            for (int i = 0; i < keys.Length; i++)
            {
                if (i > 0) inlines.Add(new Run("+"));
                inlines.Add(new InlineUIContainer(KeyCap(keys[i])) { BaselineAlignment = BaselineAlignment.Center });
            }
            pos = m.Index + m.Length;
        }
        if (pos < text.Length) inlines.Add(new Run(text[pos..]));
        tb.Inlines = inlines;
        tb.LineHeight = 22; // same for every line, so keycaps don't make rows taller than their neighbours
        return tb;
    }

    private static readonly IBrush KeyBackground = new SolidColorBrush(Color.FromRgb(0xEC, 0xEC, 0xEE));
    private static readonly IBrush KeyBorder = new SolidColorBrush(Color.FromRgb(0xC8, 0xC8, 0xCC));

    private static Control KeyCap(string key) => new Border
    {
        Background = KeyBackground,
        BorderBrush = KeyBorder,
        BorderThickness = new Thickness(1, 1, 1, 2), // slightly heavier bottom edge, like a key
        CornerRadius = new CornerRadius(4),
        RenderTransform = new TranslateTransform(0, 2), // sit on the text's baseline without changing line height
        Padding = new Thickness(5, 0, 5, 0),
        Margin = new Thickness(1, 0),
        Child = new TextBlock
        {
            Text = key,
            FontSize = 12,
            LineHeight = 15,
            FontWeight = FontWeight.SemiBold,
            Foreground = Brushes.Black,
            VerticalAlignment = VerticalAlignment.Center,
        },
    };

    private void Filter(string? query)
    {
        var words = (query ?? "").ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        bool searching = words.Length > 0;
        Tabs.IsVisible = !searching;
        ResultsScroller.IsVisible = searching;
        Results.Children.Clear();
        if (!searching) return;

        int found = 0;
        var sections = HelpContent.Sections;
        for (int i = 0; i < sections.Count; i++)
        {
            var section = sections[i];
            var matches = section.Entries
                .Where(e => words.All(w => PlainText(section.Title + " " + section.Tab + " " + e.Term + " " + e.Text).ToLowerInvariant().Contains(w)))
                .ToList();
            if (matches.Count == 0) continue;
            found += matches.Count;
            int index = i;
            AddSection(Results, section, matches, showIntro: false, jumpTo: () => ShowSection(sections[index].Title));
        }
        Results.Children.Insert(0, new TextBlock
        {
            Text = found == 0 ? "Nothing matches that search." : $"{found} match{(found == 1 ? "" : "es")} — click a section title to open its tab.",
            Opacity = 0.7,
            Margin = new Thickness(0, 4, 0, 0),
        });
        ResultsScroller.Offset = new Vector(0, 0);
    }
}
