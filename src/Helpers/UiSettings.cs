namespace NingLauncher.Helpers;

/// <summary>
/// Быстрый доступ к визуальным настройкам из контролов, которые не получают Config.
/// Значения выставляются при старте и при каждом сохранении настроек.
/// </summary>
public static class UiSettings
{
    /// <summary>3D-наклон карточек при наведении.</summary>
    public static bool Enable3D { get; set; } = true;

    /// <summary>Свечение (glow) косметики и карточек.</summary>
    public static bool EnableGlow { get; set; } = true;
}
