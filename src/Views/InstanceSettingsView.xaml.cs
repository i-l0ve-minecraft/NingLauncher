using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using NingLauncher.Models;
using NingLauncher.Services;

namespace NingLauncher.Views;

public partial class InstanceSettingsView : UserControl
{
    public event Action? CloseRequested;
    private readonly Instance _instance;
    private readonly Config _cfg;
    private bool _loading = true;

    public InstanceSettingsView(Instance instance, Config cfg)
    {
        InitializeComponent();
        _instance = instance;
        _cfg = cfg;
        InstanceNameText.Text = instance.Name;

        UseGlobalRam.IsChecked = !instance.RamMbOverride.HasValue;
        RamSlider.Value = instance.RamMbOverride ?? cfg.RamMb;
        RamText.Text = $"{(int)RamSlider.Value} МБ";

        PreLaunchBox.Text = instance.PreLaunch;
        WrapperBox.Text = instance.Wrapper;
        PostExitBox.Text = instance.PostExit;

        RamSlider.IsEnabled = !UseGlobalRam.IsChecked.Value;
        _loading = false;

        _ = LoadJavaAsync();
        _ = LoadSizeAsync();
    }

    // --- Размер и починка файлов ---

    private async Task LoadSizeAsync()
    {
        try
        {
            var bytes = await Task.Run(() => InstanceStore.GetSizeBytes(_instance));
            SizeLine.Text = $"Папка сборки: {InstancePack.SizeTextOf(bytes)}  ·  {_instance.Dir}";
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            SizeLine.Text = _instance.Dir;
        }
    }

    private async void Repair_Click(object sender, RoutedEventArgs e)
    {
        var host = Window.GetWindow(this) as MainWindow;

        if (host?.MaintenanceBlocked == true || OperationsView.MaintenanceBusy) { RepairStatus.Text = "Закройте игру и дождитесь завершения операции"; return; }
        RepairButton.IsEnabled = false;
        RepairStatus.Text = "Проверяю…";
        host?.ShowNotification($"Проверяю файлы игры для «{_instance.Name}»…");

        try
        {
            int lastShown = -1;

            await GameService.InstallAsync(_instance, _instance.VersionId, (name, progress) =>
            {
                int percent = (int)Math.Round(progress * 100);
                if (percent == lastShown) return;

                lastShown = percent;
                Dispatcher.BeginInvoke(new Action(() => RepairStatus.Text = $"{percent}%  {name}"));
            });

            RepairStatus.Text = "Файлы в порядке";
            host?.ShowNotification($"«{_instance.Name}»: файлы игры проверены и докачаны");
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            RepairStatus.Text = "Ошибка проверки";
            host?.ShowNotification("Не удалось проверить файлы игры", true, ex.Message);
        }
        finally
        {
            RepairButton.IsEnabled = true;
            await LoadSizeAsync();
        }
    }

    // --- Java ---

    private sealed class JavaOption
    {
        public string Label { get; init; } = "";
        public string Path { get; init; } = "";
        public override string ToString() => Label;
    }

    private async Task LoadJavaAsync()
    {
        int required = VersionJava.RequiredMajor(_instance) ?? JavaFinder.RequiredMajor(_instance.McVersion);
        JavaHint.Text = $"Для {(_instance.McVersion == "" ? "этой версии" : _instance.McVersion)} рекомендуется Java {required}";

        var options = new List<JavaOption>
        {
            new() { Label = "Авто: настройка лаунчера или автоподбор", Path = "" },
        };

        var found = await Task.Run(() => JavaFinder.FindAll());
        var best = JavaFinder.Best(found, required);

        foreach (var java in found)
        {
            options.Add(new JavaOption
            {
                Label = java.Display + (best != null && best.Path == java.Path ? "  (рекомендуется)" : ""),
                Path = java.Path,
            });
        }

        if (!string.IsNullOrWhiteSpace(_instance.JavaPath) && found.All(j => j.Path != _instance.JavaPath))
            options.Add(new JavaOption { Label = "Указана вручную: " + _instance.JavaPath, Path = _instance.JavaPath });

        JavaBox.ItemsSource = options;
        JavaBox.SelectedItem = options.FirstOrDefault(o => o.Path == _instance.JavaPath) ?? options[0];
    }

    private void Java_Changed(object sender, SelectionChangedEventArgs e) { }

    private void BrowseJava_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Выберите java.exe",
            Filter = "java.exe|java.exe|Все файлы (*.*)|*.*",
        };

        if (dialog.ShowDialog() != true) return;

        var info = JavaFinder.Probe(dialog.FileName, "вручную");
        var options = (JavaBox.ItemsSource as List<JavaOption>) ?? new List<JavaOption>();
        var added = new JavaOption
        {
            Label = info != null ? info.Display + "  (вручную)" : "Указана вручную",
            Path = dialog.FileName,
        };

        options.Add(added);
        JavaBox.ItemsSource = null;
        JavaBox.ItemsSource = options;
        JavaBox.SelectedItem = added;
    }

    private void UseGlobalRam_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        RamSlider.IsEnabled = UseGlobalRam.IsChecked != true;
    }

    private void Ram_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading) return;
        RamText.Text = $"{(int)e.NewValue} МБ";
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        _instance.RamMbOverride = UseGlobalRam.IsChecked == true ? null : (int)RamSlider.Value;
        _instance.JavaPath = (JavaBox.SelectedItem as JavaOption)?.Path ?? "";
        _instance.PreLaunch = PreLaunchBox.Text.Trim();
        _instance.Wrapper = WrapperBox.Text.Trim();
        _instance.PostExit = PostExitBox.Text.Trim();

        _cfg.Save();
        CloseRequested?.Invoke();
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        // Папка инстанса: versions\<id> (mods, saves, resourcepacks, config, logs).
        string path = _instance.Dir;
        try
        {
            Directory.CreateDirectory(path);
            Process.Start("explorer.exe", path);
        }
        catch (Exception ex)
        {
            Log.Error(ex);
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => CloseRequested?.Invoke();
}