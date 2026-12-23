using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Media3D;

namespace NingLauncher.Helpers;

/// <summary>Pixel wheel scrolling without changing templates, keyboard behavior or virtualization.</summary>
public static class SmoothScroll
{
    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
        "Enabled", typeof(bool), typeof(SmoothScroll), new PropertyMetadata(false, Changed));
    public static void SetEnabled(DependencyObject d, bool value) => d.SetValue(EnabledProperty, value);
    public static bool GetEnabled(DependencyObject d) => (bool)d.GetValue(EnabledProperty);
    private static readonly DependencyProperty StateProperty = DependencyProperty.RegisterAttached("State", typeof(State), typeof(SmoothScroll));
    private static readonly DependencyProperty OffsetProperty = DependencyProperty.RegisterAttached("Offset", typeof(double), typeof(SmoothScroll),
        new PropertyMetadata(0d, (d, e) => ((ScrollViewer)d).ScrollToVerticalOffset((double)e.NewValue)));
    private static void Changed(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ScrollViewer scroll) return;
        if (scroll.GetValue(StateProperty) is State old) old.Detach();
        scroll.ClearValue(StateProperty);
        if ((bool)e.NewValue) scroll.SetValue(StateProperty, new State(scroll));
    }
    private static DependencyObject? Parent(DependencyObject d) => d is Visual or Visual3D
        ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
    private static ScrollViewer? Receiver(DependencyObject? source, int delta)
    {
        // Scan the whole ancestry before selecting a viewer: a TextBox's internal
        // ScrollViewer appears before the TextBox itself in the visual tree.
        for (var node = source; node != null; node = Parent(node))
            if (node is ComboBox or System.Windows.Controls.Primitives.RangeBase or
                System.Windows.Controls.Primitives.TextBoxBase) return null;
        for (var node = source; node != null; node = Parent(node))
            if (node is ScrollViewer s && s.VerticalScrollBarVisibility != ScrollBarVisibility.Disabled &&
                ScrollPolicy.CanMove(delta, s.VerticalOffset, s.ScrollableHeight)) return s;
        return null;
    }
    private sealed class State
    {
        private readonly ScrollViewer _scroll;
        private double _target;
        private bool _running, _watching;
        private int _generation;
        public State(ScrollViewer scroll)
        {
            _scroll = scroll;
            scroll.PreviewMouseWheel += Wheel;
            scroll.PreviewMouseDown += MouseDown;
            scroll.PreviewKeyDown += KeyDown;
            scroll.ScrollChanged += ScrollChanged;
            scroll.Loaded += Loaded; scroll.Unloaded += Unloaded;
            if (scroll.IsLoaded) Loaded(scroll, new RoutedEventArgs());
        }
        private void Loaded(object sender, RoutedEventArgs e)
        {
            if (_watching) return;
            _watching = true;
            SystemParameters.StaticPropertyChanged += SettingsChanged;
        }
        private void Unloaded(object sender, RoutedEventArgs e)
        {
            Stop();
            if (_watching) SystemParameters.StaticPropertyChanged -= SettingsChanged;
            _watching = false;
        }
        private void SettingsChanged(object? sender, PropertyChangedEventArgs e) => _scroll.Dispatcher.InvokeAsync(() => { if (!Motion.Enabled) Stop(); });
        private void Wheel(object sender, MouseWheelEventArgs e)
        {
            if (e.Handled || Keyboard.Modifiers != ModifierKeys.None || !Motion.Enabled ||
                Receiver(e.OriginalSource as DependencyObject, e.Delta) != _scroll) return;
            // Logical (item-based) scrolling is kept native; no disabling virtualization.
            if (_scroll.CanContentScroll) return;
            double from = _scroll.VerticalOffset;
            _target = ScrollPolicy.Target(_running ? _target : from, e.Delta,
                SystemParameters.WheelScrollLines, _scroll.ViewportHeight, _scroll.ScrollableHeight);
            int token = ++_generation;
            _scroll.BeginAnimation(OffsetProperty, null);
            _scroll.SetValue(OffsetProperty, _target);
            var animation = new DoubleAnimation(from, _target, TimeSpan.FromMilliseconds(180))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop
            };
            animation.Completed += (_, _) =>
            {
                if (token != _generation) return;
                _running = false;
                _scroll.BeginAnimation(OffsetProperty, null);
            };
            _running = true;
            _scroll.BeginAnimation(OffsetProperty, animation, HandoffBehavior.SnapshotAndReplace);
            e.Handled = true;
        }
        private void Stop()
        {
            if (!_running) return;
            ++_generation; _running = false;
            double offset = _scroll.VerticalOffset;
            _scroll.BeginAnimation(OffsetProperty, null);
            _scroll.SetValue(OffsetProperty, offset);
            _target = offset;
        }
        private void MouseDown(object sender, MouseButtonEventArgs e) => Stop();
        private void KeyDown(object sender, KeyEventArgs e) => Stop();
        private void ScrollChanged(object sender, ScrollChangedEventArgs e)
        {
            if (e.OriginalSource == _scroll && (e.ExtentHeightChange != 0 || e.ViewportHeightChange != 0)) Stop();
        }
        public void Detach()
        {
            Unloaded(_scroll, new RoutedEventArgs());
            _scroll.PreviewMouseWheel -= Wheel; _scroll.PreviewMouseDown -= MouseDown; _scroll.PreviewKeyDown -= KeyDown;
            _scroll.ScrollChanged -= ScrollChanged; _scroll.Loaded -= Loaded; _scroll.Unloaded -= Unloaded;
        }
    }
}
