using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace ImageSkeletonizer.Views;

/// <summary>Explains every option and interaction. Built from <see cref="HelpContent"/>; the search box filters it.</summary>
public partial class HelpWindow : Window
{
    private readonly List<(Control Header, TextBlock? Intro, List<(Control Row, string Text)> Rows)> _sections = new();

    public HelpWindow()
    {
        InitializeComponent();
        Build();
        SearchBox.TextChanged += (_, _) => Filter(SearchBox.Text);
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                if (!string.IsNullOrEmpty(SearchBox.Text)) SearchBox.Text = "";
                else Close();
                e.Handled = true;
            }
        };
        Opened += (_, _) => SearchBox.Focus();
    }

    private void Build()
    {
        var muted = new SolidColorBrush(Color.FromArgb(200, 120, 120, 120));
        foreach (var section in HelpContent.Sections)
        {
            var header = new TextBlock
            {
                Text = section.Title,
                FontSize = 16,
                FontWeight = FontWeight.SemiBold,
                Margin = new Thickness(0, 18, 0, 4),
            };
            HelpBody.Children.Add(header);
            TextBlock? intro = null;
            if (section.Intro != null)
            {
                intro = new TextBlock { Text = section.Intro, TextWrapping = TextWrapping.Wrap, Opacity = 0.8, Margin = new Thickness(0, 0, 0, 6) };
                HelpBody.Children.Add(intro);
            }
            var rows = new List<(Control, string)>();
            foreach (var entry in section.Entries)
            {
                var grid = new Grid
                {
                    ColumnDefinitions = new ColumnDefinitions("230,*"),
                    Margin = new Thickness(0, 4),
                };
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
                HelpBody.Children.Add(grid);
                rows.Add((grid, (section.Title + " " + entry.Term + " " + entry.Text).ToLowerInvariant()));
            }
            _sections.Add((header, intro, rows));
        }
        _noMatches = new TextBlock { Text = "Nothing matches that search.", Foreground = muted, Margin = new Thickness(0, 18), IsVisible = false };
        HelpBody.Children.Add(_noMatches);
    }

    private TextBlock _noMatches = null!;

    private void Filter(string? query)
    {
        var words = (query ?? "").ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        bool any = false;
        foreach (var (header, intro, rows) in _sections)
        {
            bool sectionAny = false;
            foreach (var (row, text) in rows)
            {
                bool match = words.All(w => text.Contains(w));
                row.IsVisible = match;
                sectionAny |= match;
            }
            header.IsVisible = sectionAny;
            if (intro != null) intro.IsVisible = sectionAny && words.Length == 0;
            any |= sectionAny;
        }
        _noMatches.IsVisible = !any;
        Scroller.Offset = new Vector(0, 0);
    }
}
