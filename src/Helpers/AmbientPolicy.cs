using NingLauncher.Services;

namespace NingLauncher.Helpers;

/// <summary>Pure decisions shared by the hero, wallpaper and seasonal decoration.</summary>
public static class AmbientPolicy
{
    public static bool MotionAllowed(bool systemAnimation, bool highContrast) => systemAnimation && !highContrast;
    public static bool CanRun(bool loaded, bool visible, bool active, bool minimized, bool motionAllowed) =>
        loaded && visible && active && !minimized && motionAllowed;

    public static (string Particles, SeasonMode Season) Resolve(string? ambient, bool particlesEnabled,
        string? seasonSetting, DateTime date)
    {
        string mode = Normalize(ambient);
        string season = (seasonSetting ?? "auto").Trim().ToLowerInvariant();
        bool forcedWinter = season is "snow" or "newyear" or "new-year" or "ny";
        var winter = SeasonalTheme.Resolve(season, date);
        if (forcedWinter) return ("none", winter);
        // Auto winter is a fallback, never snow over sakura, underwater bubbles, etc.
        if (particlesEnabled && mode != "none") return (mode, SeasonMode.Off);
        return ("none", winter);
    }

    public static string Normalize(string? mode) => mode?.Trim().ToLowerInvariant() switch
    {
        "petals" => "petals", "leaves" => "leaves", "fireflies" => "fireflies",
        "embers" => "embers", "bubbles" => "bubbles", "sparkles" => "sparkles", "snow" => "snow",
        _ => "none",
    };
    public static int Count(string mode, int budget) => Math.Clamp(budget, 0, mode switch
    {
        "petals" => 30, "leaves" => 22, "fireflies" => 22, "embers" => 28,
        "bubbles" => 22, "sparkles" => 20, "snow" => 36, _ => 0,
    });
    // Prevent leaps after a stalled dispatcher or a suspended window.
    public static double Delta(double seconds) => double.IsFinite(seconds) ? Math.Clamp(seconds, 0, .08) : 0;
    public static double DriftX(double seconds) => Math.Sin(seconds * Math.PI / 36) * .012;
    public static double DriftY(double seconds) => Math.Sin(seconds * Math.PI / 49) * .009;
}
