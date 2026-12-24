using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
namespace NingLauncher.Services;
/// <summary>Restores the hidden launcher without starting a second process.</summary>
public sealed class LauncherTrayService : IDisposable
{
    private const int Message = 0x8000 + 88;
    private readonly Window _host;
    private readonly HwndSource _source;
    private NotifyData _data;
    public bool Ready { get; }
    public LauncherTrayService(Window host)
    {
        _host = host;
        _source = HwndSource.FromHwnd(new WindowInteropHelper(host).Handle);
        ExtractIconEx(Environment.ProcessPath!, 0, out var large, out var small, 1);
        if (large != IntPtr.Zero) DestroyIcon(large);
        _data = new NotifyData { Size = (uint)Marshal.SizeOf<NotifyData>(), Window = _source.Handle, Id = 1,
            Flags = 1 | 2 | 4, Callback = Message, Icon = small, Tip = "NingLauncher — нажмите, чтобы открыть", Info = "", Title = "" };
        Ready = Shell_NotifyIcon(0, ref _data);
        _source.AddHook(Hook);
    }
    private IntPtr Hook(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == Message && lParam.ToInt32() is 0x0202 or 0x0205 or 0x0203)
        {
            _host.Show(); _host.WindowState = WindowState.Normal; _host.Activate(); handled = true;
        }
        return IntPtr.Zero;
    }
    public void Dispose()
    {
        Shell_NotifyIcon(2, ref _data); _source.RemoveHook(Hook);
        if (_data.Icon != IntPtr.Zero) { DestroyIcon(_data.Icon); _data.Icon = IntPtr.Zero; }
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyData
    {
        public uint Size; public IntPtr Window; public uint Id, Flags, Callback; public IntPtr Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tip;
        public uint State, StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Info;
        public uint Timeout;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string Title;
        public uint InfoFlags; public Guid Guid; public IntPtr BalloonIcon;
    }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern bool Shell_NotifyIcon(uint action, ref NotifyData data);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern uint ExtractIconEx(string file, int index, out IntPtr large, out IntPtr small, uint count);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr icon);
}
