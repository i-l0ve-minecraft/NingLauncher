namespace NingLauncher.Helpers;

internal static class TiltPolicy
{
    public static (double Pitch, double Yaw) Angles(double x, double y, double width, double height)
    {
        if (width <= 0 || height <= 0) return (0, 0);
        double px = Math.Clamp(x / width * 2 - 1, -1, 1);
        double py = Math.Clamp(y / height * 2 - 1, -1, 1);
        return (-py * 8, px * 8);
    }
    public static double Approach(double current, double target, double seconds) =>
        current + (target - current) * (1 - Math.Exp(-Math.Clamp(seconds, 0, .05) / .075));
}
