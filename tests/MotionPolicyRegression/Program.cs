using NingLauncher.Helpers;

int passed = 0;
void Check(string name, bool condition)
{
    if (!condition) throw new Exception(name);
    Console.WriteLine($"PASS {name}");
    ++passed;
}
Check("Normal Windows motion setting", MotionPolicy.Enabled(true, false));
Check("Reduced motion", !MotionPolicy.Enabled(false, false));
Check("High contrast", !MotionPolicy.Enabled(true, true));
Check("Both accessibility settings", !MotionPolicy.Enabled(false, true));
Check("First item has no delay", MotionPolicy.Stagger(0) == 0);
Check("Adjacent items have short stagger", MotionPolicy.Stagger(1) == 20 && MotionPolicy.Stagger(2) == 40);
Check("Stagger is bounded", MotionPolicy.Stagger(int.MaxValue) == 120);
Check("Negative index cannot delay", MotionPolicy.Stagger(int.MinValue) == 0);
Check("Only first twelve cards animate", MotionPolicy.AnimateItem(0) && MotionPolicy.AnimateItem(11) &&
    !MotionPolicy.AnimateItem(12) && !MotionPolicy.AnimateItem(-1) && !MotionPolicy.AnimateItem(int.MaxValue));
Check("No blur under reduced motion", !MotionPolicy.CanBlur(false, 2, 1280, 780));
Check("No blur for software rendering or tier 1", !MotionPolicy.CanBlur(true, 0, 1280, 780) && !MotionPolicy.CanBlur(true, 1, 1280, 780));
Check("Full HD fits the pixel budget", MotionPolicy.CanBlur(true, 2, 1920, 1080));
Check("Pixel budget boundary", MotionPolicy.CanBlur(true, 2, 2500, 1000) && !MotionPolicy.CanBlur(true, 2, 2501, 1000));
Check("No full-window blur at 4K", !MotionPolicy.CanBlur(true, 2, 3840, 2160));
Check("DPI / zoom dimensions count as physical pixels", !MotionPolicy.CanBlur(true, 2, 1920 * 1.5, 1080 * 1.5));
Check("Empty, negative and non-finite sizes never blur", new[] { 0d, -1d, double.NaN, double.PositiveInfinity, double.NegativeInfinity }
    .All(size => !MotionPolicy.CanBlur(true, 2, size, 100) && !MotionPolicy.CanBlur(true, 2, 100, size)));
Check("Dimension multiplication overflow never blurs", !MotionPolicy.CanBlur(true, 2, double.MaxValue, double.MaxValue));
Check("Entrances are short", new[] { MotionPolicy.PageMs, MotionPolicy.CardMs, MotionPolicy.DialogMs, MotionPolicy.NoticeMs }
    .All(duration => duration > 0 && duration <= 280));
Check("Even the last stagger finishes within 400ms", MotionPolicy.CardMs + MotionPolicy.Stagger(11) <= 400);
Check("Button feedback is short", MotionPolicy.FeedbackMs > 0 && MotionPolicy.FeedbackMs <= 120);
Console.WriteLine($"{passed}/{passed} motion policy checks passed. No WPF runtime or network used.");
