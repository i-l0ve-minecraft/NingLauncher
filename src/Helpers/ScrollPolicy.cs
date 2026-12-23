namespace NingLauncher.Helpers;

internal static class ScrollPolicy
{
    public static double Target(double currentTarget, int delta, int lines, double viewport, double extent)
    {
        double step = lines < 0 ? viewport : lines * 16d;
        return Math.Clamp(currentTarget - delta / 120d * step, 0, Math.Max(0, extent));
    }
    public static bool CanMove(int delta, double offset, double extent) =>
        delta > 0 ? offset > .5 : delta < 0 && offset < extent - .5;
}
