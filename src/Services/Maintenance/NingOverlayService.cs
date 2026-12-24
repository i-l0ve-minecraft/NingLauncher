using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
namespace NingLauncher.Services;
/// <summary>Windowed-mode companion, no injection or game-memory reads.</summary>
public sealed class NingOverlayService : IDisposable
{
    private const int Hotkey = 0x4E47;
    private readonly HwndSource _source;
    private readonly Func<bool> _allowed;
    private readonly Process _game;
    private readonly Instance _instance;
    private readonly DispatcherTimer _timer;
    private readonly DateTime _started = DateTime.UtcNow;
    private Window? _window;
    private bool _registered;
    public NingOverlayService(Window host, Process game, Instance instance, Func<bool> allowed)
    {
        _game = game; _instance = instance; _allowed = allowed;
        _source = HwndSource.FromHwnd(new WindowInteropHelper(host).Handle);
        _source.AddHook(Hook);
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        _timer.Tick += (_, _) => Tick(); _timer.Start();
    }
    private void Tick()
    {
        var foreground = GetForegroundWindow(); GetWindowThreadProcessId(foreground, out uint pid);
        bool enabled = _allowed() && !_game.HasExited && pid == _game.Id;
        if (enabled && !_registered) _registered = RegisterHotKey(_source.Handle, Hotkey, 0x0004 | 0x4000, 0x09);
        if (!enabled) { if (_registered) UnregisterHotKey(_source.Handle, Hotkey); _registered = false; _window?.Hide(); }
    }
    private IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != 0x0312 || wParam.ToInt32() != Hotkey) return IntPtr.Zero;
        Tick(); if (!_registered) return IntPtr.Zero;
        handled = true;
        if (_window?.IsVisible == true) { _window.Hide(); return IntPtr.Zero; }
        if (_window == null)
        {
            _window = new Window { Width = 440, Height = 300, WindowStyle = WindowStyle.None, AllowsTransparency = true,
                Background = Brushes.Transparent, ShowInTaskbar = false, ShowActivated = false, Topmost = true, ResizeMode = ResizeMode.NoResize, IsHitTestVisible = false };
            _window.SourceInitialized += (_, _) =>
            {
                var h = new WindowInteropHelper(_window).Handle;
                SetWindowLong(h, -20, GetWindowLong(h, -20) | 0x08000000 | 0x20); // no-activate + click-through
            };
        }
        var stack = new StackPanel();
        stack.Children.Add(new TextBlock { Text = "NING OVERLAY  ·  ADMIN PREVIEW", Foreground = new SolidColorBrush(Color.FromRgb(137,220,170)), FontSize = 17, FontWeight = FontWeights.Bold, Margin = new Thickness(0,0,0,18) });
        stack.Children.Add(new TextBlock { Text = $"{_instance.Name}\nMinecraft {_instance.McVersion} · {_instance.Loader}\nСеанс: {(DateTime.UtcNow - _started):hh\\:mm\\:ss}\n\nИнвентарь не подключён.\nНужен игровой мод-мост; данные не считываются.\n\nShift+Tab — скрыть", TextWrapping = TextWrapping.Wrap, Foreground = Brushes.White, FontSize = 14 });
        _window.Content = new Border { Background = new SolidColorBrush(Color.FromArgb(224,16,22,20)), BorderBrush = new SolidColorBrush(Color.FromRgb(90,120,105)), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14), Padding = new Thickness(24), Child = stack };
        if (GetWindowRect(GetForegroundWindow(), out var rect))
        {
            var transform = _source.CompositionTarget?.TransformFromDevice ?? Matrix.Identity;
            var p = transform.Transform(new Point(rect.Left + 24, rect.Top + 48)); _window.Left = p.X; _window.Top = p.Y;
        }
        _window.Show(); return IntPtr.Zero;
    }
    public void Dispose() { _timer.Stop(); if (_registered) UnregisterHotKey(_source.Handle, Hotkey); _source.RemoveHook(Hook); _window?.Close(); }
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out Rect rect);
    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr hWnd, int index);
    [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr hWnd, int index, int value);
}
