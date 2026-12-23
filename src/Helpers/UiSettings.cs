namespace NingLauncher.Helpers;

/// <summary>
/// Быстрый доступ к визуальным настройкам из контролов, которые не получают Config.
/// Значения выставляются при старте и при каждом сохранении настроек.
/// </summary>
public static class UiSettings
{
    /// <summary>3D-наклон карточек при наведении.</summary>
    private static bool _enable3D = true;
    public static event System.Action? Changed;
    public static bool Enable3D
    {
        get => _enable3D;
        set { if (_enable3D == value) return; _enable3D = value; Changed?.Invoke(); }
    }

    /// <summary>Свечение (glow) косметики и карточек.</summary>
    public static bool EnableGlow { get; set; } = true;
}
