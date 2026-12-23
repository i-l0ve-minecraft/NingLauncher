using System.Windows;
using System.Windows.Threading;

namespace NingLauncher;

public partial class App : Application
{
    public App()
    {
        // Диагностика старта: видно версию и фактический каталог данных.
        Log.Info($"[App] Запуск {typeof(App).Assembly.GetName().Version}, каталог данных: {Paths.AppDir}");
        if (Environment.GetEnvironmentVariable("NINGLAUNCHER_SECRETS_TEST") == "1")
            Log.Info("[App] " + SecretStore.SelfTest());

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
