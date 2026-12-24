using System.Text.Json;
using NingLauncher;
using NingLauncher.Helpers;
using NingLauncher.Services;

int passed = 0;
void Check(string name, bool value) { if (!value) throw new Exception(name); Console.WriteLine("PASS " + name); passed++; }
var winter = new DateTime(2026, 12, 27);
var summer = new DateTime(2026, 7, 1);
foreach (string mode in new[] { "petals", "leaves", "fireflies", "embers", "bubbles", "sparkles", "snow" })
{
    Check(mode + " wins over automatic winter", AmbientPolicy.Resolve(mode, true, "auto", winter) == (mode, SeasonMode.Off));
    Check(mode + " runs in summer", AmbientPolicy.Resolve(mode, true, "auto", summer) == (mode, SeasonMode.Off));
    Check(mode + " count is bounded", AmbientPolicy.Count(mode, 100000) is > 0 and <= 36 && AmbientPolicy.Count(mode, -10) == 0);
}
Check("forced winter replaces theme", AmbientPolicy.Resolve("petals", true, "snow", summer) == ("none", SeasonMode.Snow));
Check("forced garland replaces theme", AmbientPolicy.Resolve("bubbles", true, "newyear", summer) == ("none", SeasonMode.NewYear));
Check("winter aliases", AmbientPolicy.Resolve("embers", true, " NY ", summer) == ("none", SeasonMode.NewYear));
Check("disabled theme allows automatic winter", AmbientPolicy.Resolve("petals", false, "auto", winter) == ("none", SeasonMode.NewYear));
Check("off disables winter not theme", AmbientPolicy.Resolve("petals", true, "off", winter) == ("petals", SeasonMode.Off));
Check("both effects off", AmbientPolicy.Resolve("petals", false, "off", winter) == ("none", SeasonMode.Off));
Check("unknown ambient safe", AmbientPolicy.Resolve("not-a-mode", true, "off", winter) == ("none", SeasonMode.Off) && AmbientPolicy.Count("none", 100) == 0);
Check("unknown season keeps theme priority", AmbientPolicy.Resolve("petals", true, "legacy", winter) == ("petals", SeasonMode.Off));
Check("normalization", AmbientPolicy.Normalize(" PeTals ") == "petals" && AmbientPolicy.Normalize(null) == "none");
Check("quiet summer fallback", AmbientPolicy.Resolve(null, true, null, summer) == ("none", SeasonMode.Off));
Check("season starts November 15", AmbientPolicy.Resolve(null, true, "auto", new DateTime(2026,11,14)).Season == SeasonMode.Off && AmbientPolicy.Resolve(null, true, "auto", new DateTime(2026,11,15)).Season == SeasonMode.Snow);
Check("motion allowed", AmbientPolicy.MotionAllowed(true, false));
Check("reduced motion", !AmbientPolicy.MotionAllowed(false, false));
Check("high contrast", !AmbientPolicy.MotionAllowed(true, true));
Check("active visible clock", AmbientPolicy.CanRun(true,true,true,false,true));
Check("unloaded clock stops", !AmbientPolicy.CanRun(false,true,true,false,true));
Check("hidden clock stops", !AmbientPolicy.CanRun(true,false,true,false,true));
Check("inactive clock stops", !AmbientPolicy.CanRun(true,true,false,false,true));
Check("minimized clock stops", !AmbientPolicy.CanRun(true,true,true,true,true));
Check("accessibility stops clock", !AmbientPolicy.CanRun(true,true,true,false,false));
Check("delta clamp", AmbientPolicy.Delta(4) == .08 && AmbientPolicy.Delta(.033) == .033 && AmbientPolicy.Delta(-1) == 0);
Check("invalid delta", AmbientPolicy.Delta(double.NaN) == 0 && AmbientPolicy.Delta(double.PositiveInfinity) == 0);
Check("centered start", AmbientPolicy.DriftX(0) == 0 && AmbientPolicy.DriftY(0) == 0);
bool bounded=true, smooth=true;
for (int i=0;i<100000;i++)
{
    double t=i*.033;
    bounded &= Math.Abs(AmbientPolicy.DriftX(t)) <= .012 && Math.Abs(AmbientPolicy.DriftY(t)) <= .009;
    smooth &= Math.Abs(AmbientPolicy.DriftX(t+.033)-AmbientPolicy.DriftX(t)) < .00004;
}
Check("overscan covers pan for 55 minutes", bounded);
Check("no loop jump", smooth);
// Real production config, empty accounts/session: no account store or network is accessed.
var old = JsonSerializer.Deserialize<Config>("{\"Theme\":\"Sakura\"}")!;
Check("old config gets defaults", old.AnimateWallpaper && old.ThemeParticles && old.Theme == "Sakura");
string temp=Path.Combine(Path.GetTempPath(),"ning-ambient-tests-"+Guid.NewGuid().ToString("N"));
Environment.SetEnvironmentVariable("NINGLAUNCHER_HOME",temp);
try
{
    foreach (bool motion in new[] {false,true}) foreach (bool particles in new[] {false,true})
    {
        var cfg = new Config { AnimateWallpaper=motion, ThemeParticles=particles, Theme="Sakura" };
        cfg.Save();
        var loaded=Config.Load();
        Check($"config roundtrip {motion}/{particles}", loaded.AnimateWallpaper==motion && loaded.ThemeParticles==particles && loaded.Theme=="Sakura");
    }
}
finally { await ConfigBackupService.WaitForIdleAsync(); if (Directory.Exists(temp)) Directory.Delete(temp,true); }
Console.WriteLine($"{passed}/{passed} ambient policy/config checks passed; no WPF runtime exercised.");
