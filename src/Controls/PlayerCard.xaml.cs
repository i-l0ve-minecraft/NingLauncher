using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Animation;
using NingLauncher.Helpers;
using NingLauncher.Models;
using NingLauncher.Services;

namespace NingLauncher.Controls
{
    public partial class PlayerCard : UserControl
    {
        public PlayerProfile? Player { get; set; }
        public event Action<PlayerProfile>? PlayerClicked;

        public PlayerCard()
        {
            InitializeComponent();
        }

        public async void SetPlayer(PlayerProfile? player, int slotNumber, bool isOnline)
        {            SlotNumber.Text = slotNumber.ToString("D2");

            if (player == null || string.IsNullOrEmpty(player.Nick))
            {
                Player = null;
                AvatarImg.Source = null;
                OnlineDot.Visibility = Visibility.Collapsed;
                return;
            }

            Player = player;
            ApplyGlow(player.ActiveGlow);

            if (isOnline) OnlineDot.Visibility = Visibility.Visible;
            else OnlineDot.Visibility = Visibility.Collapsed;

            AvatarImg.Source = await LoadAvatarAsync(player.Nick);
        }
        /// <summary>Карточка для главной: аватар + ник, без номера слота.</summary>
        public async void ShowPlayer(string? nick)
        {
            SlotNumber.Visibility = Visibility.Collapsed;
            OnlineDot.Visibility = Visibility.Collapsed;

            if (string.IsNullOrWhiteSpace(nick))
            {
                Player = null;
                AvatarImg.Source = null;
                return;
            }

            Player = new PlayerProfile { Nick = nick };
            AvatarImg.Source = await LoadAvatarAsync(nick);
        }

        private void ApplyGlow(string? glowClass)
        {
            if (!UiSettings.EnableGlow) return;
            if (string.IsNullOrEmpty(glowClass) || glowClass == "glow-none") return;

            Color glowColor = Colors.Transparent;
            if (glowClass.StartsWith("#"))
            {
                try { glowColor = (Color)ColorConverter.ConvertFromString(glowClass); } catch { }
            }
            else
            {
                switch (glowClass)
                {
                    case "glow-lime": glowColor = (Color)ColorConverter.ConvertFromString("#b6ff5c"); break;
                    case "glow-gold": glowColor = (Color)ColorConverter.ConvertFromString("#e8c96a"); break;
                    case "glow-purple": glowColor = (Color)ColorConverter.ConvertFromString("#c39dff"); break;
                    case "glow-red": glowColor = (Color)ColorConverter.ConvertFromString("#ff8080"); break;
                    case "glow-blue": glowColor = (Color)ColorConverter.ConvertFromString("#7dc3ff"); break;
                    default: glowColor = (Color)ColorConverter.ConvertFromString("#a3c47a"); break;
                }
            }



            if (glowColor != Colors.Transparent)
            {
                GlowEffectOuter.Color = glowColor;
                GlowEffectOuter.BlurRadius = 35; // Увеличили радиус размытия
                GlowEffectOuter.Opacity = 0.9;   // Увеличили непрозрачность
            }
        }

        private void ClipBorder_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (sender is Border border)
            {
                border.Clip = new RectangleGeometry(new Rect(0, 0, border.ActualWidth, border.ActualHeight), 12, 12);
            }
        }

        /// <summary>Аватар с сайта, иначе с mc-heads. Оба варианта идут через общий кэш.</summary>
        private static async Task<ImageSource?> LoadAvatarAsync(string nick)
        {
            string encoded = Uri.EscapeDataString(nick);

            var image = await ImageCache.GetAsync(ApiClient.MediaUrl(encoded + ".png"));
            if (image != null) return image;

            return await ImageCache.GetAsync($"https://mc-heads.net/body/{encoded}");
        }

        private void OnMouseEnter(object sender, MouseEventArgs e)
        {
            var anim = new DoubleAnimation(0.15, TimeSpan.FromMilliseconds(150));
            Glare.BeginAnimation(OpacityProperty, anim);
        }

        private void OnMouseLeave(object sender, MouseEventArgs e)
        {
            var duration = TimeSpan.FromMilliseconds(300);
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

            var animScaleX = new DoubleAnimation(1.0, duration) { EasingFunction = ease };
            var animScaleY = new DoubleAnimation(1.0, duration) { EasingFunction = ease };
            var animSkewX = new DoubleAnimation(0, duration) { EasingFunction = ease };
            var animSkewY = new DoubleAnimation(0, duration) { EasingFunction = ease };
            var animTransY = new DoubleAnimation(0, duration) { EasingFunction = ease };

            animSkewX.Completed += (s, ev) => { CardSkew.BeginAnimation(SkewTransform.AngleXProperty, null); CardSkew.AngleX = 0; };
            animSkewY.Completed += (s, ev) => { CardSkew.BeginAnimation(SkewTransform.AngleYProperty, null); CardSkew.AngleY = 0; };
            animScaleX.Completed += (s, ev) => { CardScale.BeginAnimation(ScaleTransform.ScaleXProperty, null); CardScale.ScaleX = 1.0; };
            animScaleY.Completed += (s, ev) => { CardScale.BeginAnimation(ScaleTransform.ScaleYProperty, null); CardScale.ScaleY = 1.0; };
            animTransY.Completed += (s, ev) => { CardTranslate.BeginAnimation(TranslateTransform.YProperty, null); CardTranslate.Y = 0; };

            CardSkew.BeginAnimation(SkewTransform.AngleXProperty, animSkewX);
            CardSkew.BeginAnimation(SkewTransform.AngleYProperty, animSkewY);
            CardScale.BeginAnimation(ScaleTransform.ScaleXProperty, animScaleX);
            CardScale.BeginAnimation(ScaleTransform.ScaleYProperty, animScaleY);
            CardTranslate.BeginAnimation(TranslateTransform.YProperty, animTransY);

            var glareAnim = new DoubleAnimation(0, TimeSpan.FromMilliseconds(200));
            Glare.BeginAnimation(OpacityProperty, glareAnim);
        }

        private void OnMouseMove(object sender, MouseEventArgs e)
        {
            if (!UiSettings.Enable3D) return;

            var pos = e.GetPosition(TiltContainer);
            double w = TiltContainer.ActualWidth;
            double h = TiltContainer.ActualHeight;
            if (w == 0 || h == 0) return;

            CardSkew.BeginAnimation(SkewTransform.AngleXProperty, null);
            CardSkew.BeginAnimation(SkewTransform.AngleYProperty, null);
            CardScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            CardScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            CardTranslate.BeginAnimation(TranslateTransform.YProperty, null);

            double px = (pos.X / w) - 0.5;
            double py = (pos.Y / h) - 0.5;

            double angleY = px * 28;
            double angleX = -py * 28;

            double radX = angleX * Math.PI / 180;
            double radY = angleY * Math.PI / 180;

            CardScale.ScaleX = Math.Cos(radY) * 1.05;
            CardScale.ScaleY = Math.Cos(radX) * 1.05;
            CardSkew.AngleX = -Math.Sin(radY) * 30;
            CardSkew.AngleY = -Math.Sin(radX) * 30;
            CardTranslate.Y = -5;

            var glareBrush = Glare.Background as LinearGradientBrush;
            if (glareBrush != null)
            {
                double sx = 50 - (px * 2) * 50;
                double sy = 50 - (py * 2) * 50;
                glareBrush.StartPoint = new Point(sx / 100, sy / 100);
                glareBrush.EndPoint = new Point((sx + 100) / 100, (sy + 100) / 100);
            }
        }

        private void OnMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (Player != null) PlayerClicked?.Invoke(Player);
        }
    }
}