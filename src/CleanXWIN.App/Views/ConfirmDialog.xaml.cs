namespace CleanXWIN.App.Views;

using System.Windows;
using System.Windows.Input;

/// <summary>Dark-themed confirmation dialog used for every destructive operation.</summary>
public partial class ConfirmDialog : Window
{
    public ConfirmDialog(string title, string message, string confirmLabel, bool destructive)
    {
        InitializeComponent();

        HeadingText.Text = title;
        MessageText.Text = message;
        ConfirmButton.Content = confirmLabel;

        if (destructive)
        {
            ConfirmButton.Style = (Style)FindResource("DangerButton");
            ConfirmButton.Background = (System.Windows.Media.Brush)FindResource("CardAltBrush");
        }

        KeyDown += OnKeyDown;
        Loaded += (_, _) => ConfirmButton.Focus();
    }

    private void OnConfirmClick(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
        Close();
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            DialogResult = false;
            Close();
        }
    }
}
