using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace NingLauncher.Helpers;

/// <summary>The hit area never moves: only the first child of the transparent grid lifts.</summary>
public static class HoverLift
{
    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
        "Enabled", typeof(bool), typeof(HoverLift), new PropertyMetadata(false, Changed));
    public static bool GetEnabled(DependencyObject d) => (bool)d.GetValue(EnabledProperty);
    public static void SetEnabled(DependencyObject d, bool value) => d.SetValue(EnabledProperty, value);
    private static readonly DependencyProperty StateProperty = DependencyProperty.RegisterAttached("State", typeof(State), typeof(HoverLift));
    private static void Changed(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Grid grid) return;
        if (grid.GetValue(StateProperty) is State old) old.Detach();
        grid.ClearValue(StateProperty);
        if ((bool)e.NewValue) grid.SetValue(StateProperty, new State(grid));
    }
    private sealed class State
    {
        private readonly Grid _hitArea;
        private FrameworkElement? _surface;
        private readonly TranslateTransform _shift = new();
        private bool _watching;
        public State(Grid grid)
        {
            _hitArea = grid;
            grid.Loaded += Loaded; grid.Unloaded += Unloaded;
            grid.MouseEnter += Pointer; grid.MouseLeave += Pointer;
            grid.IsEnabledChanged += EnabledChanged;
            if (grid.IsLoaded) Loaded(grid, new RoutedEventArgs());
        }
        private void Loaded(object sender, RoutedEventArgs e)
        {
            if (_watching || _hitArea.Children.Count == 0) return;
            _surface = _hitArea.Children[0] as FrameworkElement;
            if (_surface == null) return;
            _surface.RenderTransform = _shift;
            _watching = true;
            SystemParameters.StaticPropertyChanged += SettingsChanged;
            Update();
        }
        private void Unloaded(object sender, RoutedEventArgs e)
        {
            if (_watching) SystemParameters.StaticPropertyChanged -= SettingsChanged;
            _watching = false;
            _shift.BeginAnimation(TranslateTransform.YProperty, null); _shift.Y = 0;
        }
        private void Pointer(object sender, MouseEventArgs e) => Update();
        private void EnabledChanged(object sender, DependencyPropertyChangedEventArgs e) => Update();
        private void SettingsChanged(object? sender, PropertyChangedEventArgs e) => _hitArea.Dispatcher.InvokeAsync(Update);
        private void Update()
        {
            double from = _shift.Y;
            double to = Motion.Enabled && _hitArea.IsEnabled && _hitArea.IsMouseOver ? -3 : 0;
            _shift.BeginAnimation(TranslateTransform.YProperty, null);
            _shift.Y = to;
            if (!Motion.Enabled || !_watching) return;
            _shift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(150))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop
            }, HandoffBehavior.SnapshotAndReplace);
        }
        public void Detach()
        {
            Unloaded(_hitArea, new RoutedEventArgs());
            _hitArea.Loaded -= Loaded; _hitArea.Unloaded -= Unloaded;
            _hitArea.MouseEnter -= Pointer; _hitArea.MouseLeave -= Pointer;
            _hitArea.IsEnabledChanged -= EnabledChanged;
            if (_surface?.RenderTransform == _shift) _surface.ClearValue(UIElement.RenderTransformProperty);
        }
    }
}
