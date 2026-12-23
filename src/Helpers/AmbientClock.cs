using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;

namespace NingLauncher.Helpers;

/// <summary>A bounded, visibility-aware clock. No static subscription survives Unloaded.</summary>
internal sealed class AmbientClock
{
    private readonly FrameworkElement _owner;
    private readonly Action<double> _step;
    private readonly Action _stateChanged;
    private readonly DispatcherTimer _timer;
    private Window? _window;
    private long _last;
    private bool _enabled = true;
    private bool _attached;

    public bool Enabled { get => _enabled; set { _enabled = value; Refresh(); } }
    public static bool MotionAllowed => AmbientPolicy.MotionAllowed(SystemParameters.ClientAreaAnimation, SystemParameters.HighContrast);
    internal bool IsRunning => _timer.IsEnabled;

    public AmbientClock(FrameworkElement owner, Action<double> step, Action stateChanged)
    {
        _owner = owner; _step = step; _stateChanged = stateChanged;
        _timer = new DispatcherTimer(DispatcherPriority.Background, owner.Dispatcher)
        { Interval = TimeSpan.FromMilliseconds(33) };
        _timer.Tick += Tick;
        owner.Loaded += Loaded;
        owner.Unloaded += Unloaded;
        owner.IsVisibleChanged += (_, _) => Refresh();
        owner.IsEnabledChanged += (_, _) => Refresh();
    }
    private void Loaded(object sender, RoutedEventArgs e)
    {
        if (_attached) return;
        _attached = true;
        _window = Window.GetWindow(_owner) ?? Application.Current?.MainWindow; // Popup visuals live in another presentation source.
        if (_window != null)
        {
            _window.Activated += WindowChanged;
            _window.Deactivated += WindowChanged;
            _window.StateChanged += WindowChanged;
        }
        SystemParameters.StaticPropertyChanged += SystemChanged;
        Refresh();
    }
    private void Unloaded(object sender, RoutedEventArgs e)
    {
        _timer.Stop(); _last = 0;
        if (!_attached) return;
        _attached = false;
        SystemParameters.StaticPropertyChanged -= SystemChanged;
        if (_window != null)
        {
            _window.Activated -= WindowChanged;
            _window.Deactivated -= WindowChanged;
            _window.StateChanged -= WindowChanged;
        }
        _window = null;
    }
    private void SystemChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SystemParameters.ClientAreaAnimation) or nameof(SystemParameters.HighContrast))
            _owner.Dispatcher.InvokeAsync(() => { if (_attached) Refresh(); });
    }
    private void WindowChanged(object? sender, EventArgs e) => Refresh();
    public void Refresh()
    {
        bool run = _enabled && _owner.IsEnabled && _attached && AmbientPolicy.CanRun(_owner.IsLoaded,
            _owner.IsVisible, _window?.IsActive == true, _window?.WindowState == WindowState.Minimized, MotionAllowed);
        if (run && !_timer.IsEnabled) { _last = Stopwatch.GetTimestamp(); _timer.Start(); }
        else if (!run) { _timer.Stop(); _last = 0; }
        _stateChanged();
    }
    private void Tick(object? sender, EventArgs e)
    {
        long now = Stopwatch.GetTimestamp();
        double dt = AmbientPolicy.Delta((now - _last) / (double)Stopwatch.Frequency);
        _last = now;
        _step(dt);
    }
}
