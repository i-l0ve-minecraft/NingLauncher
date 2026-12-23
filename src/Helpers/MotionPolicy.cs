namespace NingLauncher.Helpers;

// Pure policy: usable in regression tests without WPF or application startup.
internal static class MotionPolicy
{
    public const int PageMs = 240;
    public const int CardMs = 280;
    public const int DialogMs = 220;
    public const int NoticeMs = 180;
    public const int FeedbackMs = 120;
    public const int MaxAnimatedItems = 12;

    public static bool Enabled(bool clientAnimations, bool highContrast) => clientAnimations && !highContrast;
    public static int Stagger(int index) => Math.Clamp(index, 0, 6) * 20;
    public static bool AnimateItem(int index) => index >= 0 && index < MaxAnimatedItems;

    public static bool CanBlur(bool enabled, int tier, double pixelWidth, double pixelHeight) =>
        enabled && tier >= 2 && double.IsFinite(pixelWidth) && double.IsFinite(pixelHeight) &&
        pixelWidth > 0 && pixelHeight > 0 && pixelWidth * pixelHeight <= 2_500_000;
}
