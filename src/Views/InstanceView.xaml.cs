using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Microsoft.Win32;
using NingLauncher.Models;
using NingLauncher.Services;

namespace NingLauncher.Views;

public partial class InstanceView : UserControl
{
    private readonly Instance _instance;
    private readonly ApiClient _api;
    private readonly Config _cfg;

    private readonly ObservableCollection<ModChoice> _presetChoices = new();
    private readonly ObservableCollection<ModChoice> _folderChoices = new();
    private readonly HashSet<string> _selectedFolders = new(StringComparer.OrdinalIgnoreCase);

    private List<ModInfo> _allMods = new();
    private ModCatalog? _catalog;
    private string _search = "";
    private string? _modsError;
    private bool _applying;
    private bool _ready;
    private bool _onlyCompatible;

    public event Action? BackRequested;
    public event Action<Instance>? PlayRequested;

    public InstanceView(Instance instance, ApiClient api, Config cfg)
    {
        InitializeComponent();
        _instance = instance;
        _api = api;
        _cfg = cfg;

        InstanceName.Text = instance.Name;
        InstanceInitial.Text = instance.Initial;
        InstanceMeta.Text = instance.HomeMeta;

        PresetsList.ItemsSource = _presetChoices;
        FoldersList.ItemsSource = _folderChoices;

        Loaded += async (_, _) =>
        {
            await LoadModsAsync();
            LoadLogs();
            LoadWorlds();
            LoadPacks();
            await RunWorldsDebugAsync();

            // Отладка: NINGLAUNCHER_ONLY_COMPAT=1 — включить фильтр совместимости.
            if (Environment.GetEnvironmentVariable("NINGLAUNCHER_ONLY_COMPAT") == "1")
                CompatFilter.IsChecked = true;

            // Отладка: NINGLAUNCHER_MODAL=settings — сразу открыть настройки сборки.
            if (string.Equals(Environment.GetEnvironmentVariable("NINGLAUNCHER_MODAL"), "settings",
                    StringComparison.OrdinalIgnoreCase))
                Settings_Click(this, new RoutedEventArgs());

            // Отладка: открыть нужную вкладку (NINGLAUNCHER_TAB=worlds|resourcepacks|shaderpacks|logs).
            var tab = Environment.GetEnvironmentVariable("NINGLAUNCHER_TAB");
            if (!string.IsNullOrWhiteSpace(tab))
            {
                if (string.Equals(tab, "worlds", StringComparison.OrdinalIgnoreCase)) Tabs.SelectedIndex = 1;
                else if (string.Equals(tab, "resourcepacks", StringComparison.OrdinalIgnoreCase)) Tabs.SelectedIndex = 2;
                else if (string.Equals(tab, "shaderpacks", StringComparison.OrdinalIgnoreCase)) Tabs.SelectedIndex = 3;
                else if (string.Equals(tab, "logs", StringComparison.OrdinalIgnoreCase)) Tabs.SelectedIndex = 4;
            }

            // Отладка/скриншоты: NINGLAUNCHER_CONTENT=1 — сразу открыть «Установить контент».
            if (Environment.GetEnvironmentVariable("NINGLAUNCHER_CONTENT") == "1")
                InstallContent_Click(this, new RoutedEventArgs());
        };
    }

    private async Task RunWorldsDebugAsync()
    {
        // Отладка: NINGLAUNCHER_BACKUP=all — сделать бэкапы всех миров;
        // NINGLAUNCHER_RESTORE=latest — восстановить последний бэкап.
        if (Environment.GetEnvironmentVariable("NINGLAUNCHER_BACKUP") == "all")
        {
            var created = await WorldBackup.CreateAllAsync(_instance);
            LoadWorlds();
            Notify($"DEBUG: бэкапов создано {created.Count}");
        }

        if (Environment.GetEnvironmentVariable("NINGLAUNCHER_RESTORE") == "latest")
        {
            var latest = WorldBackup.List(_instance).FirstOrDefault();
            if (latest != null)
            {
                await WorldBackup.RestoreAsync(_instance, latest);
                LoadWorlds();
                Notify("DEBUG: восстановлен " + latest.FileName);
            }
        }
    }

    // --- Загрузка каталога и состояния ---

    private async Task LoadModsAsync()
    {
        SetEmptyText(_modsError ?? "Загрузка каталога…");

        try
        {
            bool firstLoad = _catalog == null;

            _catalog ??= await ModCatalog.LoadAsync(_api);
            _modsError = null;

            await RescanAsync();

            if (!firstLoad) return;

            // Обязательные моды и автообновления — один раз при открытии инстанса.
            var requiredReport = await ModManager.EnsureRequiredAsync(_instance, _catalog);

            if (requiredReport.Installed.Count + requiredReport.Enabled.Count + requiredReport.Updated.Count > 0)
            {
                await RescanAsync();
                Notify("Обязательные моды: " + requiredReport.Summary());
            }
            else if (requiredReport.Failed.Count > 0)
            {
                Notify("Обязательные моды: " + string.Join("; ", requiredReport.Failed), error: true);
            }

            if (_cfg.AutoUpdateMods)
            {
                var updateReport = await ModManager.UpdateAllAsync(_instance, _catalog);
                if (updateReport.Updated.Count > 0)
                {
                    await RescanAsync();
                    Notify("Обновление модов: " + updateReport.Summary());
                }
            }

            // Отладка/автотесты: NINGLAUNCHER_UNDO=1 — откатить последнее применение пресета.
            if (Environment.GetEnvironmentVariable("NINGLAUNCHER_UNDO") == "1")
            {
                var undoReport = await ModManager.UndoLastAsync(_instance);
                await RescanAsync();
                Notify("Отмена: " + (undoReport.Failed.FirstOrDefault()
                                     ?? undoReport.Warnings.FirstOrDefault() ?? "готово"),
                    error: undoReport.Failed.Count > 0);
            }

            // Отладка/автотесты: NINGLAUNCHER_SYNC=presetId1,presetId2 — сразу применить пресеты.
            var autoSync = Environment.GetEnvironmentVariable("NINGLAUNCHER_SYNC");
            if (!string.IsNullOrWhiteSpace(autoSync))
            {
                var ids = autoSync.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

                foreach (var choice in _presetChoices)
                    choice.IsSelected = ids.Contains(choice.Id, StringComparer.OrdinalIgnoreCase);

                await ApplySelectedPresetsAsync();
                await RescanAsync();
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            _modsError = "Не удалось загрузить каталог модов.\nПроверьте подключение и попробуйте снова.";
            SetEmptyText(_modsError);
        }
    }

    private async Task RescanAsync()
    {
        if (_catalog == null) return;

        _allMods = ModManager.Scan(_instance, _catalog);
        ModCompat.EvaluateAll(_allMods, _instance);
        BuildChoices();
        UpdateModList();

        if (UndoButton != null) UndoButton.IsEnabled = ModManager.HasUndo(_instance);

        await Task.CompletedTask;
    }

    private void BuildChoices()
    {
        var state = ModStateStore.Load(_instance);

        _presetChoices.Clear();
        foreach (var preset in _catalog!.Presets)
        {
            _presetChoices.Add(new ModChoice
            {
                Id = preset.Id,
                Name = string.IsNullOrWhiteSpace(preset.Name) ? preset.Id : preset.Name,
                IsSelected = state.ActivePresets.Any(p =>
                    string.Equals(p, preset.Id, StringComparison.OrdinalIgnoreCase)),
            });
        }

        PresetsPanel.Visibility = _presetChoices.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        _folderChoices.Clear();
        foreach (var folder in _catalog.Folders)
        {
            _folderChoices.Add(new ModChoice
            {
                Id = folder.Id,
                Name = string.IsNullOrWhiteSpace(folder.DisplayName) ? folder.Id : folder.DisplayName,
                IsSelected = _selectedFolders.Contains(folder.Id),
            });
        }

        _ready = true;
    }

    private void UpdateModList()
    {
        // По умолчанию показываем только установленные моды: каталог — в окне «Установить контент».
        IEnumerable<ModInfo> installed = _allMods.Where(m => m.IsInstalled);
        IEnumerable<ModInfo> list = installed;

        if (_selectedFolders.Count > 0)
        {
            list = list.Where(m =>
                m.FolderIds.Any(f => _selectedFolders.Contains(f)) ||
                m.FolderNames.Any(f => _selectedFolders.Contains(f)));
        }

        if (!string.IsNullOrEmpty(_search))
        {
            list = list.Where(m =>
                (m.Name ?? "").ToLowerInvariant().Contains(_search) ||
                (m.Description ?? "").ToLowerInvariant().Contains(_search));
        }

        if (_onlyCompatible)
            list = list.Where(m => m.IsCompatible);

        var filtered = list.ToList();
        ModsList.ItemsSource = filtered;

        int installedTotal = _allMods.Count(m => m.IsInstalled);
        int incompatible = _allMods.Count(m => m.IsInstalled && !m.IsCompatible);

        if (CompatFilter != null)
        {
            CompatFilter.Content = incompatible > 0
                ? $"Только совместимые · {installedTotal - incompatible}/{installedTotal}"
                : "Только совместимые";
            CompatFilter.IsEnabled = incompatible > 0;
            CompatFilter.ToolTip = installedTotal == 0
                ? "Пока нечего фильтровать — установленных модов нет"
                : incompatible == 0
                    ? "Все установленные моды подходят к этому инстансу"
                    : $"Не подходят к {_instance.McVersion} · {(_instance.Loader.Length == 0 ? "vanilla" : _instance.Loader)}: {incompatible}";
        }

        bool empty = filtered.Count == 0;
        SetEmptyText(_modsError ?? (installedTotal == 0
            ? "Моды пока не установлены.\nНажмите «Установить контент» — там официальные моды сайта и Modrinth."
            : _onlyCompatible && incompatible > 0
                ? $"Все {incompatible} установленных модов не совместимы с этим инстансом.\nСнимите фильтр «Только совместимые», чтобы увидеть их."
                : "По этому фильтру модов нет"));
        ModsEmptyText.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;

        if (EmptyInstallButton != null)
            EmptyInstallButton.Visibility = empty && installedTotal == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SetEmptyText(string text)
    {
        if (ModsEmptyText == null) return;
        ModsEmptyText.Text = text;
    }

    // --- Фильтры ---

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        _search = (SearchBox.Text ?? "").Trim().ToLowerInvariant();

        if (SearchPlaceholder != null)
            SearchPlaceholder.Visibility = string.IsNullOrEmpty(_search) ? Visibility.Visible : Visibility.Collapsed;

        if (_ready) UpdateModList();
    }

    private void Folder_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;

        _selectedFolders.Clear();
        foreach (var choice in _folderChoices.Where(c => c.IsSelected))
            _selectedFolders.Add(choice.Id);

        UpdateModList();
    }

    private void CompatFilter_Changed(object sender, RoutedEventArgs e)
    {
        _onlyCompatible = CompatFilter.IsChecked == true;
        if (_ready) UpdateModList();
    }


    // --- Пресеты ---

    private async void Preset_Click(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        await ApplySelectedPresetsAsync();
    }

    private async void Sync_Click(object sender, RoutedEventArgs e) => await ApplySelectedPresetsAsync();

    private async Task ApplySelectedPresetsAsync()
    {
        if (_applying || _catalog == null) return;

        var ids = _presetChoices.Where(c => c.IsSelected).Select(c => c.Id).ToList();

        _applying = true;
        PresetsList.IsEnabled = false;
        Notify(ids.Count == 0 ? "Пресеты сняты: выключаю лишние моды…" : "Синхронизирую моды…");

        try
        {
            var report = await ModManager.ApplyPresetsAsync(_instance, _catalog, ids);
            await RescanAsync();

            string message = "Моды: " + report.Summary();

            if (report.Warnings.Count > 0)
                message += " · " + string.Join("; ", report.Warnings.Take(2));

            Notify(message, error: report.HasFailures, details: report.Failed.Count > 0 ? string.Join(Environment.NewLine, report.Failed) : null);
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            Notify("Не удалось синхронизировать моды", true, ex.Message);
        }
        finally
        {
            _applying = false;
            PresetsList.IsEnabled = true;
        }
    }

    // --- Действия с отдельными модами ---

    private async void InstallMod_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement el || el.Tag is not ModInfo mod || _applying) return;

        bool enable = !mod.IsInstalled || mod.IsEnabled;

        if (!mod.IsCompatible)
        {
            var host = Window.GetWindow(this) as MainWindow;
            if (host != null)
            {
                bool ok = await host.ConfirmAsync("Мод не для этого инстанса",
                    $"«{mod.Name}»: {mod.CompatNote}.\nИнстанс «{_instance.Name}» — {_instance.McVersion} · {(_instance.Loader.Length == 0 ? "vanilla" : _instance.Loader)}.\n\nВсё равно установить?",
                    "Установить", "Отмена") == true;
                if (!ok) return;
            }
        }

        try
        {
            Notify($"{(mod.IsInstalled ? "Обновляю" : "Устанавливаю")} {mod.Name}…");
            await ModManager.InstallAsync(_instance, mod, enable);
            await RescanAsync();
            Notify($"{mod.Name}: {(mod.IsInstalled ? "готово" : "установлен")}");
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            Notify($"Ошибка мода {mod.Name}", true, ex.Message);
        }
    }

    private async void DeleteMod_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement el || el.Tag is not ModInfo mod) return;

        var host = Window.GetWindow(this) as MainWindow;

        if (mod.Required)
        {
            Notify($"«{mod.Name}» обязательный мод, его нельзя удалить", true);
            return;
        }

        if (host != null)
        {
            var answer = await host.ConfirmAsync("Удалить мод?",
                $"«{mod.Name}» будет удалён из инстанса «{_instance.Name}».", "Удалить", "Отмена", danger: true);
            if (answer != true) return;
        }

        try
        {
            ModManager.Delete(_instance, mod);
            await RescanAsync();
            Notify($"Мод «{mod.Name}» удалён");
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            Notify($"Не удалось удалить {mod.Name}", true, ex.Message);
        }
    }

    private async void ToggleMod_Checked(object sender, RoutedEventArgs e)
    {
        if (!_ready || _applying) return;
        if (sender is ToggleButton { Tag: ModInfo mod }) await SetEnabledAsync(mod, true);
    }

    private async void ToggleMod_Unchecked(object sender, RoutedEventArgs e)
    {
        if (!_ready || _applying) return;
        if (sender is ToggleButton { Tag: ModInfo mod }) await SetEnabledAsync(mod, false);
    }

    private async Task SetEnabledAsync(ModInfo mod, bool enable)
    {
        try
        {
            await ModManager.SetEnabledAsync(_instance, mod, enable);
            Notify($"{(enable ? "Включён" : "Выключен")} {mod.Name}");
        }
        catch (Exception ex)
        {
            Log.Info($"[Mods] {mod.Name}: {ex.Message}");
            Notify(ex.Message, true);
        }
        finally
        {
            await RescanAsync();
        }
    }

    private void AddLocal_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Добавить мод в инстанс",
            Filter = "Моды Minecraft (*.jar)|*.jar",
            Multiselect = true,
        };

        if (dialog.ShowDialog() != true) return;

        int added = 0;

        foreach (var file in dialog.FileNames)
        {
            try
            {
                ModManager.AddLocal(_instance, file);
                added++;
            }
            catch (Exception ex)
            {
                Log.Error(ex);
                Notify($"Не удалось добавить {Path.GetFileName(file)}", true, ex.Message);
            }
        }

        if (added > 0)
        {
            _ = RescanAsync();
            Notify(added == 1 ? "Локальный мод добавлен" : $"Добавлено модов: {added}");
        }
    }

    private void OpenModPage_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: ModInfo mod } || !mod.HasLink) return;

        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(mod.LinkUrl)
            {
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            Notify("Не удалось открыть ссылку в браузере", true, ex.Message);
        }
    }

    private async void Undo_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            UndoButton.IsEnabled = false;
            var report = await ModManager.UndoLastAsync(_instance);
            await RescanAsync();

            string text = report.Failed.Count > 0
                ? string.Join("; ", report.Failed)
                : report.Warnings.FirstOrDefault() ?? "Готово";

            Notify("Отмена: " + text, error: report.Failed.Count > 0);
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            Notify("Не удалось отменить изменения", true, ex.Message);
        }
    }

    private async void UpdateAll_Click(object sender, RoutedEventArgs e)    {
        if (_catalog == null || _applying) return;

        _applying = true;
        try
        {
            var report = await ModManager.UpdateAllAsync(_instance, _catalog);
            await RescanAsync();
            Notify("Обновление модов: " + report.Summary(), error: report.HasFailures);
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            Notify("Не удалось обновить моды", true, ex.Message);
        }
        finally
        {
            _applying = false;
        }
    }

    private void Notify(string text, bool error = false, string? details = null) =>
        (Window.GetWindow(this) as MainWindow)?.ShowNotification(text, error, details);

    // --- Миры ---

    private void LoadWorlds()
    {
        try
        {
            string dir = _instance.SavesDir;
            var worlds = new List<WorldRow>();

            if (Directory.Exists(dir))
            {
                foreach (var worldDir in Directory.GetDirectories(dir))
                {
                    string name = Path.GetFileName(worldDir);

                    // Отложенные при восстановлении копии («world.old-...») не показываем.
                    if (name.Contains(".old-", StringComparison.OrdinalIgnoreCase)) continue;

                    try
                    {
                        long bytes = Directory.EnumerateFiles(worldDir, "*", SearchOption.AllDirectories)
                            .Sum(f => new FileInfo(f).Length);

                        worlds.Add(new WorldRow
                        {
                            Name = name,
                            Path = worldDir,
                            SizeText = bytes >= 1024L * 1024 * 1024
                                ? $"{bytes / 1024.0 / 1024 / 1024:0.0} ГБ"
                                : $"{bytes / 1024.0 / 1024:0.0} МБ",
                        });
                    }
                    catch (Exception ex)
                    {
                        Log.Info($"[Instance] Мир {worldDir}: {ex.Message}");
                    }
                }
            }

            WorldsList.ItemsSource = worlds.OrderBy(w => w.Name).ToList();
            BackupsList.ItemsSource = WorldBackup.List(_instance);
        }
        catch (Exception ex)
        {
            Log.Error(ex);
        }
    }

    private sealed class WorldRow
    {
        public string Name { get; set; } = "";
        public string Path { get; set; } = "";
        public string SizeText { get; set; } = "";
    }

    private void RefreshWorlds_Click(object sender, RoutedEventArgs e) => LoadWorlds();

    private void OpenSaves_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(_instance.SavesDir);
            System.Diagnostics.Process.Start("explorer.exe", _instance.SavesDir);
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            Notify("Не удалось открыть папку миров", true, ex.Message);
        }
    }

    private void OpenWorld_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement el || el.Tag is not WorldRow world) return;

        try
        {
            if (Directory.Exists(world.Path))
                System.Diagnostics.Process.Start("explorer.exe", world.Path);
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            Notify("Не удалось открыть папку мира", true, ex.Message);
        }
    }

    private async void BackupWorld_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement el || el.Tag is not WorldRow world) return;

        try
        {
            Notify($"Делаю бэкап мира «{world.Name}»…");
            var backup = await WorldBackup.CreateAsync(_instance, world.Path);

            LoadWorlds();

            Notify(backup != null
                ? $"Бэкап мира «{world.Name}» создан ({backup.SizeText})"
                : $"Мир «{world.Name}» пуст или недоступен");
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            Notify($"Не удалось сделать бэкап мира «{world.Name}»", true, ex.Message);
        }
    }

    private async void BackupAllWorlds_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            BackupAllWorldsButton.IsEnabled = false;
            Notify("Делаю бэкапы всех миров…");

            var created = await WorldBackup.CreateAllAsync(_instance);
            LoadWorlds();

            Notify(created.Count == 0
                ? "Миров для бэкапа нет"
                : $"Создано бэкапов: {created.Count}");
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            Notify("Не удалось сделать бэкапы миров", true, ex.Message);
        }
        finally
        {
            BackupAllWorldsButton.IsEnabled = true;
        }
    }

    private async void RestoreBackup_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement el || el.Tag is not WorldBackupInfo backup) return;

        var host = Window.GetWindow(this) as MainWindow;

        if (host != null)
        {
            var answer = await host.ConfirmAsync("Восстановить мир?",
                $"Мир «{backup.WorldName}» из бэкапа {backup.WhenText} заменит текущий.\n" +
                "Текущая папка мира будет сохранена рядом как *.old-…",
                "Восстановить", "Отмена", danger: true);

            if (answer != true) return;
        }

        try
        {
            Notify($"Восстанавливаю «{backup.WorldName}»…");
            await WorldBackup.RestoreAsync(_instance, backup);
            LoadWorlds();
            Notify($"Мир «{backup.WorldName}» восстановлен");
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            Notify($"Не удалось восстановить «{backup.WorldName}»", true, ex.Message);
        }
    }

    private async void DeleteBackup_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement el || el.Tag is not WorldBackupInfo backup) return;

        var host = Window.GetWindow(this) as MainWindow;

        if (host != null)
        {
            var answer = await host.ConfirmAsync("Удалить бэкап?",
                $"Файл {backup.FileName} будет удалён.", "Удалить", "Отмена", danger: true);
            if (answer != true) return;
        }

        WorldBackup.DeleteBackup(backup);
        LoadWorlds();
        Notify("Бэкап удалён");
    }

    private async void DeleteWorld_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement el || el.Tag is not WorldRow world) return;

        var host = Window.GetWindow(this) as MainWindow;

        if (host != null)
        {
            var answer = await host.ConfirmAsync("Удалить мир?",
                $"Мир «{world.Name}» будет перемещён в backups\\deleted-worlds инстанса — его можно вернуть.",
                "Удалить", "Отмена", danger: true);
            if (answer != true) return;
        }

        var target = WorldBackup.MoveWorldToTrash(_instance, world.Path);
        LoadWorlds();

        Notify(target != null
            ? $"Мир «{world.Name}» перемещён в {target}"
            : $"Не удалось удалить мир «{world.Name}»", error: target == null);
    }

    // --- Ресурспаки и шейдеры ---

    private bool _packsLoading;

    private void LoadPacks()
    {
        _packsLoading = true;
        try
        {
            var resourcePacks = PackStore.List(_instance.ResourcePacksDir, "resourcepacks");
            ResourcePacksList.ItemsSource = resourcePacks;
            ResourcePacksEmpty.Visibility = resourcePacks.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            var shaders = PackStore.List(_instance.ShaderPacksDir, "shaderpacks");
            ShaderPacksList.ItemsSource = shaders;
            ShaderPacksEmpty.Visibility = shaders.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        catch (Exception ex)
        {
            Log.Error(ex);
        }
        finally
        {
            _packsLoading = false;
        }
    }

    private void RefreshPacks_Click(object sender, RoutedEventArgs e) => LoadPacks();

    private void AddResourcePack_Click(object sender, RoutedEventArgs e) =>
        AddPack(_instance.ResourcePacksDir, "resourcepacks", "ресурспак");

    private void AddShaderPack_Click(object sender, RoutedEventArgs e) =>
        AddPack(_instance.ShaderPacksDir, "shaderpacks", "шейдер");

    private void AddPack(string dir, string kind, string label)
    {
        var dialog = new OpenFileDialog
        {
            Title = $"Добавить {label}",
            Filter = "Архив Minecraft (*.zip)|*.zip",
            Multiselect = true,
        };

        if (dialog.ShowDialog() != true) return;

        int added = 0;
        foreach (var file in dialog.FileNames)
        {
            if (PackStore.AddFile(dir, file, kind) != null) added++;
        }

        LoadPacks();

        Notify(added == 0
            ? $"Не удалось добавить {label}"
            : added == 1 ? $"{char.ToUpperInvariant(label[0]) + label[1..]} добавлен" : $"Добавлено: {added}",
            error: added == 0);
    }

    private void ResourcePack_Toggled(object sender, RoutedEventArgs e) => TogglePack(sender);

    private void ShaderPack_Toggled(object sender, RoutedEventArgs e) => TogglePack(sender);

    private void TogglePack(object sender)
    {
        // При заполнении списка WPF выставляет IsChecked сам — не считаем это действием пользователя.
        if (_packsLoading) return;
        if (sender is not ToggleButton toggle || toggle.Tag is not PackItem item) return;

        bool enable = toggle.IsChecked == true;

        if (PackStore.SetEnabled(item, enable))
            Notify($"«{item.Name}» {(enable ? "включён" : "выключен")}");
        else
            Notify($"Не удалось изменить «{item.Name}»", true);

        LoadPacks();
    }

    private async void DeletePack_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement el || el.Tag is not PackItem item) return;

        var host = Window.GetWindow(this) as MainWindow;
        if (host != null)
        {
            bool ok = await host.ConfirmAsync("Убрать из инстанса?",
                $"«{item.Name}» будет перемещён в backups\\deleted-{item.Kind} инстанса — его можно вернуть.",
                "Убрать", "Отмена", danger: true) == true;
            if (!ok) return;
        }

        bool deleted = PackStore.Delete(_instance, item, string.IsNullOrEmpty(item.Kind) ? "packs" : item.Kind);
        LoadPacks();
        Notify(deleted ? $"«{item.Name}» убран" : $"Не удалось убрать «{item.Name}»", error: !deleted);
    }

    private void OpenResourcePacks_Click(object sender, RoutedEventArgs e) =>
        OpenPackFolder(_instance.ResourcePacksDir, "ресурспаков");

    private void OpenShaderPacks_Click(object sender, RoutedEventArgs e) =>
        OpenPackFolder(_instance.ShaderPacksDir, "шейдеров");

    private void OpenPackFolder(string dir, string label)
    {
        try
        {
            Directory.CreateDirectory(dir);
            System.Diagnostics.Process.Start("explorer.exe", dir);
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            Notify($"Не удалось открыть папку {label}", true, ex.Message);
        }
    }

    // --- Логи и прочее ---

    private void LoadLogs()
    {
        try
        {
            if (File.Exists(_instance.LastLogPath))
                LogTextBox.Text = File.ReadAllText(_instance.LastLogPath);
            else
                LogTextBox.Text = "Логов пока нет. Запустите игру, чтобы они появились.";
        }
        catch (Exception ex) { LogTextBox.Text = "Ошибка чтения лога: " + ex.Message; }
    }

    private void RefreshLogs_Click(object sender, RoutedEventArgs e) => LoadLogs();
    private void Back_Click(object sender, RoutedEventArgs e) => BackRequested?.Invoke();
    private void Play_Click(object sender, RoutedEventArgs e) => PlayRequested?.Invoke(_instance);

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(_instance.Dir);
            System.Diagnostics.Process.Start("explorer.exe", _instance.Dir);
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            Notify("Не удалось открыть папку инстанса", true, ex.Message);
        }
    }

    private void InstallContent_Click(object sender, RoutedEventArgs e)
    {
        // Открываем каталог: моды сайта и Modrinth.
        var host = Window.GetWindow(this) as MainWindow;
        if (host == null) return;

        var view = new ContentBrowserView(_instance, _api, _catalog);
        view.CloseRequested += host.CloseModal;
        view.ContentChanged += () => Dispatcher.InvokeAsync(async () =>
        {
            if (_catalog != null) await RescanAsync();
            LoadPacks();
        });

        host.ShowModal(view);
    }

    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        var modal = new InstanceSettingsView(_instance, _cfg);
        modal.CloseRequested += () => (Window.GetWindow(this) as MainWindow)?.CloseModal();
        (Window.GetWindow(this) as MainWindow)?.ShowModal(modal);
    }
}
