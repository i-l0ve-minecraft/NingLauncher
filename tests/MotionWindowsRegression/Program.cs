using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using NingLauncher.Controls;
using NingLauncher.Helpers;

// Standalone offline harness: does not reference App, MainWindow, configuration, authentication or APIs.
internal static class Program
{
    private static int _passed;
    [STAThread]
    private static int Main()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var panel = new StackPanel();
        var window = new Window { Title = "NingLauncher offline motion checks", Width = 640, Height = 480,
            ShowInTaskbar = false, Content = panel };
        try
        {
            window.Show();
            Pump(30);
            var host = new TransitionHost { Template = HostTemplate(), Height = 150, Content = new TextBlock { Text = "Page A" } };
            panel.Children.Add(host);
            Pump(40);
            var surface = (Border)host.Template.FindName("PART_Surface", host);
            Pump(500);
            Check("Entrance settles with no effect or transform", Clean(surface));

            object latest = new TextBlock { Text = "Latest page" };
            for (int i = 0; i < 30; i++) host.Content = new TextBlock { Text = $"Page {i}" };
            host.Content = latest;
            Check("Rapid navigation assigns the latest content immediately", ReferenceEquals(host.Content, latest));
            Pump(500);
            Check("Rapid navigation leaves no animation", Clean(surface) && ReferenceEquals(host.Content, latest));

            host.Content = new TextBlock { Text = "Hidden mid-transition" };
            host.Visibility = Visibility.Collapsed;
            Check("Hiding cancels the transition", Clean(surface));
            host.Visibility = Visibility.Visible;
            Pump(500);
            Check("Showing again settles normally", Clean(surface));

            host.Content = new TextBlock { Text = "Re-template" };
            host.Template = HostTemplate();
            host.ApplyTemplate();
            Pump(500);
            Check("Replacing a template releases the old surface", Clean(surface));
            surface = (Border)host.Template.FindName("PART_Surface", host);
            Check("Replacement template settles", Clean(surface));

            var rotation = new RotateTransform(2);
            var shadow = new DropShadowEffect();
            var decorated = new Border { Width = 80, Height = 30, RenderTransform = rotation, Effect = shadow };
            Motion.SetEntrance(decorated, EntranceKind.Card);
            panel.Children.Add(decorated);
            Pump(40);
            Motion.Replay(decorated);
            Motion.SetEntrance(decorated, EntranceKind.None);
            Check("Existing transforms and effects remain untouched", ReferenceEquals(decorated.RenderTransform, rotation) && ReferenceEquals(decorated.Effect, shadow));

            var card = new Border { Width = 80, Height = 30, Background = Brushes.Gray };
            Motion.SetStaggerIndex(card, 12);
            Motion.SetEntrance(card, EntranceKind.Card);
            panel.Children.Add(card);
            Pump(40);
            Check("Cards beyond the first twelve remain immediately visible", Clean(card));
            Motion.SetStaggerIndex(card, 6);
            Motion.Replay(card);
            panel.Children.Remove(card);
            Pump(40);
            Check("Unloading a delayed card resets it", Clean(card));
            panel.Children.Add(card);
            Pump(500);
            Check("Reusing an unloaded card works", Clean(card));

            var originalShift = new TranslateTransform(3, 0);
            var button = new Button { Content = "Feedback", Width = 160, Height = 36, RenderTransform = originalShift,
                Template = ButtonTemplate() };
            panel.Children.Add(button);
            Pump(40);
            var buttonSurface = (Border)button.Template.FindName("FeedbackSurface", button);
            Check("Feedback belongs to the template, not the button", buttonSurface.RenderTransform is ScaleTransform && ReferenceEquals(button.RenderTransform, originalShift));
            Motion.SetFeedback(buttonSurface, false);
            Check("Disabling feedback releases its transform", buttonSurface.ReadLocalValue(UIElement.RenderTransformProperty) == DependencyProperty.UnsetValue && ReferenceEquals(button.RenderTransform, originalShift));
            Motion.SetFeedback(buttonSurface, true);
            panel.Children.Remove(button);
            Pump(40);
            Check("Unloading feedback releases its transform", buttonSurface.ReadLocalValue(UIElement.RenderTransformProperty) == DependencyProperty.UnsetValue);

            var backdrop = new Border { Width = 200, Height = 50, Background = Brushes.SteelBlue };
            panel.Children.Add(backdrop);
            Pump(30);
            Motion.SetModalBackdrop(backdrop, true);
            Pump(200);
            Check("Backdrop honors accessibility and rendering tier", Motion.Enabled && (RenderCapability.Tier >> 16) >= 2 ? backdrop.Effect is BlurEffect : backdrop.Effect == null);
            var openEffect = backdrop.Effect;
            Motion.SetModalBackdrop(backdrop, true);
            Check("Replacing a dialog keeps its backdrop", ReferenceEquals(backdrop.Effect, openEffect));
            Motion.SetModalBackdrop(backdrop, false);
            Check("Closing removes backdrop blur immediately", backdrop.Effect == null);
            Motion.SetModalBackdrop(backdrop, true);
            panel.Children.Remove(backdrop);
            Pump(30);
            Check("Unloading removes backdrop blur", backdrop.Effect == null);

            Console.WriteLine($"{_passed}/{_passed} offline WPF checks passed.");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        finally { window.Close(); app.Shutdown(); }
    }

    private static bool Clean(FrameworkElement element) => element.Opacity == 1 && element.Effect == null &&
        element.ReadLocalValue(UIElement.RenderTransformProperty) == DependencyProperty.UnsetValue;
    private static void Check(string name, bool result)
    {
        if (!result) throw new Exception(name);
        ++_passed;
        Console.WriteLine($"PASS {name}");
    }
    private static void Pump(int milliseconds)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(milliseconds) };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }
    private static ControlTemplate HostTemplate()
    {
        var root = new FrameworkElementFactory(typeof(Border), "PART_Surface");
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(ContentPresenter.ContentSourceProperty, "Content");
        root.AppendChild(presenter);
        return new ControlTemplate(typeof(TransitionHost)) { VisualTree = root };
    }
    private static ControlTemplate ButtonTemplate()
    {
        var root = new FrameworkElementFactory(typeof(Border), "FeedbackSurface");
        root.SetValue(Motion.FeedbackProperty, true);
        root.SetValue(Border.BackgroundProperty, Brushes.Gray);
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(ContentPresenter.ContentSourceProperty, "Content");
        root.AppendChild(presenter);
        return new ControlTemplate(typeof(Button)) { VisualTree = root };
    }
}
