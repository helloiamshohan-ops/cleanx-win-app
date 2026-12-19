namespace CleanXWIN.App.Views;

using System.Windows;

/// <summary>Small dark-themed text input dialog.</summary>
public partial class TextPromptDialog : Window
{
    public TextPromptDialog(string title, string label, string initialValue)
    {
        InitializeComponent();

        HeadingText.Text = title;
        LabelText.Text = label;
        ValueBox.Text = initialValue;

        Loaded += (_, _) =>
        {
            ValueBox.Focus();
            ValueBox.SelectAll();
        };
    }

    /// <summary>Entered value when the dialog is accepted.</summary>
    public string Value => ValueBox.Text.Trim();

    private void OnSaveClick(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
        Close();
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
