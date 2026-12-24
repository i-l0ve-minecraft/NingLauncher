using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
namespace NingLauncher.Services;
public static class ThemeEditor
{
    private static readonly string[] Keys = { "Accent", "AccentHover", "AccentColor", "Bg", "Text" };
    public static bool Valid(string value) => string.IsNullOrWhiteSpace(value) || Regex.IsMatch(value.Trim(), "^#[0-9a-fA-F]{6}$");
    public static void Apply(Config cfg)
    {
        var resources = Application.Current.Resources;
        foreach (var key in Keys) resources.Remove(key);
        Set("Accent", cfg.CustomAccent); Set("AccentHover", cfg.CustomAccent); Set("Bg", cfg.CustomBackground); Set("Text", cfg.CustomText);
        if (!string.IsNullOrWhiteSpace(cfg.CustomAccent) && Valid(cfg.CustomAccent)) resources["AccentColor"] = (Color)ColorConverter.ConvertFromString(cfg.CustomAccent);
        void Set(string key, string value)
        { if (!string.IsNullOrWhiteSpace(value) && Valid(value)) resources[key] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(value)); }
    }
}
