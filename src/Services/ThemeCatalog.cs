using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NingLauncher.Services;

/// <summary>Одна тема оформления: id совпадает с именем файла в Themes и картинкой в Assets/Backdrops.</summary>
public sealed class ThemeInfo
{
    public ThemeInfo(string id, string name, string note, bool dark, string accent, string card, string bg,
        string scene, string ambient)
    {
        Id = id;
        Name = name;
        Note = note;
        IsDark = dark;
        AccentBrush = Brush(accent);
        CardBrush = Brush(card);
        BgBrush = Brush(bg);
        Scene = scene;
        Ambient = ambient;
        Preview = PreviewBrush(accent, card, bg);
    }

    public string Id { get; }
    public string Name { get; }
    public string Note { get; }
    public bool IsDark { get; }

    /// <summary>Акцент, карточка и фон — для превью в настройках.</summary>
    public Brush AccentBrush { get; }
    public Brush CardBrush { get; }
    public Brush BgBrush { get; }
    public LinearGradientBrush Preview { get; }

    /// <summary>Тип сцены арта (forest, hills, night, ...) — для будущих вариантов.</summary>
    public string Scene { get; }

    /// <summary>Частицы обоев и Главной: petals | leaves | fireflies | embers | bubbles | sparkles | snow | none.</summary>
    public string Ambient { get; }

    public string HeroPath => $"/Assets/Backdrops/{Id.ToLowerInvariant()}.jpg";

    /// <summary>Мини-превью арта для галереи тем.</summary>
    public ImageSource Thumb => ThemeCatalog.Hero(Id, 260);

    private static Brush Brush(string hex) =>
        new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));

    private static LinearGradientBrush PreviewBrush(string accent, string card, string bg)
    {
        var brush = new LinearGradientBrush(
            (Color)ColorConverter.ConvertFromString(bg),
            (Color)ColorConverter.ConvertFromString(card), 90);
        brush.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(accent), 0.88));
        return brush;
    }
}

public static class ThemeCatalog
{
    public static IReadOnlyList<ThemeInfo> All { get; } = new List<ThemeInfo>
    {
        new("Dark", "Ning Dark", "Базовая тёмная", true,
            "#1BD96A", "#171A20", "#0E1014", "forest", "fireflies"),
        new("Light", "Ning Light", "Базовая светлая", false,
            "#12A854", "#FFFFFF", "#F4F6F9", "hills", "leaves"),
        new("MidnightBlue", "Midnight Blue", "Ночной синий", true,
            "#5C9CFF", "#141B2E", "#0B1020", "night", "sparkles"),
        new("Amethyst", "Amethyst", "Энд / аметист", true,
            "#B977FF", "#1C1626", "#120E1A", "islands", "sparkles"),
        new("NetherEmber", "Nether Ember", "Нижний мир", true,
            "#FF6B4A", "#211313", "#150C0C", "lava", "embers"),
        new("OceanDepth", "Ocean Depth", "Глубина", true,
            "#22D3EE", "#0C2130", "#06141A", "ocean", "bubbles"),
        new("Frost", "Frost", "Зимняя светлая", false,
            "#2F7FD8", "#FFFFFF", "#EAF1F8", "snow", "snow"),
        new("Sakura", "Sakura", "Сакура", false,
            "#E8557E", "#FFFFFF", "#FFF6F8", "sakura", "petals"),
        new("Paper", "Paper", "Бумага / чтение", false,
            "#2E7D5B", "#FFFDF8", "#F6F1E7", "paper", "none"),
        new("Terminal", "Terminal", "Высокий контраст", true,
            "#39FF14", "#0A0A0A", "#000000", "terminal", "none"),
    };

    private static readonly Dictionary<string, ImageSource> HeroCache = new(StringComparer.OrdinalIgnoreCase);

    public static ThemeInfo Get(string? id) =>
        All.FirstOrDefault(t => string.Equals(t.Id, id, StringComparison.OrdinalIgnoreCase)) ?? All[0];

    /// <summary>Арт темы, декодированный один раз и уменьшенный под окно.</summary>
    public static ImageSource Hero(string? id, int decodeWidth = 1920)
    {
        var theme = Get(id);
        string key = theme.Id + "@" + decodeWidth;
        if (HeroCache.TryGetValue(key, out var cached)) return cached;

        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.UriSource = new Uri($"pack://application:,,,{theme.HeroPath}", UriKind.Absolute);
        bmp.DecodePixelWidth = decodeWidth;
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        bmp.EndInit();
        bmp.Freeze();
        HeroCache[key] = bmp;
        return bmp;
    }
}
