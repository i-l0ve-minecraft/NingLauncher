using System;
using System.Windows;
using System.Windows.Controls;

namespace NingLauncher.Views;

/// <summary>Внутренний диалог подтверждения вместо MessageBox.</summary>
public partial class ConfirmDialog : UserControl
{
    public event Action<bool?>? Result;

    public ConfirmDialog(string title, string message, string yesText, string? noText, bool cancel, bool danger = false)
    {
        InitializeComponent();

        TitleText.Text = title;
        MessageText.Text = message;

        YesButton.Content = yesText;
        if (danger)
        {
            YesButton.Background = (System.Windows.Media.Brush)FindResource("Danger");
            YesButton.Foreground = System.Windows.Media.Brushes.White;
        }

        if (string.IsNullOrEmpty(noText))
        {
            NoButton.Visibility = Visibility.Collapsed;
        }
        else
        {
            NoButton.Content = noText;
        }

        CancelButton.Visibility = cancel ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Yes_Click(object sender, RoutedEventArgs e) => Result?.Invoke(true);
    private void No_Click(object sender, RoutedEventArgs e) => Result?.Invoke(false);
    private void Cancel_Click(object sender, RoutedEventArgs e) => Result?.Invoke(null);

    /// <summary>Клик по затемнению или Esc — как «Отмена».</summary>
    public void Cancel() => Result?.Invoke(null);
}
