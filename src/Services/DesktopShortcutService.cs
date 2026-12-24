using System.Runtime.InteropServices;
using NingLauncher.Core.Launch;
namespace NingLauncher.Services;

public static class DesktopShortcutService
{
    public static string Create(Instance instance)
    {
        string? executable = Environment.ProcessPath;
        if (executable == null || !Path.GetFileName(executable).Equals("NingLauncher.exe", StringComparison.OrdinalIgnoreCase) || !File.Exists(executable))
            throw new IOException("Создавайте ярлыки из установленного NingLauncher.exe, а не через dotnet или временную копию.");
        string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        return CreateAt(instance, executable, Paths.AppDir, desktop);
    }
    public static string CreateAt(Instance instance, string executable, string home, string desktop)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Ярлыки .lnk доступны в Windows.");
        if (!Path.IsPathFullyQualified(executable) || !File.Exists(executable)) throw new IOException("Не найден NingLauncher.exe.");
        if (string.IsNullOrWhiteSpace(desktop) || !Directory.Exists(desktop)) throw new IOException("Рабочий стол недоступен.");
        string args = LaunchArguments.ForShortcut(instance.Id, home);
        string name = string.Concat(instance.Name.Select(c => c < 32 || "<>:\"/\\|?*".Contains(c) ? '_' : c)).Trim().TrimEnd('.');
        if (name.Length > 70) name = name[..70]; if (name.Length == 0) name = "Minecraft";
        // Prefix avoids Windows device names (CON, AUX, etc.). Never replace an unrelated shortcut.
        string stem = "Ning - " + name, temp = Path.Combine(desktop, ".ning-" + Guid.NewGuid().ToString("N") + ".lnk");
        object? shell = null, shortcut = null;
        try
        {
            shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell") ?? throw new IOException("Windows Script Host недоступен."));
            dynamic ws = shell!; shortcut = ws.CreateShortcut(temp); dynamic link = shortcut;
            link.TargetPath = executable; link.Arguments = args; link.WorkingDirectory = Path.GetDirectoryName(executable)!;
            link.Description = "NingLauncher: " + instance.Name + " — без главного окна";
            link.IconLocation = executable + ",0"; link.WindowStyle = 1; link.Save();
            for (int n = 1; n <= 999; n++)
            {
                string target = Path.Combine(desktop, stem + (n == 1 ? "" : "-" + n) + ".lnk");
                try { File.Move(temp, target, false); return target; }
                catch (IOException) when (File.Exists(target) || Directory.Exists(target)) { }
            }
            throw new IOException("Слишком много одноимённых ярлыков.");
        }
        finally
        {
            if (shortcut != null && Marshal.IsComObject(shortcut)) Marshal.FinalReleaseComObject(shortcut);
            if (shell != null && Marshal.IsComObject(shell)) Marshal.FinalReleaseComObject(shell);
            if (File.Exists(temp)) File.Delete(temp);
        }
    }
}
