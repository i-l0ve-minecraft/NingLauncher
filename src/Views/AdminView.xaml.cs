using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using NingLauncher.Models;
using NingLauncher.Services;

namespace NingLauncher.Views;

public partial class AdminView : UserControl
{
    private readonly ApiClient _api;
    private NoticeAdminView? _noticeAdmin;
    public event Action<string, string>? ErrorOccurred;

    private MainWindow? Host => Window.GetWindow(this) as MainWindow;
    private void Notify(string text) => Host?.ShowNotification(text);
    private void NotifyError(string text, string? details = null) => Host?.ShowNotification(text, true, details);
    private Task<bool?> Confirm(string title, string message) =>
        Host?.ConfirmAsync(title, message, "Да", "Отмена") ?? Task.FromResult<bool?>(false);

    private List<RewardItem> _rewards = new();
    private List<TagItem> _tags = new();
    private List<CosmeticItem> _cosmetics = new();

    // --- Моды официального каталога ---
    private readonly ObservableCollection<AdminModRow> _adminMods = new();
    private List<AdminModRow> _allAdminMods = new();
    private List<AdminFolderOption> _adminFolders = new();
    private AdminModRow? _selectedMod;
    private bool _loadingMods;

    public AdminView(ApiClient api)
    {
        InitializeComponent();
        _api = api;
        _noticeAdmin = new NoticeAdminView(api);
        AdminTabs.Items.Add(new TabItem { Header = "Уведомления", Content = _noticeAdmin });
        _noticeAdmin.SetEditing(AdminModeToggle.IsChecked == true);

        AdminModsList.ItemsSource = _adminMods;

        Loaded += async (_, _) =>
        {
            await LoadDataAsync();
            await LoadAdminModsAsync();

            // Отладка скриншотов: NINGLAUNCHER_ADMIN_TAB=4 — открыть нужную вкладку.
            if (int.TryParse(Environment.GetEnvironmentVariable("NINGLAUNCHER_ADMIN_TAB"), out int tab) &&
                AdminTabs.Items.Count > 0)
            {
                AdminTabs.SelectedIndex = Math.Clamp(tab, 0, AdminTabs.Items.Count - 1);
            }

            // Отладка: NINGLAUNCHER_ADMIN_SELECT=<id> — выбрать мод в списке.
            var selectId = Environment.GetEnvironmentVariable("NINGLAUNCHER_ADMIN_SELECT");
            if (!string.IsNullOrWhiteSpace(selectId))
            {
                var pick = _allAdminMods.FirstOrDefault(m =>
                    string.Equals(m.Id, selectId, StringComparison.OrdinalIgnoreCase));
                if (pick != null)
                {
                    AdminModsList.SelectedItem = pick;
                    FillAdminModForm(pick);
                }
            }

            // Отладка: NINGLAUNCHER_ADMIN_MODRINTH_PICK=1 — сразу открыть выбор мода на Modrinth.
            if (Environment.GetEnvironmentVariable("NINGLAUNCHER_ADMIN_MODRINTH_PICK") == "1")
            {
                _ = Dispatcher.BeginInvoke(new Action(() => AdminModrinthPick_Click(this, new RoutedEventArgs())),
                    System.Windows.Threading.DispatcherPriority.Background);
            }

            // Отладка: NINGLAUNCHER_ADMIN_MODS_TEST=save — заполнить форму и сохранить.
            if (Environment.GetEnvironmentVariable("NINGLAUNCHER_ADMIN_MODS_TEST") == "save")
            {
                AdminNewMod_Click(this, new RoutedEventArgs());
                AdminModNameBox.Text = "Тестовый Modrinth-мод";
                SelectComboByTag(AdminSourceCombo, "modrinth");
                AdminModrinthBox.Text = "sodium";
                AdminSaveMod_Click(this, new RoutedEventArgs());
            }

            // Отладка: edit404 — редактирование несуществующего мода (PUT 404 → должен создаться заново).
            if (Environment.GetEnvironmentVariable("NINGLAUNCHER_ADMIN_MODS_TEST") == "edit404")
            {
                var first = _allAdminMods.FirstOrDefault();
                if (first != null)
                {
                    AdminModsList.SelectedItem = first;
                    FillAdminModForm(first);
                    AdminModNameBox.Text = "Armor poser";
                    SelectComboByTag(AdminSourceCombo, "modrinth");
                    AdminModrinthBox.Text = "armor-poser";
                    AdminSaveMod_Click(this, new RoutedEventArgs());
                }
            }
        };
    }

    private sealed class StatCard
    {
        public string Title { get; init; } = "";
        public string Value { get; init; } = "";
    }

    // --- Статистика клиентов ---

    private async System.Threading.Tasks.Task LoadTelemetryAsync()
    {
        // Отладка интерфейса без сервера: NINGLAUNCHER_STATS_JSON=<папка с summary.json,
        // players.json и errors.json>.
        var fakeDir = Environment.GetEnvironmentVariable("NINGLAUNCHER_STATS_JSON");

        try
        {
            TelemetrySummary summary;
            List<TelemetryPlayer> players;
            List<TelemetryError> errors;

            if (!string.IsNullOrWhiteSpace(fakeDir) && Directory.Exists(fakeDir))
            {
                var json = new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true };
                summary = System.Text.Json.JsonSerializer.Deserialize<TelemetrySummary>(
                              File.ReadAllText(Path.Combine(fakeDir, "summary.json")), json) ?? new TelemetrySummary();
                players = System.Text.Json.JsonSerializer.Deserialize<List<TelemetryPlayer>>(
                              File.ReadAllText(Path.Combine(fakeDir, "players.json")), json) ?? new();
                errors = System.Text.Json.JsonSerializer.Deserialize<List<TelemetryError>>(
                              File.ReadAllText(Path.Combine(fakeDir, "errors.json")), json) ?? new();
            }
            else
            {
                summary = await _api.GetAsync<TelemetrySummary>("admin/telemetry/summary");
                players = await _api.GetAsync<List<TelemetryPlayer>>("admin/telemetry/players");
                errors = await _api.GetAsync<List<TelemetryError>>("admin/telemetry/errors");
            }

            StatsCards.ItemsSource = new List<StatCard>
            {
                new() { Title = "Скачали установщик", Value = summary.InstallsText },
                new() { Title = "Первый запуск", Value = summary.FirstRunsText },
                new() { Title = "Установок лаунчера", Value = summary.ClientsText },
                new() { Title = "Игроков", Value = summary.PlayersText },
                new() { Title = "Запусков лаунчера", Value = summary.LauncherStartsText },
                new() { Title = "Запусков игры", Value = summary.GameSessionsText },
                new() { Title = "Всего в игре", Value = summary.PlaytimeText },
                new() { Title = "Ошибок", Value = summary.ErrorsText },
                new() { Title = "Последний запуск", Value = summary.LastLaunchText },
            };

            StatsPlayersList.ItemsSource = players;
            StatsPlayersEmpty.Visibility = players.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            StatsErrorsList.ItemsSource = errors;
            StatsErrorsEmpty.Visibility = errors.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            StatsStatusText.Text = $"Обновлено в {DateTime.Now:HH:mm}. Игроков в списке: {players.Count}, " +
                                   $"ошибок: {errors.Count}.";
        }
        catch (ApiException ex) when (ex.StatusCode is 403 or 404 or 405 or 501)
        {
            StatsStatusText.Text = "Сервер пока не отдаёт статистику. Нужны эндпоинты " +
                                   "admin/telemetry/summary, admin/telemetry/players и admin/telemetry/errors " +
                                   $"(ответ {ex.StatusCode}).";
        }
        catch (Exception ex)
        {
            StatsStatusText.Text = "Не удалось загрузить статистику: " + ex.Message;
            Log.Info("[AdminView] Телеметрия: " + ex.Message);
        }
    }

    private async void RefreshStats_Click(object sender, RoutedEventArgs e) => await LoadTelemetryAsync();

    private async System.Threading.Tasks.Task LoadDataAsync()
    {
        // Статистика не зависит от остальных админ-запросов — грузим её первой.
        await LoadTelemetryAsync();

        try
        {
            // Загружаем заявки
            var apps = await _api.GetAsync<List<AdminApplication>>("admin/applications?status=pending");
            ApplicationsList.ItemsSource = apps;

            // Загружаем списки для выпадающих меню
            _rewards = await _api.GetAsync<List<RewardItem>>("rewards");
            _tags = await _api.GetAsync<List<TagItem>>("tags");
            _cosmetics = await _api.GetAsync<List<CosmeticItem>>("cosmetics/items");
        }
        catch (Exception ex)
        {
            Log.Info($"[AdminView] Ошибка загрузки данных: {ex.Message}");
        }
    }

    // Блокировка кнопок при выключении тумблера
    private void AdminMode_Changed(object sender, RoutedEventArgs e)
    {
        bool isEnabled = AdminModeToggle.IsChecked == true;
        _noticeAdmin?.SetEditing(isEnabled);

        UpdateStatusBtn.IsEnabled = isEnabled;
        ApplyActionBtn.IsEnabled = isEnabled;
        AddPlayerBtn.IsEnabled = isEnabled;
        DeletePlayerBtn.IsEnabled = isEnabled;
        CreateRewardBtn.IsEnabled = isEnabled;
        CreateTagBtn.IsEnabled = isEnabled;
        CreateNewsBtn.IsEnabled = isEnabled;

        AdminNewModBtn.IsEnabled = isEnabled;
        AdminAddFromModrinthBtn.IsEnabled = isEnabled;
        AdminDeleteModBtn.IsEnabled = isEnabled;
        AdminSaveModBtn.IsEnabled = isEnabled;
        AdminUploadJarBtn.IsEnabled = isEnabled;
        AdminUploadIconBtn.IsEnabled = isEnabled;
        AdminRemoveJarBtn.IsEnabled = isEnabled;
        AdminRemoveIconBtn.IsEnabled = isEnabled;
        AdminModrinthPickBtn.IsEnabled = isEnabled;
    }

    // --- Вкладка 1: Статус и Заявки ---
    private async void UpdateStatus_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var text = StatusTextBox.Text.Trim();
            int.TryParse(StatusTimerBox.Text, out int minutes);
            long until = minutes > 0 ? DateTimeOffset.UtcNow.AddMinutes(minutes).ToUnixTimeMilliseconds() : 0;

            await _api.PostAsync("admin/status", new { text, until });
            Notify("Статус обновлён");
        }
        catch (Exception ex) { ErrorOccurred?.Invoke("Ошибка статуса", ex.Message); }
    }

    private async void ApproveApp_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is AdminApplication app)
        {
            try { await _api.PostAsync($"admin/applications/{app.Id}/approve", new { }); await LoadDataAsync(); }
            catch (Exception ex) { ErrorOccurred?.Invoke("Ошибка", ex.Message); }
        }
    }

    private async void RejectApp_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is AdminApplication app)
        {
            try { await _api.PostAsync($"admin/applications/{app.Id}/reject", new { }); await LoadDataAsync(); }
            catch (Exception ex) { ErrorOccurred?.Invoke("Ошибка", ex.Message); }
        }
    }

    // --- Вкладка 2: Игроки ---
    private void ActionCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var tag = (ActionCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString();
        ActionValueCombo.ItemsSource = null;

        if (tag == "reward")
        {
            ActionValueCombo.ItemsSource = _rewards;
            ActionValueCombo.DisplayMemberPath = "Name";
            ActionValueCombo.SelectedValuePath = "Id";
        }
        else if (tag == "tag")
        {
            ActionValueCombo.ItemsSource = _tags;
            ActionValueCombo.DisplayMemberPath = "Name";
            ActionValueCombo.SelectedValuePath = "Id";
        }
        else if (tag == "cosmetic")
        {
            ActionValueCombo.ItemsSource = _cosmetics;
            ActionValueCombo.DisplayMemberPath = "Name";
            ActionValueCombo.SelectedValuePath = "Id";
        }
    }

    private async void ApplyAction_Click(object sender, RoutedEventArgs e)
    {
        var nick = PlayerNickBox.Text.Trim();
        var tag = (ActionCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString();

        if (string.IsNullOrEmpty(nick) || ActionValueCombo.SelectedValue == null)
        {
            NotifyError("Выберите игрока и значение.");
            return;
        }

        var valueId = ActionValueCombo.SelectedValue.ToString();

        try
        {
            if (tag == "reward")
                await _api.PostAsync($"admin/players/{nick}/rewards", new { rewardId = valueId });
            else if (tag == "tag")
                await _api.PostAsync($"admin/players/{nick}/tags", new { tagId = valueId });
            else if (tag == "cosmetic")
                await _api.PostAsync($"admin/players/{nick}/cosmetics", new { type = "glow", itemId = valueId });

            Notify("Действие выполнено!");
        }
        catch (Exception ex) { ErrorOccurred?.Invoke("Ошибка действия", ex.Message); }
    }

    private async void AddPlayer_Click(object sender, RoutedEventArgs e)
    {
        var nick = NewPlayerNickBox.Text.Trim();
        if (string.IsNullOrEmpty(nick)) return;
        try { await _api.PostAsync("admin/players", new { nick }); Notify("Игрок добавлен!"); }
        catch (Exception ex) { ErrorOccurred?.Invoke("Ошибка", ex.Message); }
    }

    private async void DeletePlayer_Click(object sender, RoutedEventArgs e)
    {
        var nick = NewPlayerNickBox.Text.Trim();
        if (string.IsNullOrEmpty(nick)) return;
        if (await Confirm("Удаление игрока", $"Удалить {nick}?") != true) return;

        try
        {
            var path = $"admin/players/{Uri.EscapeDataString(nick)}";
            try
            {
                await _api.DeleteAsync(path);
            }
            catch (ApiException ex) when (ex.StatusCode == 404 || ex.StatusCode == 405)
            {
                // Старые сборки сервера умели удалять только через POST.
                await _api.PostAsync(path, new { });
            }

            Notify("Игрок удален!");
        }
        catch (Exception ex) { ErrorOccurred?.Invoke("Ошибка", ex.Message); }
    }

    // --- Вкладка «Моды» ---

    private async void RefreshAdminMods_Click(object sender, RoutedEventArgs e) => await LoadAdminModsAsync();

    private async System.Threading.Tasks.Task LoadAdminModsAsync()
    {
        try
        {
            var mods = await _api.GetAsync<List<AdminModRow>>("admin/mods");
            _allAdminMods = mods ?? new List<AdminModRow>();

            // Папки: id + человекочитаемое имя (если есть).
            var folders = _allAdminMods
                .Where(m => !string.IsNullOrWhiteSpace(m.FolderId))
                .GroupBy(m => m.FolderId, StringComparer.OrdinalIgnoreCase)
                .Select(g => new AdminFolderOption
                {
                    Id = g.Key,
                    Name = g.Select(x => x.FolderName).FirstOrDefault(x => !string.IsNullOrWhiteSpace(x)) ?? g.Key,
                })
                .OrderBy(f => f.Name)
                .ToList();

            // Папки могли ещё не появиться в модах — добавляем известные по ответу.
            if (folders.Count == 0)
                folders.Add(new AdminFolderOption { Id = "gameplay", Name = "gameplay" });

            _adminFolders = folders;
            AdminFolderCombo.ItemsSource = _adminFolders;

            ApplyAdminModFilter();
            AdminModsStatus.Text = _allAdminMods.Count == 0
                ? "В каталоге пока нет модов — нажмите «Новый мод»."
                : $"Модов в каталоге: {_allAdminMods.Count}";

            // При первом открытии готовим пустую форму, чтобы в списках были выбраны значения.
            if (_selectedMod == null && string.IsNullOrWhiteSpace(AdminModNameBox.Text))
                AdminNewMod_Click(this, new RoutedEventArgs());
        }
        catch (ApiException ex) when (ex.StatusCode is 401 or 403)
        {
            AdminModsEmpty.Text = "Нужны права администратора: перезайдите под админ-аккаунтом.";
            AdminModsEmpty.Visibility = Visibility.Visible;
            AdminModsStatus.Text = "Нет доступа к каталогу (" + ex.StatusCode + ")";
        }
        catch (Exception ex)
        {
            Log.Info("[Admin] Моды: " + ex.Message);
            AdminModsEmpty.Text = "Не удалось загрузить каталог: " + ex.Message;
            AdminModsEmpty.Visibility = Visibility.Visible;
            AdminModsStatus.Text = "Ошибка загрузки каталога";
        }
    }

    private void ApplyAdminModFilter()
    {
        string query = (AdminModsSearch.Text ?? "").Trim().ToLowerInvariant();

        _loadingMods = true;
        _adminMods.Clear();

        foreach (var mod in _allAdminMods)
        {
            if (query.Length > 0 &&
                !(mod.Name ?? "").ToLowerInvariant().Contains(query) &&
                !(mod.Id ?? "").ToLowerInvariant().Contains(query))
                continue;

            _adminMods.Add(mod);
        }

        _loadingMods = false;

        AdminModsEmpty.Visibility = _adminMods.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_adminMods.Count == 0)
            AdminModsEmpty.Text = query.Length > 0 ? "По этому запросу ничего нет" : "Каталог пуст";
    }

    private void AdminModsSearch_TextChanged(object sender, TextChangedEventArgs e) => ApplyAdminModFilter();

    private void AdminModsList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingMods) return;
        if (AdminModsList.SelectedItem is AdminModRow mod) FillAdminModForm(mod);
    }

    private void FillAdminModForm(AdminModRow mod)
    {
        _selectedMod = mod;

        AdminModEditorTitle.Text = "Редактор мода";
        AdminModNameBox.Text = mod.Name;
        AdminModIdBox.Text = mod.Id;
        AdminModIdBox.IsReadOnly = true;
        AdminModVersionBox.Text = mod.Version;
        AdminModMcBox.Text = mod.McVersion;
        AdminModUrlBox.Text = mod.DownloadUrl;
        AdminModDescBox.Text = mod.Description;
        AdminEnabledDefaultCheck.IsChecked = mod.EnabledByDefault;
        AdminRequiredCheck.IsChecked = mod.Required;
        AdminModrinthBox.Text = mod.Modrinth;

        SelectComboByTag(AdminLoaderCombo, string.IsNullOrWhiteSpace(mod.Loader) ? "fabric" : mod.Loader);
        SelectComboByTag(AdminSourceCombo,
            string.Equals(mod.Source, "modrinth", StringComparison.OrdinalIgnoreCase) ||
            !string.IsNullOrWhiteSpace(mod.Modrinth)
                ? "modrinth"
                : "site");

        SelectFolder(mod.FolderId);

        AdminModFileInfo.Text = mod.FileInfo + (string.IsNullOrWhiteSpace(mod.Sha256) ? "" : $"  ·  sha256 {mod.Sha256[..Math.Min(12, mod.Sha256.Length)]}…");
        AdminModIconPreview.Source = LoadAdminImage(mod.IconUrl);

        AdminModsStatus.Text = $"Выбран: {mod.Name} ({mod.Id})";
    }

    private void SelectFolder(string folderId)
    {
        var match = _adminFolders.FirstOrDefault(f =>
            string.Equals(f.Id, folderId, StringComparison.OrdinalIgnoreCase));

        if (match != null)
        {
            AdminFolderCombo.SelectedItem = match;
        }
        else AdminFolderCombo.Text = folderId ?? "";

        AdminFolderNewBox.Text = "";
    }

    private static void SelectComboByTag(ComboBox combo, string tag)
    {
        foreach (var item in combo.Items)
        {
            if (item is ComboBoxItem ci && string.Equals(ci.Tag?.ToString(), tag, StringComparison.OrdinalIgnoreCase))
            {
                combo.SelectedItem = ci;
                return;
            }
        }

        combo.SelectedIndex = 0;
    }

    private static string ComboTag(ComboBox combo) =>
        (combo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "";

    private void AdminNewMod_Click(object sender, RoutedEventArgs e)
    {
        _selectedMod = null;
        AdminModsList.SelectedItem = null;

        AdminModEditorTitle.Text = "Новый мод";
        AdminModNameBox.Text = "";
        AdminModIdBox.Text = "";
        AdminModIdBox.IsReadOnly = false;
        AdminModVersionBox.Text = "";
        AdminModMcBox.Text = "";
        AdminModUrlBox.Text = "";
        AdminModDescBox.Text = "";
        AdminModrinthBox.Text = "";
        AdminEnabledDefaultCheck.IsChecked = false;
        AdminRequiredCheck.IsChecked = false;
        AdminModFileInfo.Text = "Файл не выбран";
        AdminModIconPreview.Source = null;

        SelectComboByTag(AdminLoaderCombo, "fabric");
        SelectComboByTag(AdminSourceCombo, "site");
        if (AdminFolderCombo.Items.Count > 0) AdminFolderCombo.SelectedIndex = 0;
        AdminFolderNewBox.Text = "";

        AdminModsStatus.Text = "Заполните поля и нажмите «Сохранить мод»";
    }

    private async void AdminSaveMod_Click(object sender, RoutedEventArgs e)
    {
        string name = AdminModNameBox.Text.Trim();
        if (name.Length == 0)
        {
            NotifyError("Укажите название мода");
            return;
        }

        string source = ComboTag(AdminSourceCombo);
        string modrinth = AdminModrinthBox.Text.Trim();

        if (source == "modrinth" && modrinth.Length == 0)
        {
            NotifyError("Укажите проект Modrinth (slug или id)");
            return;
        }

        string folderId = AdminFolderNewBox.Text.Trim();
        if (folderId.Length == 0)
            folderId = (AdminFolderCombo.SelectedItem as AdminFolderOption)?.Id ?? AdminFolderCombo.Text.Trim();
        if (folderId.Length == 0) folderId = "gameplay";

        var body = new
        {
            id = AdminModIdBox.Text.Trim(),
            folderId,
            name,
            desc = AdminModDescBox.Text.Trim(),
            version = AdminModVersionBox.Text.Trim(),
            mcVersion = AdminModMcBox.Text.Trim(),
            loader = ComboTag(AdminLoaderCombo),
            enabledByDefault = AdminEnabledDefaultCheck.IsChecked == true,
            required = AdminRequiredCheck.IsChecked == true,
            source,
            modrinth,
            downloadUrl = AdminModUrlBox.Text.Trim(),
            url = "",
        };

        try
        {
            AdminSaveModBtn.IsEnabled = false;

            bool created = _selectedMod == null;

            if (created)
            {
                await _api.PostAsync("admin/mods", body);
            }
            else
            {
                try
                {
                    await _api.PutAsync($"admin/mods/{Uri.EscapeDataString(_selectedMod!.Id)}", body);
                }
                catch (ApiException ex) when (ex.StatusCode == 404)
                {
                    // Мод успели удалить/переименовать в каталоге — добавляем как новый,
                    // иначе администратор теряет заполненную форму.
                    await _api.PostAsync("admin/mods", body);
                    created = true;
                }
            }

            Notify(created ? "Мод добавлен в каталог" : "Мод сохранён");
            await LoadAdminModsAsync();

            var saved = _allAdminMods.FirstOrDefault(m =>
                string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase));

            if (saved != null)
            {
                AdminModsList.SelectedItem = saved;
                FillAdminModForm(saved);
            }
        }
        catch (ApiException ex)
        {
            NotifyError("Не удалось сохранить мод: " + ex.Message);
        }
        catch (Exception ex)
        {
            Log.Info("[Admin] Сохранение мода: " + ex.Message);
            NotifyError("Не удалось сохранить мод", ex.Message);
        }
        finally
        {
            AdminSaveModBtn.IsEnabled = AdminModeToggle.IsChecked == true;
        }
    }

    private async void AdminDeleteMod_Click(object sender, RoutedEventArgs e)
    {
        var mod = _selectedMod ?? AdminModsList.SelectedItem as AdminModRow;
        if (mod == null)
        {
            NotifyError("Выберите мод в списке");
            return;
        }

        if (await Confirm("Удалить мод?", $"«{mod.Name}» будет удалён из каталога, его jar и иконка — с сервера.")
            != true)
            return;

        try
        {
            await _api.DeleteAsync($"admin/mods/{Uri.EscapeDataString(mod.Id)}");
            Notify("Мод удалён из каталога");
            _selectedMod = null;
            AdminNewMod_Click(this, new RoutedEventArgs());
            await LoadAdminModsAsync();
        }
        catch (Exception ex)
        {
            NotifyError("Не удалось удалить мод", ex.Message);
        }
    }

    private async void AdminUploadJar_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedMod == null)
        {
            NotifyError("Сначала сохраните мод, затем загрузите .jar");
            return;
        }

        var dialog = new OpenFileDialog
        {
            Title = "Загрузить .jar мода",
            Filter = "Моды Minecraft (*.jar)|*.jar",
        };

        if (dialog.ShowDialog() != true) return;

        try
        {
            AdminUploadJarBtn.IsEnabled = false;
            byte[] bytes = await File.ReadAllBytesAsync(dialog.FileName);
            string dataUrl = "data:application/java-archive;base64," + Convert.ToBase64String(bytes);

            await _api.PostAsync($"admin/mods/{Uri.EscapeDataString(_selectedMod.Id)}/jar", new { file = dataUrl });

            Notify($"Файл загружен: {Path.GetFileName(dialog.FileName)}");
            await LoadAdminModsAsync();
            SelectModById(_selectedMod.Id);
        }
        catch (Exception ex)
        {
            NotifyError("Не удалось загрузить jar", ex.Message);
        }
        finally
        {
            AdminUploadJarBtn.IsEnabled = AdminModeToggle.IsChecked == true;
        }
    }

    private async void AdminUploadIcon_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedMod == null)
        {
            NotifyError("Сначала сохраните мод, затем загрузите иконку");
            return;
        }

        var dialog = new OpenFileDialog
        {
            Title = "Иконка мода",
            Filter = "Картинки (*.png;*.jpg;*.jpeg;*.gif;*.webp)|*.png;*.jpg;*.jpeg;*.gif;*.webp",
        };

        if (dialog.ShowDialog() != true) return;

        try
        {
            byte[] bytes = await File.ReadAllBytesAsync(dialog.FileName);
            string ext = Path.GetExtension(dialog.FileName).TrimStart('.').ToLowerInvariant();
            string mime = ext is "jpg" or "jpeg" ? "jpeg" : ext;

            await _api.PostAsync($"admin/mods/{Uri.EscapeDataString(_selectedMod.Id)}/icon",
                new { image = $"data:image/{mime};base64,{Convert.ToBase64String(bytes)}" });

            Notify("Иконка загружена");
            await LoadAdminModsAsync();
            SelectModById(_selectedMod.Id);
        }
        catch (Exception ex)
        {
            NotifyError("Не удалось загрузить иконку", ex.Message);
        }
    }

    private async void AdminRemoveJar_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedMod == null) return;

        try
        {
            await _api.PutAsync($"admin/mods/{Uri.EscapeDataString(_selectedMod.Id)}", new { removeJar = true });
            Notify("Файл мода удалён с сервера");
            await LoadAdminModsAsync();
            SelectModById(_selectedMod.Id);
        }
        catch (Exception ex) { NotifyError("Не удалось убрать jar", ex.Message); }
    }

    private async void AdminRemoveIcon_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedMod == null) return;

        try
        {
            await _api.PutAsync($"admin/mods/{Uri.EscapeDataString(_selectedMod.Id)}", new { removeIcon = true });
            Notify("Иконка удалена");
            await LoadAdminModsAsync();
            SelectModById(_selectedMod.Id);
        }
        catch (Exception ex) { NotifyError("Не удалось убрать иконку", ex.Message); }
    }

    private void SelectModById(string id)
    {
        var mod = _allAdminMods.FirstOrDefault(m =>
            string.Equals(m.Id, id, StringComparison.OrdinalIgnoreCase));

        if (mod == null) return;

        AdminModsList.SelectedItem = mod;
        FillAdminModForm(mod);
    }

    private void AdminModrinthPick_Click(object sender, RoutedEventArgs e) => OpenModrinthPicker();

    /// <summary>Добавить новый мод из Modrinth: форма очищается, затем выбор проекта.</summary>
    private void AdminAddFromModrinth_Click(object sender, RoutedEventArgs e)
    {
        AdminNewMod_Click(this, new RoutedEventArgs());
        OpenModrinthPicker();
    }

    private void OpenModrinthPicker()
    {
        var picker = new ModrinthPickerView();

        picker.CloseRequested += () => Host?.CloseModal();
        picker.Selected += project =>
        {
            SelectComboByTag(AdminSourceCombo, "modrinth");
            AdminModrinthBox.Text = string.IsNullOrWhiteSpace(project.Slug) ? project.Id : project.Slug;

            if (string.IsNullOrWhiteSpace(AdminModNameBox.Text) || _selectedMod == null)
                AdminModNameBox.Text = project.Title;

            if (string.IsNullOrWhiteSpace(AdminModDescBox.Text) || _selectedMod == null)
                AdminModDescBox.Text = project.Description;

            // Новый мод: id оставляем пустым — сервер сгенерирует сам.
            if (_selectedMod == null) AdminModIdBox.Text = "";

            var category = project.Categories.FirstOrDefault(c =>
                c is "fabric" or "quilt" or "forge" or "neoforge");
            if (category != null) SelectComboByTag(AdminLoaderCombo, category);

            AdminModsStatus.Text = _selectedMod == null
                ? $"Новый мод из Modrinth: «{project.Title}». Нажмите «Сохранить мод»."
                : $"Выбран Modrinth-проект «{project.Title}». Нажмите «Сохранить мод».";
        };

        Host?.ShowModal(picker);
    }

    private void AdminSource_Changed(object sender, SelectionChangedEventArgs e)
    {
        // Поле Modrinth нужно только для источника Modrinth, но оставляем его видимым,
        // чтобы можно было поправить slug даже у старой записи.
        if (AdminModrinthPanel == null) return;
        AdminModrinthPanel.Opacity = ComboTag(AdminSourceCombo) == "modrinth" ? 1 : 0.65;
    }

    private static BitmapImage? LoadAdminImage(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;

        try
        {
            return new BitmapImage(new Uri(url, UriKind.Absolute));
        }
        catch
        {
            return null;
        }
    }

    // --- Вкладка 3: Создание контента ---
    private async void CreateReward_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var id = RewardIdBox.Text.Trim();
            var name = RewardNameBox.Text.Trim();
            var type = (RewardTypeCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString();

            await _api.PostAsync("admin/rewards", new { id, name, type });
            Notify("Награда создана!");
            await LoadDataAsync(); // Обновляем списки
        }
        catch (Exception ex) { ErrorOccurred?.Invoke("Ошибка", ex.Message); }
    }

    private async void CreateTag_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var id = TagIdBox.Text.Trim();
            var name = TagNameBox.Text.Trim();
            var color = TagColorBox.Text.Trim();

            await _api.PostAsync("admin/tags", new { id, name, color });
            Notify("Тег создан!");
            await LoadDataAsync();
        }
        catch (Exception ex) { ErrorOccurred?.Invoke("Ошибка", ex.Message); }
    }

    // --- Вкладка 4: Новости ---
    private async void CreateNews_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var title = NewsTitleBox.Text.Trim();
            var image = NewsImageBox.Text.Trim();
            var content = NewsContentBox.Text.Trim();

            await _api.PostAsync("admin/news", new { title, image, content });
            Notify("Новость опубликована!");
            NewsTitleBox.Text = ""; NewsImageBox.Text = ""; NewsContentBox.Text = "";
        }
        catch (Exception ex) { ErrorOccurred?.Invoke("Ошибка", ex.Message); }
    }
}