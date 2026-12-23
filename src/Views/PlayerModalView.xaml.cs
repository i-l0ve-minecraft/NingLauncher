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

    private void Modal_MouseMove(object sender, MouseEventArgs e)
    {
        if (!UiSettings.Enable3D) return;

        var pos = e.GetPosition(TiltContainer);
        double w = TiltContainer.ActualWidth;
        double h = TiltContainer.ActualHeight;
        if (w == 0 || h == 0) return;

        ModalSkew.BeginAnimation(SkewTransform.AngleXProperty, null);
        ModalSkew.BeginAnimation(SkewTransform.AngleYProperty, null);
        ModalScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        ModalScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);

        double px = (pos.X / w) - 0.5;
        double py = (pos.Y / h) - 0.5;

        double angleY = px * 20;
        double angleX = -py * 20;

        double radX = angleX * Math.PI / 180;
        double radY = angleY * Math.PI / 180;

        ModalScale.ScaleX = Math.Cos(radY);
        ModalScale.ScaleY = Math.Cos(radX);
        ModalSkew.AngleX = -Math.Sin(radY) * 30;
        ModalSkew.AngleY = -Math.Sin(radX) * 30;
    }

    private void Modal_MouseLeave(object sender, MouseEventArgs e)
    {
        var duration = TimeSpan.FromMilliseconds(400);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

        var animSkewX = new DoubleAnimation(0, duration) { EasingFunction = ease };
        var animSkewY = new DoubleAnimation(0, duration) { EasingFunction = ease };
        var animScaleX = new DoubleAnimation(1.0, duration) { EasingFunction = ease };
        var animScaleY = new DoubleAnimation(1.0, duration) { EasingFunction = ease };

        animSkewX.Completed += (s, ev) => { ModalSkew.BeginAnimation(SkewTransform.AngleXProperty, null); ModalSkew.AngleX = 0; };
        animSkewY.Completed += (s, ev) => { ModalSkew.BeginAnimation(SkewTransform.AngleYProperty, null); ModalSkew.AngleY = 0; };
        animScaleX.Completed += (s, ev) => { ModalScale.BeginAnimation(ScaleTransform.ScaleXProperty, null); ModalScale.ScaleX = 1.0; };
        animScaleY.Completed += (s, ev) => { ModalScale.BeginAnimation(ScaleTransform.ScaleYProperty, null); ModalScale.ScaleY = 1.0; };

        ModalSkew.BeginAnimation(SkewTransform.AngleXProperty, animSkewX);
        ModalSkew.BeginAnimation(SkewTransform.AngleYProperty, animSkewY);
        ModalScale.BeginAnimation(ScaleTransform.ScaleXProperty, animScaleX);
        ModalScale.BeginAnimation(ScaleTransform.ScaleYProperty, animScaleY);
    }
}