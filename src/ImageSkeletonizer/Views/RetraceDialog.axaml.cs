using Avalonia.Controls;

namespace ImageSkeletonizer.Views;

/// <summary>Asks before a settings change re-traces over edits to traced lines.</summary>
public partial class RetraceDialog : Window
{
    public RetraceDialog()
    {
        InitializeComponent();
        RetraceButton.Click += (_, _) => Close(true);
        CancelButton.Click += (_, _) => Close(false);
        Opened += (_, _) => CancelButton.Focus(); // the safe choice has focus
    }

    /// <summary>Returns whether to re-trace, and whether the user ticked "Don't ask again".</summary>
    public static async Task<(bool Proceed, bool DontAskAgain)> AskAsync(Window owner)
    {
        var dlg = new RetraceDialog();
        var result = await dlg.ShowDialog<bool?>(owner);
        bool proceed = result == true;
        // "Don't ask again" only means something if they went ahead.
        return (proceed, proceed && dlg.DontAskCheck.IsChecked == true);
    }
}
