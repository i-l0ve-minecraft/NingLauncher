using System.Windows;
using System.Windows.Threading;
using NingLauncher.Core.Launch;
using NingLauncher.Services;

namespace NingLauncher;

public partial class App : Application
{
    public App()
    {
        // Ловим ошибки на любом этапе (в том числе при разборе XAML), пишем в лог и показываем текст.
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception ex) ReportFatal(ex);
        };
        DispatcherUnhandledException += (_, e) =>
        {
            ReportFatal(e.Exception);
            e.Handled = true;
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Log.Error(e.Exception);
            e.SetObserved();
        };
    }

    private FileStream? _dataLease;
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        try
        {
            // Must happen before the first reference to Paths or Log, whose fields cache the home.
            var command = LaunchArguments.Parse(e.Args);
            if (command.DataDirectory != null) Environment.SetEnvironmentVariable("NINGLAUNCHER_HOME", command.DataDirectory);
            if (command.InstanceId != null && !Directory.Exists(Paths.AppDir))
                throw new IOException("Каталог данных из ярлыка не найден. Откройте NingLauncher и создайте ярлык заново.");
            _dataLease = LauncherDataLease.Acquire(Paths.AppDir);
            Log.Info($"[App] Запуск {typeof(App).Assembly.GetName().Version}, каталог данных: {Paths.AppDir}");
            if (Environment.GetEnvironmentVariable("NINGLAUNCHER_SECRETS_TEST") == "1") Log.Info("[App] " + SecretStore.SelfTest());
            if (command.InstanceId != null)
            {
                int exitCode = await DirectInstanceLauncher.RunAsync(command.InstanceId);
                Shutdown(exitCode); return;
            }
            ShutdownMode = ShutdownMode.OnMainWindowClose;
            MainWindow = new MainWindow(); MainWindow.Show();
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            MessageBox.Show(ex.Message, "NingLauncher — запуск не выполнен", MessageBoxButton.OK, MessageBoxImage.Warning);
            Shutdown(1);
        }
    }
    protected override void OnExit(ExitEventArgs e)
    {
        _dataLease?.Dispose(); _dataLease = null; base.OnExit(e);
    }

    private static void ReportFatal(Exception ex)
    {
        Log.Error(ex);
        try
        {
            var text = ex.ToString();
            if (text.Length > 1800) text = text.Substring(0, 1800) + "…";
            MessageBox.Show(text + "\n\nЛог: " + Paths.LogFile, "NingLauncher — ошибка",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
        catch
        {
            // если даже окно ошибки показать нельзя — остаётся запись в логе
        }
    }
}
