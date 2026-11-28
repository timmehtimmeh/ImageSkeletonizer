using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace ImageSkeletonizer.Views;

/// <summary>
/// Explains every option and interaction, one tab per section of <see cref="HelpContent"/>. Typing in the search box
/// replaces the tabs with the matching entries from all sections; clicking a section title there jumps to its tab.
/// </summary>
public partial class HelpWindow : Window
{
    public HelpWindow()
    {
        InitializeComponent();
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
            target.Children.Add(new TextBlock { Text = section.Intro, TextWrapping = TextWrapping.Wrap, Opacity = 0.8, Margin = new Thickness(0, 0, 0, 8) });

        foreach (var entry in entries)
        {
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("210,*"), Margin = new Thickness(0, 4) };
            grid.Children.Add(new TextBlock
            {
                Text = entry.Term,
                FontWeight = FontWeight.SemiBold,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 14, 0),
                VerticalAlignment = VerticalAlignment.Top,
            });
            var text = new TextBlock { Text = entry.Text, TextWrapping = TextWrapping.Wrap };
            Grid.SetColumn(text, 1);
            grid.Children.Add(text);
            target.Children.Add(grid);
        }
    }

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
                .Where(e => words.All(w => (section.Title + " " + section.Tab + " " + e.Term + " " + e.Text).ToLowerInvariant().Contains(w)))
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
