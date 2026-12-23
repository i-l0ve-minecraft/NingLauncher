using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using Microsoft.Win32;

namespace NingSetup;

/// <summary>Установка, обновление поверх и удаление лаунчера. Один exe, без зависимостей.</summary>
internal static class Installer
{
    public const string ProductName = "NingLauncher";
    private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\NingLauncher";
    private const string ExeName = "NingLauncher.exe";
    private const string SetupName = "NingLauncherSetup.exe";

    public static string DefaultRoot => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), ProductName);

    public static string DefaultAppDir => Path.Combine(DefaultRoot, "app");

    public static string DataDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ninglauncher");

    /// <summary>Есть ли установленный .NET Desktop Runtime 8+ (без него лаунчер не стартует).</summary>
    public static bool HasDesktopRuntime()
    {
        try
        {
            var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet", "shared");

            foreach (var flavor in new[] { "Microsoft.WindowsDesktop.App", "Microsoft.NETCore.App" })
            {
                var dir = Path.Combine(root, flavor);
                if (!Directory.Exists(dir)) continue;

                foreach (var version in Directory.GetDirectories(dir))
                {
                    var name = Path.GetFileName(version);
                    var major = name.Split('.')[0];
                    if (int.TryParse(major, out int m) && m >= 8) return true;
                }
            }
        }
        catch (Exception ex)
        {
            Logger.Write("[Setup] Проверка runtime: " + ex.Message);
        }

        return false;
    }

    /// <summary>Пытается поставить .NET Desktop Runtime 8 через winget. true — установлен/запущен установщик.</summary>
    public static bool TryInstallDesktopRuntime(Action<string> status)
    {
        try
        {
            status("Ставлю .NET Desktop Runtime 8…");

            var process = Process.Start(new ProcessStartInfo
            {
                FileName = "winget",
                Arguments = "install -e --id Microsoft.DotNet.DesktopRuntime.8 --accept-package-agreements --accept-source-agreements --silent",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            });

            if (process == null) return false;

            process.WaitForExit(10 * 60 * 1000);
            Logger.Write($"[Setup] winget exit: {process.ExitCode}");
            return process.ExitCode == 0;
        }
        catch (Exception ex)
        {
            Logger.Write("[Setup] winget недоступен: " + ex.Message);
            return false;
        }
    }

    public static void OpenRuntimeDownloadPage()
    {
        try
        {
            Process.Start(new ProcessStartInfo("https://dotnet.microsoft.com/download/dotnet/8.0")
            {
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            Logger.Write("[Setup] Открытие сайта: " + ex.Message);
        }
    }

    /// <summary>Распаковка встроенного архива в папку программы.</summary>
    public static void Install(string appDir, Action<string, int> progress)
    {
        using var archiveStream = Assembly.GetExecutingAssembly().GetManifestResourceStream("app.zip")
                                  ?? throw new InvalidOperationException(
                                      "В установщике нет app.zip. Соберите установщик через tools\\build-installer.ps1");

        progress("Подготовка папки…", 5);
        Directory.CreateDirectory(appDir);

        using var zip = new ZipArchive(archiveStream, ZipArchiveMode.Read);
        int total = zip.Entries.Count;
        int done = 0;

        foreach (var entry in zip.Entries)
        {
            done++;
            var target = Path.GetFullPath(Path.Combine(appDir, entry.FullName));

            if (!target.StartsWith(Path.GetFullPath(appDir), StringComparison.OrdinalIgnoreCase)) continue;

            if (entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\'))
            {
                Directory.CreateDirectory(target);
            }
            else
            {
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                entry.ExtractToFile(target, true);
            }

            if (done % 40 == 0 || done == total)
                progress($"Копирую файлы… {done}/{total}", 5 + (int)(done * 75.0 / Math.Max(1, total)));
        }

        progress("Копирую установщик для удаления…", 82);
        CopySelf(Path.Combine(Path.GetDirectoryName(appDir) ?? DefaultRoot, SetupName));

        progress("Создаю ярлыки…", 88);
        CreateShortcuts(Path.Combine(appDir, ExeName), appDir);

        progress("Регистрирую в «Программы и компоненты»…", 94);
        RegisterUninstall(appDir);

        progress("Готово", 100);
    }

    public static void Uninstall(bool silent, bool keepData)
    {
        var root = DefaultRoot;

        if (!silent)
        {
            var answer = MessageBox.Show(
                $"Удалить {ProductName}?\n\n" +
                $"Программа: {DefaultAppDir}\n" +
                (keepData ? "Данные (.ninglauncher) сохраняются." : "Данные (.ninglauncher) тоже будут удалены."),
                $"Удаление {ProductName}", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);

            if (answer != DialogResult.Yes) return;
        }

        DeleteShortcuts();
        DeleteRegistry();

        if (!keepData) DeleteDirectoryDelayed(DataDir);

        DeleteDirectoryDelayed(root);
    }

    public static void Launch(string appDir)
    {
        var exe = Path.Combine(appDir, ExeName);
        if (!File.Exists(exe)) return;

        Process.Start(new ProcessStartInfo
        {
            FileName = exe,
            WorkingDirectory = appDir,
            UseShellExecute = true,
        });
    }

    public static string InstalledVersion(string appDir)
    {
        try
        {
            var exe = Path.Combine(appDir, ExeName);
            return File.Exists(exe) ? FileVersionInfo.GetVersionInfo(exe).FileVersion ?? "3.0.0" : "3.0.0";
        }
        catch
        {
            return "3.0.0";
        }
    }

    private static void CreateShortcuts(string target, string workDir)
    {
        foreach (var shortcut in ShortcutPaths())
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(shortcut)!);
                dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
                dynamic link = shell.CreateShortcut(shortcut);
                link.TargetPath = target;
                link.WorkingDirectory = workDir;
                link.IconLocation = target + ",0";
                link.Description = ProductName;
                link.Save();
            }
            catch (Exception ex)
            {
                Logger.Write($"[Setup] Ярлык {shortcut}: {ex.Message}");
            }
        }
    }

    private static IEnumerable<string> ShortcutPaths()
    {
        yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), ProductName + ".lnk");
        yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), ProductName + ".lnk");
    }

    private static void DeleteShortcuts()
    {
        foreach (var shortcut in ShortcutPaths())
        {
            try { if (File.Exists(shortcut)) File.Delete(shortcut); } catch { }
        }
    }

    private static void RegisterUninstall(string appDir)
    {
        try
        {
            var setupPath = Path.Combine(Path.GetDirectoryName(appDir) ?? DefaultRoot, SetupName);
            var exe = Path.Combine(appDir, ExeName);
            long sizeKb = 0;

            try
            {
                sizeKb = new DirectoryInfo(appDir).EnumerateFiles("*", SearchOption.AllDirectories)
                    .Sum(f => f.Length) / 1024;
            }
            catch { }

            using var key = Registry.CurrentUser.CreateSubKey(UninstallKey);
            key.SetValue("DisplayName", ProductName);
            key.SetValue("DisplayVersion", InstalledVersion(appDir));
            key.SetValue("Publisher", "NingMine");
            key.SetValue("DisplayIcon", exe + ",0");
            key.SetValue("InstallLocation", appDir);
            key.SetValue("UninstallString", $"\"{setupPath}\" --uninstall");
            key.SetValue("QuietUninstallString", $"\"{setupPath}\" --uninstall --silent --keep-data");
            key.SetValue("NoModify", 1, RegistryValueKind.DWord);
            key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            key.SetValue("EstimatedSize", (int)Math.Min(int.MaxValue, sizeKb), RegistryValueKind.DWord);
        }
        catch (Exception ex)
        {
            Logger.Write("[Setup] Реестр: " + ex.Message);
        }
    }

    private static void DeleteRegistry()
    {
        try { Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false); } catch { }
    }

    private static void CopySelf(string target)
    {
        try
        {
            var self = Environment.ProcessPath;
            if (string.IsNullOrEmpty(self)) return;

            if (string.Equals(Path.GetFullPath(self), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase))
                return;

            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(self, target, true);
        }
        catch (Exception ex)
        {
            Logger.Write("[Setup] Копия установщика: " + ex.Message);
        }
    }

    /// <summary>Удаляет папку скриптом: файлы могут быть заняты запущенным лаунчером.</summary>
    private static void DeleteDirectoryDelayed(string dir)
    {
        if (!Directory.Exists(dir)) return;

        try
        {
            Directory.Delete(dir, true);
            return;
        }
        catch { }

        try
        {
            var script = Path.Combine(Path.GetTempPath(), $"ning-uninstall-{Guid.NewGuid():N}.cmd");
            File.WriteAllText(script, $"""
@echo off
timeout /t 2 /nobreak >nul
:wait
tasklist /FI "IMAGENAME eq NingLauncher.exe" 2>nul | find /I "NingLauncher.exe" >nul
if not errorlevel 1 (
    timeout /t 1 /nobreak >nul
    goto wait
)
rd /s /q "{dir}" >nul 2>&1
del "%~f0"
""");

            Process.Start(new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c \"\"{script}\"\"",
                CreateNoWindow = true,
                UseShellExecute = false,
            });
        }
        catch (Exception ex)
        {
            Logger.Write("[Setup] Удаление папки: " + ex.Message);
        }
    }
}

internal static class Logger
{
    private static readonly string LogPath = Path.Combine(Path.GetTempPath(), "ning-setup.log");

    public static void Write(string message)
    {
        try { File.AppendAllText(LogPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}\n"); } catch { }
    }
}
