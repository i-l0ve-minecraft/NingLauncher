using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using NingLauncher.Helpers;
using NingLauncher.Models;
using NingLauncher.Services;

namespace NingLauncher.Views;

public partial class CosmeticsView : UserControl
{
    private readonly ApiClient _api;
    private List<CosmeticItem> _allItems = new();
    private MyCosmeticsResponse _myCosmetics = new();

    public event Action<string, string>? ErrorOccurred;

    public CosmeticsView(ApiClient api)
    {
        InitializeComponent();
        _api = api;
        Loaded += async (_, _) => await LoadDataAsync();
    }

    private async System.Threading.Tasks.Task LoadDataAsync()
    {
        try
        {
            _allItems = await _api.GetAsync<List<CosmeticItem>>("cosmetics/items");
            _myCosmetics = await _api.GetAsync<MyCosmeticsResponse>("cosmetics/my");

            RenderItems();
        }
        catch (Exception ex)
        {
            ErrorOccurred?.Invoke("Ошибка загрузки косметики", ex.Message);
        }
    }

    private void RenderItems()
    {
        ItemsPanel.Children.Clear();

        foreach (var item in _allItems)
        {
            bool isOwned = _myCosmetics.Items.Contains(item.Id);

            // Пропускаем предметы, которых нет в инвентаре
            if (!isOwned) continue;

            bool isActive = _myCosmetics.Active.TryGetValue(item.Type, out var activeId) && activeId == item.Id;

            // Создаем карточку
            var border = new Border
            {
                Width = 176,
                Height = 150,
                Margin = new Thickness(0, 0, 12, 12),
                CornerRadius = new CornerRadius(12),
                Background = (Brush)FindResource("Card2"),
                BorderThickness = new Thickness(isActive ? 2 : 1),
                BorderBrush = isActive ? (Brush)FindResource("Accent") : (Brush)FindResource("Line"),
                Padding = new Thickness(12),
                Cursor = System.Windows.Input.Cursors.Hand
            };

            // Эффект свечения для активного (усиленный)
            if (isActive && UiSettings.EnableGlow && !string.IsNullOrEmpty(item.CssClass))
            {
                border.Effect = new DropShadowEffect
                {
                    Color = GetGlowColor(item.CssClass),
                    BlurRadius = 30,
                    ShadowDepth = 0,
                    Opacity = 0.8
                };
            }

            var stack = new StackPanel();

            stack.Children.Add(new TextBlock
            {
                Text = item.Name,
                FontWeight = FontWeights.SemiBold,
                FontSize = 13,
                Foreground = (Brush)FindResource("Text"),
                TextWrapping = TextWrapping.Wrap,
                TextAlignment = TextAlignment.Left
            });

            stack.Children.Add(new TextBlock
            {
                Text = item.Description,
                FontSize = 11,
                Foreground = (Brush)FindResource("Muted"),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 6, 0, 0),
                TextAlignment = TextAlignment.Left
            });

            if (isActive)
            {
                stack.Children.Add(new TextBlock
                {
                    Text = "Активно",
                    FontSize = 10,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = (Brush)FindResource("Accent"),
                    Margin = new Thickness(0, 8, 0, 0)
                });
            }

            border.Child = stack;
            border.MouseDown += async (s, e) => await EquipItem(item);

            ItemsPanel.Children.Add(border);
        }
    }

    private async System.Threading.Tasks.Task EquipItem(CosmeticItem item)
    {
        try
        {
            // Если предмет уже активен — снимаем его (glow-none)
            string equipId = _myCosmetics.Active.TryGetValue(item.Type, out var current) && current == item.Id
                ? "glow-none"
                : item.Id;

            await _api.PostAsync("cosmetics/equip", new { type = item.Type, itemId = equipId });

            // Перезапрашиваем состояние
            _myCosmetics = await _api.GetAsync<MyCosmeticsResponse>("cosmetics/my");
            RenderItems();
        }
        catch (Exception ex)
        {
            ErrorOccurred?.Invoke("Не удалось сменить косметику", ex.Message);
        }
    }

    private Color GetGlowColor(string cssClass)
    {
        if (cssClass.StartsWith("#"))
        {
            try { return (Color)ColorConverter.ConvertFromString(cssClass); } catch { }
        }

        return cssClass switch
        {
            "glow-lime" => (Color)ColorConverter.ConvertFromString("#b6ff5c"),
            "glow-gold" => (Color)ColorConverter.ConvertFromString("#e8c96a"),
            "glow-purple" => (Color)ColorConverter.ConvertFromString("#c39dff"),
            "glow-red" => (Color)ColorConverter.ConvertFromString("#ff8080"),
            "glow-blue" => (Color)ColorConverter.ConvertFromString("#7dc3ff"),
            _ => Colors.Transparent
        };
    }
}