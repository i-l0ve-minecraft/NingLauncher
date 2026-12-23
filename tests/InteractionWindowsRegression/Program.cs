using System.Windows.Data;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Threading;
using NingLauncher.Controls;
using NingLauncher.Helpers;

internal static class Program
{
    private static int _passed;
    [STAThread]
    private static int Main()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var root = new StackPanel();
        var window = new Window { Title = "Offline interaction checks", Width = 700, Height = 750, Content = root };
        try
        {
            window.Show(); window.Activate(); Pump(100);
            root.DataContext = new { Label = "Projected interactive content" };
            var button = new Button();
            button.SetBinding(ContentControl.ContentProperty, new Binding("Label"));
            var card = new PerspectiveCard { Width = 220, Height = 160, Content = button };
            root.Children.Add(card); Pump(80);
            Check("perspective card has measured content", Math.Abs(button.ActualWidth - 220) < 1 && Math.Abs(button.ActualHeight - 160) < 1);
            Check("data context crosses the projected surface", Equals(button.Content, "Projected interactive content"));
            Check("real viewport instead of skew", card.Child is Viewport3D viewport && viewport.Camera is PerspectiveCamera);
            var projected = ((Viewport3D)card.Child).Children.OfType<Viewport2DVisual3D>().Single();
            Check("interactive surface is rendered", projected.Visual is Border surface && surface.Child == button && surface.IsVisible);
            Check("stationary hit area exists", VisualTreeHelper.HitTest(card, new Point(1, 1)) != null);
            card.Width = 320; Pump(60);
            Check("projection reflows with size", Math.Abs(button.ActualWidth - 320) < 1);
            UiSettings.Enable3D = false; Pump(30);
            Check("disabled tilt is flat and idle", card.Pitch == 0 && card.Yaw == 0 && !card.IsRunning);
            UiSettings.Enable3D = true;
            root.Children.Remove(card); Pump(40);
            Check("unloaded tilt is idle", !card.IsRunning);
            root.Children.Add(card); Pump(40);
            Check("card reload retains content", ReferenceEquals(card.Content, button));

            var hit = new Grid { Background = Brushes.Transparent, Width = 250, Height = 80 };
            var face = new Border { Background = Brushes.SlateBlue };
            hit.Children.Add(face); HoverLift.SetEnabled(hit, true); root.Children.Add(hit); Pump(50);
            Check("only painted face owns hover transform", face.RenderTransform is TranslateTransform && hit.RenderTransform.Value.IsIdentity);
            root.Children.Remove(hit); Pump(30);
            Check("unload clears hover clocks", face.RenderTransform is TranslateTransform t && !t.HasAnimatedProperties && t.Y == 0);

            var text = new TextBlock { Text = "Wheel target", Height = 1400 };
            var scroll = new ScrollViewer { Height = 150, Content = text, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, CanContentScroll = false };
            SmoothScroll.SetEnabled(scroll, true); root.Children.Add(scroll); Pump(60);
            Check("test scroll has overflow", scroll.ScrollableHeight > 1000);
            if (Motion.Enabled && SystemParameters.WheelScrollLines != 0)
            {
                text.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, -120) { RoutedEvent = UIElement.PreviewMouseWheelEvent });
                Pump(270);
                Check("wheel advances offset", scroll.VerticalOffset > 0);
                Check("wheel animation settles", !scroll.HasAnimatedProperties);
                for (int i = 0; i < 10; i++) text.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, -120) { RoutedEvent = UIElement.PreviewMouseWheelEvent });
                Pump(270);
                Check("rapid wheel stays within bounds", scroll.VerticalOffset > 0 && scroll.VerticalOffset <= scroll.ScrollableHeight);
            }
            else Console.WriteLine("SKIP animated wheel: Windows motion/wheel preference disables it.");
            root.Children.Remove(scroll); Pump(30);
            Check("scroll has no clocks after unload", !scroll.HasAnimatedProperties);

            var toast = new Border { Width = 300, Height = 65, Background = Brushes.Gray, Visibility = Visibility.Collapsed };
            root.Children.Add(toast); Pump(30);
            NoticeMotion.Show(toast); Pump(320);
            Check("toast enters and settles", toast.Visibility == Visibility.Visible && toast.Opacity == 1 && !toast.HasAnimatedProperties);
            NoticeMotion.Hide(toast); Pump(60); NoticeMotion.Show(toast); Pump(320);
            Check("replacement cancels pending dismissal", toast.Visibility == Visibility.Visible && toast.Opacity == 1);
            NoticeMotion.Hide(toast); Pump(260);
            Check("toast exits and collapses", toast.Visibility == Visibility.Collapsed && !toast.HasAnimatedProperties);
            NoticeMotion.Show(toast); root.Children.Remove(toast); Pump(30);
            Check("unloaded toast has no clocks", !toast.HasAnimatedProperties);
            Console.WriteLine($"{_passed}/{_passed} offline WPF checks passed.");
            return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
        finally { window.Close(); app.Shutdown(); }
    }
    private static void Check(string name, bool value) { if (!value) throw new Exception(name); _passed++; Console.WriteLine("PASS " + name); }
    private static void Pump(int milliseconds)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(milliseconds) };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start(); Dispatcher.PushFrame(frame);
    }
}
