using System;
using System.Windows;
using System.Windows.Controls;
using NingLauncher.Helpers;
using NingLauncher.Services;

namespace NingLauncher.Views;

public partial class SettingsView : UserControl
{
    private readonly Config _cfg;
    private bool _loading = true;

    public event Action? ThemeChanged;
    public event Action? SettingsChanged;

    public SettingsView(Config cfg)
    {
        InitializeComponent();
        _cfg = cfg;

        // Выводим текущую версию лаунчера
        VersionText.Text = $"Текущая версия: {System.Reflection.Assembly.GetExecutingAssembly().GetName().Version}";

        LoadSettings();
        SettingsTabs.Items.Add(new TabItem { Header = "Управление", Content = new OperationsView(cfg, () => { LoadSettings(); ThemeChanged?.Invoke(); SettingsChanged?.Invoke(); }) });

        Loaded += (_, _) =>
        {
            _ = LoadJavaAsync();

            // Отладка скриншотов: NINGLAUNCHER_SCROLL=900 — прокрутить настройки.
            if (int.TryParse(Environment.GetEnvironmentVariable("NINGLAUNCHER_SCROLL"), out int offset))
            {
                Dispatcher.BeginInvoke(new Action(() => SettingsScroll.ScrollToVerticalOffset(offset)),
                    System.Windows.Threading.DispatcherPriority.Background);
            }
        };
    }

    private void LoadSettings()
    {
        _loading = true;

        ThemeList.ItemsSource = ThemeCatalog.All;
        ThemeList.SelectedItem = ThemeCatalog.Get(_cfg.Theme);
        ScaleBox.SelectedIndex = _cfg.UiScale switch { 90 => 0, 110 => 2, _ => 1 };
        DensityBox.SelectedIndex = string.Equals(_cfg.Density, "compact", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        BackdropBox.SelectedIndex = (_cfg.BackgroundMode ?? "theme").ToLowerInvariant() switch
        {
            "custom" => 1,
            "none" => 2,
            _ => 0,
        };
        BackdropCustomPanel.Visibility = BackdropBox.SelectedIndex == 1 ? Visibility.Visible : Visibility.Collapsed;
        BackdropPathText.Text = string.IsNullOrWhiteSpace(_cfg.BackgroundPath) ? "файл не выбран" : _cfg.BackgroundPath;
        BackdropDimSlider.Value = Math.Clamp(_cfg.BackgroundDim, 0, 90);
        BackdropDimText.Text = $"{_cfg.BackgroundDim}%";

        ToggleWallpaperMotion.IsChecked = _cfg.AnimateWallpaper;
        ToggleThemeParticles.IsChecked = _cfg.ThemeParticles;
        Toggle3D.IsChecked = _cfg.Enable3D;
        ToggleGlow.IsChecked = _cfg.EnableGlow;

        SkinModeBox.SelectedIndex = _cfg.SkinDisplay switch
        {
            "card" => 1,
            "head" => 2,
            _ => 0,
        };

        SeasonBox.SelectedIndex = (_cfg.SeasonalTheme ?? SeasonalTheme.Auto).ToLowerInvariant() switch
        {
            "snow" => 1,
            "newyear" => 2,
            "off" => 3,
            _ => 0,
        };

        UpdateSeasonHint();
        ToggleSkinWalk.IsChecked = _cfg.SkinAnimation;
        ToggleSkinRotate.IsChecked = _cfg.SkinRotation;
        WalkSpeedSlider.Value = Math.Clamp(_cfg.SkinWalkSpeed, 0.2, 3);
        RotateSpeedSlider.Value = Math.Clamp(_cfg.SkinRotationSpeed, 0, 60);
        SkinSizeSlider.Value = Math.Clamp(_cfg.SkinSize * 100, 30, 100);
        UpdateSkinLabels();

        VolumeSlider.Value = _cfg.Volume;
        VolumeText.Text = $"{_cfg.Volume}%";
        ToggleUiSounds.IsChecked = _cfg.EnableUiSounds;
        ToggleLaunchSound.IsChecked = _cfg.EnableLaunchSound;

        RamSlider.Value = _cfg.RamMb;
        RamText.Text = $"{_cfg.RamMb} МБ";
        JavaPathBox.Text = _cfg.JavaPath;
        JvmArgsBox.Text = _cfg.JvmArgs;

        ToggleAutoLauncher.IsChecked = _cfg.AutoUpdateLauncher;
        ToggleAutoMods.IsChecked = _cfg.AutoUpdateMods;
        ToggleBackupWorlds.IsChecked = _cfg.BackupWorldsOnLaunch;
        ToggleErrorReports.IsChecked = _cfg.SendErrorReports;
        ToggleEasterEgg.IsChecked = _cfg.EasterEggReverse;

        _loading = false;
    }

    private void ThemeList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        if (ThemeList.SelectedItem is not ThemeInfo theme) return;

        _cfg.Theme = theme.Id;
        UpdateSeasonHint();
        ThemeChanged?.Invoke();
        _cfg.Save(); // тема должна переживать перезапуск, как и остальные настройки
    }

    private void Scale_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        _cfg.UiScale = int.TryParse((ScaleBox.SelectedItem as ComboBoxItem)?.Tag as string, out int scale) ? scale : 100;
        SettingsChanged?.Invoke();
    }

    private void Density_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        _cfg.Density = (DensityBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "comfort";
        SettingsChanged?.Invoke();
    }

    private void Backdrop_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        _cfg.BackgroundMode = (BackdropBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "theme";
        BackdropCustomPanel.Visibility = _cfg.BackgroundMode == "custom" ? Visibility.Visible : Visibility.Collapsed;
        SettingsChanged?.Invoke();
    }

    private void PickBackdrop_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Картинка для фона",
            Filter = "Изображения (*.png;*.jpg;*.jpeg;*.webp)|*.png;*.jpg;*.jpeg;*.webp",
        };

        if (dialog.ShowDialog() != true) return;

        try
        {
            // Копируем к себе: исходный файл пользователь может удалить.
            string dir = System.IO.Path.Combine(Paths.AppDir, "backgrounds");
            System.IO.Directory.CreateDirectory(dir);
            string target = System.IO.Path.Combine(dir, "backdrop" + System.IO.Path.GetExtension(dialog.FileName).ToLowerInvariant());
            System.IO.File.Copy(dialog.FileName, target, overwrite: true);

            _cfg.BackgroundMode = "custom";
            _cfg.BackgroundPath = target;
            BackdropBox.SelectedIndex = 1;
            BackdropPathText.Text = target;

            SettingsChanged?.Invoke();
            _cfg.Save();
        }
        catch (Exception ex)
        {
            MessageBox.Show("Не удалось скопировать картинку: " + ex.Message, "Фон окна");
        }
    }

    private void BackdropDim_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading) return;
        _cfg.BackgroundDim = (int)Math.Round(e.NewValue);
        BackdropDimText.Text = $"{_cfg.BackgroundDim}%";
        SettingsChanged?.Invoke();
    }

    private void Volume_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading) return;
        VolumeText.Text = $"{(int)e.NewValue}%";
        _cfg.Volume = (int)e.NewValue;
    }

    private void Ram_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading) return;
        RamText.Text = $"{(int)e.NewValue} МБ";
        _cfg.RamMb = (int)e.NewValue;
    }

    private void Settings_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _cfg.AnimateWallpaper = ToggleWallpaperMotion.IsChecked == true;
        _cfg.ThemeParticles = ToggleThemeParticles.IsChecked == true;
        UpdateSeasonHint();
        _cfg.Enable3D = Toggle3D.IsChecked == true;
        _cfg.EnableGlow = ToggleGlow.IsChecked == true;
        _cfg.SkinAnimation = ToggleSkinWalk.IsChecked == true;
        _cfg.SkinRotation = ToggleSkinRotate.IsChecked == true;
        _cfg.EnableUiSounds = ToggleUiSounds.IsChecked == true;
        _cfg.EnableLaunchSound = ToggleLaunchSound.IsChecked == true;
        _cfg.JavaPath = JavaPathBox.Text;
        _cfg.JvmArgs = JvmArgsBox.Text;
        _cfg.AutoUpdateLauncher = ToggleAutoLauncher.IsChecked == true;
        _cfg.AutoUpdateMods = ToggleAutoMods.IsChecked == true;
        _cfg.BackupWorldsOnLaunch = ToggleBackupWorlds.IsChecked == true;
        _cfg.SendErrorReports = ToggleErrorReports.IsChecked == true;

        SettingsChanged?.Invoke();
    }

    private void SkinMode_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        _cfg.SkinDisplay = (SkinModeBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "skin";
        SettingsChanged?.Invoke();
    }

    private void UpdateSeasonHint()
    {
        var theme = ThemeCatalog.Get(_cfg.Theme);
        var result = AmbientPolicy.Resolve(theme.Ambient, _cfg.ThemeParticles, _cfg.SeasonalTheme, DateTime.Now);
        string current = result.Particles != "none" ? "частицы темы «" + theme.Name + "»" : SeasonalTheme.Describe(result.Season);
        SeasonHint.Text = $"Сейчас: {current}. Принудительный снег заменяет частицы темы. «Выключено» отключает только зимний декор; частицы — переключателем выше.";
    }

    private void Season_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;

        _cfg.SeasonalTheme = (SeasonBox.SelectedItem as ComboBoxItem)?.Tag as string ?? SeasonalTheme.Auto;

        UpdateSeasonHint();

        SettingsChanged?.Invoke();
    }

    private void SkinSliders_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading) return;

        _cfg.SkinWalkSpeed = Math.Round(WalkSpeedSlider.Value, 1);
        _cfg.SkinRotationSpeed = Math.Round(RotateSpeedSlider.Value);
        _cfg.SkinSize = Math.Round(SkinSizeSlider.Value / 100.0, 2);

        UpdateSkinLabels();
        SettingsChanged?.Invoke();
    }

    private void UpdateSkinLabels()
    {
        WalkSpeedText.Text = $"{WalkSpeedSlider.Value:0.0}×";
        RotateSpeedText.Text = $"{RotateSpeedSlider.Value:0}°/с";
        SkinSizeText.Text = $"{SkinSizeSlider.Value:0}%";
    }

    private void EasterEgg_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _cfg.EasterEggReverse = ToggleEasterEgg.IsChecked == true;
        _cfg.Save();

        TextHelper.SetReversed(_cfg.EasterEggReverse);
    }

    private void Save_Click(object sender, RoutedEventArgs e)    {
        _cfg.Save();

        if (Window.GetWindow(this) is MainWindow mainWindow)
        {
            mainWindow.ShowNotification("Настройки успешно сохранены!", false);
        }
    }

    // --- JAVA ---

    private sealed class JavaOption
    {
        public string Label { get; init; } = "";
        public string Path { get; init; } = "";
        public override string ToString() => Label;
    }

    private bool _javaScanning;

    private async void ScanJava_Click(object sender, RoutedEventArgs e) => await LoadJavaAsync(refresh: true);

    private async Task LoadJavaAsync(bool refresh = false)
    {
        if (_javaScanning) return;
        _javaScanning = true;

        try
        {
            JavaStatus.Text = "Ищу установленные Java…";
            var found = await Task.Run(() => JavaFinder.FindAll(refresh));

            var options = new List<JavaOption>
            {
                new() { Label = "Авто: подобрать под версию Minecraft", Path = "" },
            };

            options.AddRange(found.Select(j => new JavaOption
            {
                Label = $"{j.Display}   —   {j.Path}",
                Path = j.Path,
            }));

            _loading = true;
            JavaCombo.ItemsSource = options;
            JavaCombo.SelectedItem = options.FirstOrDefault(o => o.Path == _cfg.JavaPath) ?? options[0];
            _loading = false;

            JavaStatus.Text = found.Count == 0
                ? "Java не найдена. Установите Java 17 или 21 — или укажите путь вручную."
                : $"Найдено: {found.Count}. Для {(_cfg.Instances.FirstOrDefault(i => i.IsActive)?.McVersion ?? "1.21")} " +
                  $"рекомендуется Java {JavaFinder.RequiredMajor(_cfg.Instances.FirstOrDefault(i => i.IsActive)?.McVersion ?? "1.21")}.";
        }
        finally
        {
            _javaScanning = false;
        }
    }

    private void JavaCombo_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        if (JavaCombo.SelectedItem is not JavaOption option) return;

        JavaPathBox.Text = option.Path;
        _cfg.JavaPath = option.Path;
        SettingsChanged?.Invoke();
    }

    // --- ПРОВЕРКА ОБНОВЛЕНИЙ ---
    private async void CheckUpdate_Click(object sender, RoutedEventArgs e)
    {
        CheckUpdateBtn.IsEnabled = false;
        UpdateStatusText.Text = "Проверка...";

        try
        {
            var info = await UpdateService.CheckAsync();
            if (info == null)
            {
                UpdateStatusText.Text = "Не удалось проверить обновления (нет сети).";
                return;
            }

            var currentVersion = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version ?? new Version(3, 0, 0);

            if (!UpdateService.IsNewer(info.Version, currentVersion))
            {
                UpdateStatusText.Text = $"У вас последняя версия ({currentVersion}).";
                return;
            }

            UpdateStatusText.Text = $"Доступна версия {info.Version}. Скачивание…";

            var progress = new Progress<UpdateProgress>(p =>
                UpdateStatusText.Text = $"{p.Message} {(int)Math.Round(p.Fraction * 100)}%");

            var result = await UpdateService.DownloadAndApplyAsync(info, progress);

            if (result.Ok && result.Restarting)
            {
                UpdateStatusText.Text = "Обновление установлено, перезапуск…";
                Application.Current.Shutdown();
            }
            else
            {
                UpdateStatusText.Text = "Не удалось обновить: " + (result.Error ?? "неизвестная ошибка");
            }
        }
        finally
        {
            CheckUpdateBtn.IsEnabled = true;
        }
    }
}