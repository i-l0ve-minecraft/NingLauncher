using System.Windows.Forms;

namespace NingSetup;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        bool silent = args.Any(a => a.Equals("--silent", StringComparison.OrdinalIgnoreCase));
        bool noRun = args.Any(a => a.Equals("--no-run", StringComparison.OrdinalIgnoreCase));
        bool uninstall = args.Any(a => a.Equals("--uninstall", StringComparison.OrdinalIgnoreCase));
        bool keepData = args.Any(a => a.Equals("--keep-data", StringComparison.OrdinalIgnoreCase));

        var appDir = ArgValue(args, "--dir") ?? Installer.DefaultAppDir;

        try
        {
            if (uninstall)
            {
                Installer.Uninstall(silent, keepData);
                return 0;
            }

            if (silent)
            {
                if (!Installer.HasDesktopRuntime())
                {
                    Installer.TryInstallDesktopRuntime(_ => { });
                    if (!Installer.HasDesktopRuntime())
                    {
                        Logger.Write("[Setup] Нет .NET Desktop Runtime 8 — установка отменена.");
                        return 2;
                    }
                }

                Installer.Install(appDir, (message, _) => Logger.Write("[Setup] " + message));
                if (!noRun) Installer.Launch(appDir);
                return 0;
            }

            Application.Run(new SetupForm(appDir, noRun));
            return 0;
        }
        catch (Exception ex)
        {
            Logger.Write("[Setup] Ошибка: " + ex);
            MessageBox.Show(ex.Message, "NingLauncher — установка", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
    }

    private static string? ArgValue(string[] args, string name)
    {
        int index = Array.FindIndex(args, a => a.Equals(name, StringComparison.OrdinalIgnoreCase));
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }
}
