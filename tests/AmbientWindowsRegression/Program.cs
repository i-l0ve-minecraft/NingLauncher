using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using NingLauncher.Controls;
using NingLauncher.Helpers;
using NingLauncher.Views;

// Standalone/offline: deliberately no App, MainWindow, configuration or services with I/O.
internal static class Program
{
    private static int _passed;
    [STAThread] private static int Main()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var wallpaper = new AnimatedWallpaper { Source = new DrawingImage(new GeometryDrawing(Brushes.SteelBlue, null, new RectangleGeometry(new Rect(0,0,800,400)))), ParticleMode="petals" };
        var window = new Window { Title="Ning offline ambient checks", Width=800, Height=500, Content=wallpaper };
        try
        {
            window.Show(); window.Activate(); Pump(150);
            bool allowed = AmbientClock.MotionAllowed;
            Check("Window is active for lifecycle checks", window.IsActive);
            Check("Wallpaper clock respects OS policy", wallpaper.IsMotionRunning == allowed);
            Check("Particles respect OS policy", wallpaper.AreParticlesRunning == allowed);
            double x = wallpaper.PanX; Pump(160);
            Check("Wallpaper pans only when allowed", allowed ? wallpaper.PanX != x : wallpaper.PanX == 0);
            wallpaper.Animate = false; Pump(60);
            Check("Motion toggle stops and centers wallpaper", !wallpaper.IsMotionRunning && wallpaper.PanX==0);
            Check("Motion toggle leaves particles independent", wallpaper.AreParticlesRunning == allowed);
            wallpaper.ParticleMode="none"; wallpaper.Animate=true; Pump(60);
            Check("Particle toggle independent", !wallpaper.AreParticlesRunning && wallpaper.IsMotionRunning==allowed);
            wallpaper.ParticleMode="petals";
            wallpaper.Visibility=Visibility.Collapsed; Pump(60);
            Check("Hidden stops both clocks", !wallpaper.IsMotionRunning && !wallpaper.AreParticlesRunning);
            wallpaper.Visibility=Visibility.Visible; Pump(80);
            Check("Showing resumes", wallpaper.IsMotionRunning==allowed && wallpaper.AreParticlesRunning==allowed);
            wallpaper.IsEnabled=false; Pump(50);
            Check("Modal-disabled ancestor pauses", !wallpaper.IsMotionRunning && !wallpaper.AreParticlesRunning);
            wallpaper.IsEnabled=true;
            window.WindowState=WindowState.Minimized; Pump(80);
            Check("Minimized stops", !wallpaper.IsMotionRunning && !wallpaper.AreParticlesRunning);
            window.WindowState=WindowState.Normal; window.Activate(); Pump(100);
            var other = new Window { Title="Activation check", Width=200, Height=100, Owner=window };
            other.Show(); other.Activate(); Pump(100);
            Check("Inactive stops", !wallpaper.IsMotionRunning && !wallpaper.AreParticlesRunning);
            other.Close(); window.Activate(); Pump(100);
            Check("Reactivation resumes", wallpaper.IsMotionRunning==allowed && wallpaper.AreParticlesRunning==allowed);
            window.Content=null; Pump(60);
            Check("Unloaded stops both clocks", !wallpaper.IsMotionRunning && !wallpaper.AreParticlesRunning);
            window.Content=wallpaper; Pump(100);
            Check("Reload resumes", wallpaper.IsMotionRunning==allowed && wallpaper.AreParticlesRunning==allowed);
            wallpaper.Source=null; Pump(50);
            Check("Absent artwork has no pan clock", !wallpaper.IsMotionRunning);
            var particles = new HeroParticles { Budget=1000 };
            window.Content=particles; Pump(60);
            foreach (string mode in new[] { "petals", "leaves", "fireflies", "embers", "bubbles", "sparkles", "snow" })
            {
                particles.Mode=mode; Pump(80);
                Check(mode+" is bounded", particles.ParticleCount is > 0 and <= 36);
                Check(mode+" honors OS policy", particles.IsRunning==allowed);
            }
            for (int i=0;i<60;i++) particles.Mode=i%2==0?"petals":"bubbles";
            Pump(80);
            Check("Rapid switching replaces the old field", particles.ParticleCount is > 0 and <=22);
            particles.Mode="invalid"; Pump(50);
            Check("Unknown mode is empty and idle", particles.ParticleCount==0 && !particles.IsRunning);
            particles.Mode="petals"; particles.Budget=0; Pump(50);
            Check("Zero budget is idle", particles.ParticleCount==0 && !particles.IsRunning);
            window.Close(); Pump(60);
            Check("Window close stops clocks", !particles.IsRunning && !wallpaper.IsMotionRunning && !wallpaper.AreParticlesRunning);
            Console.WriteLine($"{_passed}/{_passed} offline WPF ambient checks passed.");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        finally { app.Shutdown(); }
    }
    private static void Check(string name, bool condition)
    { if (!condition) throw new Exception("FAIL "+name); _passed++; Console.WriteLine("PASS "+name); }
    private static void Pump(int milliseconds)
    {
        var frame=new DispatcherFrame(); var timer=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(milliseconds) };
        timer.Tick+=(_,_)=>{timer.Stop();frame.Continue=false;}; timer.Start(); Dispatcher.PushFrame(frame);
    }
}
