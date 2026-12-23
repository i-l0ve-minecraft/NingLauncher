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
            Glare.BeginAnimation(OpacityProperty, null);
            if (Motion.Enabled) Glare.BeginAnimation(OpacityProperty, new DoubleAnimation(0.15, TimeSpan.FromMilliseconds(150)));
            else Glare.Opacity = 0;
        }

        private void OnMouseLeave(object sender, MouseEventArgs e)
        {
            Glare.BeginAnimation(OpacityProperty, null);
            Glare.Opacity = 0;
            if (Motion.Enabled) Glare.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(160)));
        }

        private void OnMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (Player != null) PlayerClicked?.Invoke(Player);
        }
    }
}