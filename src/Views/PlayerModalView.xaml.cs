using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using NingLauncher.Helpers;
using NingLauncher.Models;
using NingLauncher.Services;

namespace NingLauncher.Views;

public partial class PlayerModalView : UserControl
{
    public event Action? CloseRequested;

    public PlayerModalView(PlayerProfile player)
    {
        InitializeComponent();

        _ = LoadImageAsync(player.Nick);

        if (player.DescriptionHidden)
        {
            TextPanel.Visibility = Visibility.Collapsed;
            InfoBtn.Visibility = Visibility.Collapsed;
        }
        else
        {
            NickText.Text = player.Nick;
            DescViewer.Document = RichTextHelper.Parse(string.IsNullOrEmpty(player.Description) ? "Описание отсутствует" : player.Description);
        }
    }

    private void ClipTopBorder_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (sender is Border border)
        {
            border.Clip = new RectangleGeometry(new Rect(0, 0, border.ActualWidth, border.ActualHeight), 20, 20);
        }
    }

    private async System.Threading.Tasks.Task LoadImageAsync(string nick)
    {
        string encoded = Uri.EscapeDataString(nick);
        var image = await ImageCache.GetAsync(ApiClient.MediaUrl(encoded + ".png"), 512)
                    ?? await ImageCache.GetAsync($"https://mc-heads.net/body/{encoded}", 512);

        if (image != null) AvatarImg.Source = image;
    }

    private void Close_Click(object sender, RoutedEventArgs e) => CloseRequested?.Invoke();

    private void More_Click(object sender, RoutedEventArgs e)
    {
        (Window.GetWindow(this) as MainWindow)?.ShowNotification("Полное описание профиля пока в разработке");
    }

}
