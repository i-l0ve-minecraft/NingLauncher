using System.Runtime.InteropServices;
using NingLauncher;
using NingLauncher.Core.Launch;
using NingLauncher.Services;
if (!OperatingSystem.IsWindows()) { Console.WriteLine("SKIP: Windows COM and shell required"); return; }
string root = Path.Combine(Path.GetTempPath(), "ning-shortcut-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
try
{
    string exe = Path.Combine(root, "NingLauncher.exe"); File.WriteAllBytes(exe, Array.Empty<byte>());
    var instance = new Instance { Id = "pack-1", Name = "Миры & друзья: тест" };
    string home = Path.Combine(root, "Данные с пробелами"); Directory.CreateDirectory(home);
    string first = DesktopShortcutService.CreateAt(instance, exe, home, root);
    string second = DesktopShortcutService.CreateAt(instance, exe, home, root);
    if (first == second || !File.Exists(first) || !File.Exists(second)) throw new Exception("Collision safety failed");
    dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
    dynamic link = shell.CreateShortcut(first);
    try
    {
        if ((string)link.TargetPath != exe || (string)link.WorkingDirectory != root) throw new Exception("Target/workdir mismatch");
        string arguments = link.Arguments;
        IntPtr ptr = Native.CommandLineToArgvW("NingLauncher.exe " + arguments, out int count);
        if (ptr == IntPtr.Zero) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        try
        {
            var parsedArgs = Enumerable.Range(1, count - 1).Select(i => Marshal.PtrToStringUni(Marshal.ReadIntPtr(ptr, i * IntPtr.Size))!).ToArray();
            var parsed = LaunchArguments.Parse(parsedArgs);
            if (parsed.InstanceId != instance.Id || parsed.DataDirectory != home) throw new Exception("Argument roundtrip failed");
        }
        finally { Native.LocalFree(ptr); }
        if (arguments.Contains(instance.Name)) throw new Exception("Display name leaked into arguments");
    }
    finally { Marshal.FinalReleaseComObject(link); Marshal.FinalReleaseComObject(shell); }
    Console.WriteLine("PASS real .lnk creation, collision preservation, target/workdir, native Windows argument roundtrip with Unicode/spaces");
}
finally { Directory.Delete(root, true); }
internal static class Native
{
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)] internal static extern IntPtr CommandLineToArgvW(string command, out int argc);
    [DllImport("kernel32.dll")] internal static extern IntPtr LocalFree(IntPtr hMem);
}
namespace NingLauncher
{
    public sealed class Instance { public string Id { get; set; } = ""; public string Name { get; set; } = ""; }
    public static class Paths { public static string AppDir => AppContext.BaseDirectory; }
}
