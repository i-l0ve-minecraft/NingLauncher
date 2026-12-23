using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace NingLauncher.Helpers;

/// <summary>Interruptible toast transitions. A replacement notice cancels an in-flight dismissal.</summary>
public static class NoticeMotion
{
    private static readonly DependencyProperty StateProperty = DependencyProperty.RegisterAttached(
        "State", typeof(State), typeof(NoticeMotion));
    private static State For(FrameworkElement element)
    {
        if (element.GetValue(StateProperty) is State state) return state;
        state = new State(element);
        element.SetValue(StateProperty, state);
        return state;
    }
    public static void Show(FrameworkElement element) => For(element).Show();
    public static void Hide(FrameworkElement element) => For(element).Hide();

    private sealed class State
    {
        private readonly FrameworkElement _element;
        private readonly TranslateTransform _shift = new();
        private int _generation;
        private bool _hidden = true, _watching;
        public State(FrameworkElement element)
        {
            _element = element;
            element.RenderTransform = _shift;
            element.Loaded += Loaded;
            element.Unloaded += Unloaded;
            if (element.IsLoaded) Loaded(element, new RoutedEventArgs());
        }
        private void Loaded(object sender, RoutedEventArgs e)
        {
            if (_watching) return;
            _watching = true;
            SystemParameters.StaticPropertyChanged += SettingsChanged;
        }
        private void Unloaded(object sender, RoutedEventArgs e)
        {
            if (_watching) SystemParameters.StaticPropertyChanged -= SettingsChanged;
            _watching = false;
            Finish();
        }
        private void SettingsChanged(object? sender, PropertyChangedEventArgs e) => _element.Dispatcher.InvokeAsync(() =>
        {
            if (!Motion.Enabled) Finish();
        });
        public void Show()
        {
            if (!_hidden && _element.Visibility == Visibility.Visible) return;
            bool collapsed = _element.Visibility != Visibility.Visible;
            _hidden = false;
            Animate(collapsed ? 0 : _element.Opacity, collapsed ? 28 : _shift.Y, 1, 0);
        }
        public void Hide()
        {
            if (_hidden) return;
            _hidden = true;
            Animate(_element.Opacity, _shift.Y, 0, 28);
        }
        private void Animate(double opacity, double y, double targetOpacity, double targetY)
        {
            int token = ++_generation;
            _element.BeginAnimation(UIElement.OpacityProperty, null);
            _shift.BeginAnimation(TranslateTransform.YProperty, null);
            if (!Motion.Enabled || !_element.IsLoaded) { Finish(); return; }
            _element.Visibility = Visibility.Visible;
            _element.Opacity = targetOpacity;
            _shift.Y = targetY;
            var duration = TimeSpan.FromMilliseconds(_hidden ? 180 : 240);
            var ease = new CubicEase { EasingMode = _hidden ? EasingMode.EaseIn : EasingMode.EaseOut };
            var fade = new DoubleAnimation(opacity, targetOpacity, duration) { EasingFunction = ease, FillBehavior = FillBehavior.Stop };
            fade.Completed += (_, _) => { if (token == _generation) Finish(); };
            _element.BeginAnimation(UIElement.OpacityProperty, fade, HandoffBehavior.SnapshotAndReplace);
            _shift.BeginAnimation(TranslateTransform.YProperty,
                new DoubleAnimation(y, targetY, duration) { EasingFunction = ease, FillBehavior = FillBehavior.Stop }, HandoffBehavior.SnapshotAndReplace);
        }
        private void Finish()
        {
            ++_generation;
            _element.BeginAnimation(UIElement.OpacityProperty, null);
            _shift.BeginAnimation(TranslateTransform.YProperty, null);
            _element.Opacity = 1;
            _shift.Y = 0;
            _element.Visibility = _hidden ? Visibility.Collapsed : Visibility.Visible;
        }
    }
}
