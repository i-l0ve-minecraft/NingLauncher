namespace NingLauncher.Services;

public enum SeasonMode
{
    /// <summary>Обычное оформление.</summary>
    Off,

    /// <summary>Зима: снегопад по всему окну.</summary>
    Snow,

    /// <summary>Новогодняя неделя: снегопад и гирлянда.</summary>
    NewYear,
}

/// <summary>
/// Когда включать зимнее оформление. По умолчанию — сам: снег с 1 декабря по конец февраля,
/// гирлянды в новогоднюю неделю (26 декабря — 7 января).
/// </summary>
public static class SeasonalTheme
{
    public const string Auto = "auto";

    /// <summary>Новогодняя неделя: 26.12 — 07.01 включительно.</summary>
    public static bool IsNewYearWeek(DateTime date) =>
        (date.Month == 12 && date.Day >= 26) || (date.Month == 1 && date.Day <= 7);

    /// <summary>Снежный сезон: с 15 ноября по конец февраля.</summary>
    public static bool IsSnowSeason(DateTime date) =>
        (date.Month == 11 && date.Day >= 15) || date.Month is 12 or 1 or 2;

    /// <summary>Настройка → фактический режим. Неизвестное значение считается «авто».</summary>
    public static SeasonMode Resolve(string? setting, DateTime now)
    {
        switch ((setting ?? Auto).Trim().ToLowerInvariant())
        {
            case "off":
            case "none":
            case "0":
                return SeasonMode.Off;
            case "snow":
                return SeasonMode.Snow;
            case "newyear":
            case "new-year":
            case "ny":
                return SeasonMode.NewYear;
            default:
                if (!IsSnowSeason(now)) return SeasonMode.Off;
                return IsNewYearWeek(now) ? SeasonMode.NewYear : SeasonMode.Snow;
        }
    }

    public static string Describe(SeasonMode mode) => mode switch
    {
        SeasonMode.Snow => "снег",
        SeasonMode.NewYear => "снег и гирлянды",
        _ => "выключено",
    };
}
