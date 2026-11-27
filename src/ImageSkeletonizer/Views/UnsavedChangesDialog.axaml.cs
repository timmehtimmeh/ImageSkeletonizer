using Avalonia.Controls;

namespace ImageSkeletonizer.Views;

public enum UnsavedChoice
{
    Save,
    DontSave,
    Cancel,
}

/// <summary>"Save changes before closing?" with Save / Don't Save / Cancel. Closing the dialog counts as Cancel.</summary>
public partial class UnsavedChangesDialog : Window
{
    public UnsavedChangesDialog() : this(null) { }

    /// <param name="documentName">Name shown in the question, e.g. "goats.isk" (null for a generic question).</param>
    public UnsavedChangesDialog(string? documentName)
    {
        InitializeComponent();
        if (documentName != null) Headline.Text = $"Save changes to “{documentName}” before closing?";
        SaveButton.Click += (_, _) => Close(UnsavedChoice.Save);
        DontSaveButton.Click += (_, _) => Close(UnsavedChoice.DontSave);
        CancelButton.Click += (_, _) => Close(UnsavedChoice.Cancel);
        Opened += (_, _) => SaveButton.Focus();
    }

    /// <summary>Shows the dialog over <paramref name="owner"/> and returns the choice (Cancel if it was closed).</summary>
    public static async Task<UnsavedChoice> AskAsync(Window owner, string? documentName)
    {
        var dlg = new UnsavedChangesDialog(documentName);
        var result = await dlg.ShowDialog<UnsavedChoice?>(owner);
        return result ?? UnsavedChoice.Cancel;
    }
}
