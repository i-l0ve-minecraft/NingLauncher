using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NingLauncher.Models;
using NingLauncher.Services;

namespace NingLauncher.Views;

public enum ContentProvider
{
    NingMine,
    Modrinth,
}

/// <summary>Строка навигации окна «Установить контент»: провайдер и папка/раздел.</summary>
public sealed class ContentNavItem
{
    public ContentProvider Provider { get; init; } = ContentProvider.NingMine;
    public string Title { get; init; } = "";
    public string Subtitle { get; init; } = "";
    public string Count { get; init; } = "";
    public string Glyph { get; init; } = "·";

    /// <summary>Id папки каталога сайта (для NingMine).</summary>
    public string FolderId { get; init; } = "";

    /// <summary>Тип проекта Modrinth (mod, resourcepack, shader, datapack).</summary>
    public string ProjectType { get; init; } = "";

    public bool IsRoot { get; init; }
    public double Indent { get; init; }

    public Thickness IndentMargin => new(Indent, 0, 0, 0);
    public bool HasSubtitle => !string.IsNullOrWhiteSpace(Subtitle);
    public FontWeight TitleWeight => IsRoot ? FontWeights.SemiBold : FontWeights.Normal;
}

/// <summary>Строка списка контента: мод сайта или проект Modrinth.</summary>
public sealed class ContentEntry
{
    public string Title { get; init; } = "";
    public string Description { get; init; } = "";
    public string Meta { get; init; } = "";
    public string IconUrl { get; init; } = "";
    public string Initial { get; init; } = "";
    public string Badge { get; init; } = "";

    public bool Installed { get; init; }
    public bool UpdateAvailable { get; init; }
    public ContentProvider Provider { get; init; }
    public object? Tag { get; init; }

    public string ActionText => UpdateAvailable ? "Обновить" : "Установить";
    public bool ShowAction => !Installed || UpdateAvailable;
    public bool InstalledLabelVisible => Installed && !UpdateAvailable;
    public bool HasBadge => Badge.Length > 0;
    public bool HasMeta => Meta.Length > 0;

    /// <summary>Страница проекта в браузере (Modrinth) или на сайте.</summary>
    public string LinkUrl { get; init; } = "";
    public bool HasLink => LinkUrl.Length > 0;
}

/// <summary>Строка обязательной зависимости на странице проекта.</summary>
public sealed class ContentDependencyRow
{
    public string Title { get; init; } = "";
    public string Note { get; init; } = "";
}

/// <summary>
/// Окно установки контента в инстанс: официальные моды сайта (NingMine) с их папками
/// и проекты Modrinth (разделы и категории берутся из API Modrinth).
/// </summary>
public partial class ContentBrowserView : UserControl
{
    private readonly Instance _instance;
    private readonly ApiClient _api;
    private ModCatalog? _catalog;

    private readonly ObservableCollection<ContentNavItem> _nav = new();
    private readonly ObservableCollection<ContentEntry> _entries = new();
    private readonly ObservableCollection<ModChoice> _categoryChoices = new();
    private readonly Dictionary<string, bool> _selectedCategories = new(StringComparer.OrdinalIgnoreCase);

    private ContentNavItem? _current;
    private CancellationTokenSource? _searchCts;
    private string? _categoriesFor;
    private string _sortIndex = "relevance";
    private int _modrinthOffset;
    private bool _modrinthHasMore;
    private bool _ready;
    private bool _suppressNav;
    private bool _suppressCategories;
    private bool _busy;
    private bool _testInstallStarted;
    private bool _testDetailStarted;

    /// <summary>Растёт при смене раздела: ответы для старого раздела больше не применяем.</summary>
    private int _loadVersion;

    public event Action? CloseRequested;

    /// <summary>Что-то установлено: инстансу нужно пересканировать моды и паки.</summary>
    public event Action? ContentChanged;

    public ContentBrowserView(Instance instance, ApiClient api, ModCatalog? catalog)
    {
        InitializeComponent();

        _instance = instance;
        _api = api;
        _catalog = catalog;

        NavList.ItemsSource = _nav;
        ContentList.ItemsSource = _entries;
        CategoriesList.ItemsSource = _categoryChoices;

        HeaderSubtitle.Text = $"{instance.Name} · {instance.Subtitle}";

        SortBox.ItemsSource = new[] { "По релевантности", "По скачиваниям", "Новые", "Обновлённые" };
        SortBox.SelectedIndex = 0;

        SearchBox.Text = Environment.GetEnvironmentVariable("NINGLAUNCHER_CONTENT_SEARCH") ?? "";

        Loaded += async (_, _) => await InitAsync();
    }

    private async Task InitAsync()
    {
        SetStatus("Загружаю каталог сайта…");

        try
        {
            _catalog ??= await ModCatalog.LoadAsync(_api);
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            SetStatus("Каталог сайта недоступен — моды NingMine не загрузятся. Modrinth можно попробовать.", error: true);
        }

        await BuildNavAsync();
        _ready = true;

        // Отладка/скриншоты: NINGLAUNCHER_CONTENT_SECTION=modrinth:mod | ningmine | ningmine:<folderId>.
        var section = Environment.GetEnvironmentVariable("NINGLAUNCHER_CONTENT_SECTION") ?? "";
        var initial = ResolveSection(section) ?? _nav.FirstOrDefault();

        if (initial != null) NavList.SelectedItem = initial;
        SetStatus("");

        // Отладка/автотесты: NINGLAUNCHER_CONTENT_BULK=1 — сразу нажать «Скачать все».
        if (Environment.GetEnvironmentVariable("NINGLAUNCHER_CONTENT_BULK") == "1" &&
            initial?.Provider == ContentProvider.NingMine)
        {
            _ = Dispatcher.BeginInvoke(new Action(() => Bulk_Click(this, new RoutedEventArgs())),
                System.Windows.Threading.DispatcherPriority.Background);
        }
    }

    private ContentNavItem? ResolveSection(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;

        var parts = value.Split(':', 2);
        string provider = parts[0].Trim().ToLowerInvariant();
        string target = parts.Length > 1 ? parts[1].Trim() : "";

        return _nav.FirstOrDefault(n =>
            (provider == "modrinth" ? n.Provider == ContentProvider.Modrinth : n.Provider == ContentProvider.NingMine) &&
            (target.Length == 0
                ? n.IsRoot || n.ProjectType.Length == 0 && n.FolderId.Length == 0
                : string.Equals(n.ProjectType, target, StringComparison.OrdinalIgnoreCase) ||
                  string.Equals(n.FolderId, target, StringComparison.OrdinalIgnoreCase)));
    }

    // --- Навигация ---

    private async Task BuildNavAsync()
    {
        _nav.Clear();

        var scan = _catalog != null ? ModManager.Scan(_instance, _catalog) : new List<ModInfo>();
        ModCompat.EvaluateAll(scan, _instance);

        // Счётчики разделов сайта — только записи каталога (без локальных и Modrinth-модов).
        var catalogMods = scan.Where(m => !m.IsLocal && !m.IsModrinth).ToList();

        AddNingMineRoot(catalogMods, "Все официальные моды сайта");

        foreach (var folder in _catalog?.Folders ?? new List<ModGroup>())
        {
            var inFolder = catalogMods.Where(m =>
                m.FolderIds.Contains(folder.Id, StringComparer.OrdinalIgnoreCase) ||
                m.FolderNames.Contains(folder.DisplayName, StringComparer.OrdinalIgnoreCase)).ToList();

            _nav.Add(new ContentNavItem
            {
                Provider = ContentProvider.NingMine,
                Title = string.IsNullOrWhiteSpace(folder.DisplayName) ? folder.Id : folder.DisplayName,
                Subtitle = CountText(inFolder),
                Count = "",
                Glyph = "·",
                FolderId = folder.Id,
                Indent = 14,
            });
        }

        _nav.Add(new ContentNavItem
        {
            Provider = ContentProvider.Modrinth,
            Title = "Modrinth",
            Subtitle = "Моды и паки с Modrinth",
            Glyph = "M",
            IsRoot = true,
        });

        var types = await ModrinthClient.GetProjectTypesAsync();
        foreach (var type in types)
        {
            _nav.Add(new ContentNavItem
            {
                Provider = ContentProvider.Modrinth,
                Title = type.DisplayName,
                Subtitle = type.Name == "mod" && (!string.IsNullOrEmpty(_instance.McVersion) || !string.IsNullOrEmpty(_instance.Loader))
                    ? $"под {(_instance.McVersion.Length > 0 ? _instance.McVersion : "любую игру")}" +
                      (_instance.Loader.Length > 0 ? " · " + _instance.Loader : "")
                    : "",
                Glyph = "·",
                ProjectType = type.Name,
                Indent = 14,
            });
        }
    }

    private void AddNingMineRoot(List<ModInfo> scan, string subtitle)
    {
        _nav.Add(new ContentNavItem
        {
            Provider = ContentProvider.NingMine,
            Title = "NingMine",
            Subtitle = subtitle,
            Count = $"{scan.Count(m => m.IsInstalled)}/{scan.Count}",
            Glyph = "N",
            IsRoot = true,
        });
    }

    private string CountText(List<ModInfo> mods) =>
        $"{mods.Count(m => m.IsInstalled)} из {mods.Count} установлено";

    private async void Nav_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready || _suppressNav) return;
        if (NavList.SelectedItem is not ContentNavItem item) return;

        await LoadSectionAsync(item);
    }

    private async Task LoadSectionAsync(ContentNavItem item)
    {
        _current = item;
        int load = ++_loadVersion;
        _searchCts?.Cancel();
        _entries.Clear();
        MoreButton.Visibility = Visibility.Collapsed;

        bool ningMine = item.Provider == ContentProvider.NingMine;

        BulkButton.Visibility = ningMine ? Visibility.Visible : Visibility.Collapsed;
        SortBox.Visibility = ningMine ? Visibility.Collapsed : Visibility.Visible;
        CategoriesList.Visibility = ningMine ? Visibility.Collapsed : Visibility.Visible;

        if (ningMine)
        {
            SectionTitle.Text = item.IsRoot ? "NingMine" : item.Title;
            SectionSubtitle.Text = item.IsRoot
                ? "Официальные моды сайта. Выберите нужные или скачайте все моды раздела."
                : "Моды из этой папки каталога сайта.";
            await LoadNingMineAsync();
        }
        else
        {
            SectionTitle.Text = item.IsRoot ? "Modrinth" : item.Title;
            SectionSubtitle.Text = item.ProjectType == "datapack"
                ? "Датапаки скачиваются в папку datapacks инстанса — затем перенесите файл в нужный мир."
                : _instance.McVersion.Length > 0
                    ? $"Поиск на Modrinth: {_instance.McVersion}" + (_instance.Loader.Length > 0 ? $" · {_instance.Loader}" : "")
                    : "Поиск на Modrinth для любой версии игры";
            await LoadModrinthAsync(reset: true);
        }
    }

    // --- Каталог сайта ---

    private IEnumerable<ModInfo> SectionMods()
    {
        if (_catalog == null) return Array.Empty<ModInfo>();

        var scan = ModManager.Scan(_instance, _catalog);
        ModCompat.EvaluateAll(scan, _instance);

        IEnumerable<ModInfo> mods = scan
            // В разделе сайта — только записи каталога, без локальных файлов и модов с Modrinth.
            .Where(m => !m.IsLocal && !m.IsModrinth);

        if (_current != null && !string.IsNullOrWhiteSpace(_current.FolderId))
        {
            string folderId = _current.FolderId;
            mods = mods.Where(m =>
                m.FolderIds.Contains(folderId, StringComparer.OrdinalIgnoreCase) ||
                m.FolderNames.Contains(folderId, StringComparer.OrdinalIgnoreCase));
        }

        return mods
            .OrderByDescending(m => m.Required)
            .ThenBy(m => m.Name, StringComparer.OrdinalIgnoreCase);
    }

    private async Task LoadNingMineAsync()
    {
        int load = _loadVersion;

        if (_catalog == null)
        {
            ShowEmpty("Каталог сайта недоступен.\nПроверьте подключение и нажмите «Обновить».");
            CountLabel.Text = "";
            SetStatus("Моды сайта не загрузились", error: true);
            return;
        }

        var mods = SectionMods().ToList();
        int installed = mods.Count(m => m.IsInstalled);

        string search = (SearchBox.Text ?? "").Trim().ToLowerInvariant();
        if (search.Length > 0)
        {
            mods = mods.Where(m =>
                (m.Name ?? "").ToLowerInvariant().Contains(search) ||
                (m.Description ?? "").ToLowerInvariant().Contains(search)).ToList();
        }

        if (load != _loadVersion) return;

        _entries.Clear();

        foreach (var mod in mods)
        {
            _entries.Add(new ContentEntry
            {
                Title = mod.Name,
                Description = mod.Description,
                Meta = ModMeta(mod),
                IconUrl = mod.IconUrl,
                Initial = InitialOf(mod.Name),
                Badge = mod.Required ? "Обязательный" : mod.IsModrinthSource ? "Modrinth" : "",
                Installed = mod.IsInstalled,
                UpdateAvailable = mod.IsUpdateAvailable,
                Provider = ContentProvider.NingMine,
                Tag = mod,
                LinkUrl = mod.LinkUrl,
            });
        }

        CountLabel.Text = _entries.Count == 0 ? "" : $"ПОКАЗАНО {_entries.Count}";
        ShowEmpty(EmptyForNingMine(mods.Count, installed));
        UpdateBulkButton();
        SetStatus(_entries.Count == 0 ? "" : $"В разделе установлено {installed} из {mods.Count}");

        MaybeOpenTestDetail();

        await Task.CompletedTask;
    }

    private string EmptyForNingMine(int shown, int installed)
    {
        if (_entries.Count > 0) return "";

        if ((SearchBox.Text ?? "").Trim().Length > 0) return "По этому запросу ничего не найдено";

        return installed > 0 && shown == 0
            ? ""
            : "В этом разделе пока нет модов";
    }

    private string ModMeta(ModInfo mod)
    {
        var parts = new List<string>();

        if (!string.IsNullOrWhiteSpace(mod.Version)) parts.Add("v" + mod.Version);
        if (mod.IsModrinthSource) parts.Add("файл с Modrinth");
        if (mod.Loaders.Count > 0) parts.AddRange(mod.Loaders);
        if (mod.GameVersions.Count > 0) parts.Add("игра " + string.Join(", ", mod.GameVersions.Take(4)));
        if (!mod.IsCompatible) parts.Add("⚠ " + mod.CompatNote);
        if (mod.IsInstalled && !mod.IsEnabled) parts.Add("выключен");

        return string.Join(" · ", parts);
    }

    private void UpdateBulkButton()
    {
        if (_current?.Provider != ContentProvider.NingMine) return;

        int total = SectionMods().Count();
        int missing = SectionMods().Count(m => !m.IsInstalled);

        BulkButton.Content = missing > 0 ? $"Скачать все ({missing})" : "Скачать все";
        BulkButton.IsEnabled = missing > 0 && !_busy;
        BulkButton.ToolTip = missing > 0
            ? $"Установить ещё не установленные моды этого раздела: {missing} из {total}"
            : "Все моды раздела уже установлены";
    }

    // --- Modrinth ---

    private async Task LoadModrinthAsync(bool reset, CancellationToken ct = default)
    {
        if (_current?.Provider != ContentProvider.Modrinth) return;

        int load = _loadVersion;

        string type = string.IsNullOrWhiteSpace(_current.ProjectType)
            ? "mod"
            : _current.ProjectType;

        if (reset)
        {
            load = ++_loadVersion;
            _modrinthOffset = 0;
            _modrinthHasMore = false;
            _entries.Clear();
        }

        await LoadCategoriesAsync(type, ct);
        if (load != _loadVersion) return;

        _sortIndex = SortBox.SelectedIndex switch
        {
            1 => "downloads",
            2 => "newest",
            3 => "updated",
            _ => "relevance",
        };

        SetStatus(reset ? "Загружаю Modrinth…" : "Загружаю ещё…");

        try
        {
            var projects = await ModrinthClient.SearchAsync(new ModrinthSearchQuery
            {
                ProjectType = type,
                Query = (SearchBox.Text ?? "").Trim(),
                Index = _sortIndex,
                Categories = _selectedCategories.Where(p => p.Value).Select(p => p.Key).ToList(),
                GameVersion = _instance.McVersion,
                Loader = _instance.Loader,
                Limit = 30,
                Offset = _modrinthOffset,
            }, ct);

            if (load != _loadVersion) return;

            var installed = ModrinthStore.List(_instance)
                .Where(i => ModrinthStore.FileExists(_instance, i))
                .Select(i => i.ProjectId)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            foreach (var project in projects)
            {
                _entries.Add(new ContentEntry
                {
                    Title = string.IsNullOrWhiteSpace(project.Title) ? project.Slug : project.Title,
                    Description = project.Description,
                    Meta = project.Meta,
                    IconUrl = project.IconUrl,
                    Initial = InitialOf(project.Title),
                    Badge = project.Categories.Any(c => string.Equals(c, "performance", StringComparison.OrdinalIgnoreCase))
                        ? "оптимизация" : "",
                    Installed = installed.Contains(project.Id),
                    Provider = ContentProvider.Modrinth,
                    Tag = project,
                    LinkUrl = project.WebUrl,
                });
            }

            _modrinthOffset += projects.Count;
            _modrinthHasMore = projects.Count >= 30;

            MoreButton.Visibility = _modrinthHasMore ? Visibility.Visible : Visibility.Collapsed;
            CountLabel.Text = _entries.Count == 0 ? "" : $"ПОКАЗАНО {_entries.Count}";
            ShowEmpty(_entries.Count == 0
                ? "На Modrinth ничего не найдено.\nИзмените запрос, категории или снимите слишком узкие фильтры."
                : "");
            SetStatus($"Найдено: {_entries.Count}{( _modrinthHasMore ? "+" : "")} · {_instance.McVersion}" +
                      (_instance.Loader.Length > 0 ? " · " + _instance.Loader : ""));

            // Отладка/автотесты: NINGLAUNCHER_CONTENT_DETAIL=first — сразу открыть страницу первого результата.
            MaybeOpenTestDetail();

            // Отладка/автотесты: NINGLAUNCHER_CONTENT_INSTALL=first — сразу установить первый результат.
            if (!_testInstallStarted &&
                Environment.GetEnvironmentVariable("NINGLAUNCHER_CONTENT_INSTALL") == "first" &&
                _entries.FirstOrDefault() is { } firstEntry)
            {
                _testInstallStarted = true;
                _ = Dispatcher.BeginInvoke(new Action(async () => await InstallEntryAsync(firstEntry)),
                    System.Windows.Threading.DispatcherPriority.Background);
            }
        }
        catch (OperationCanceledException)
        {
            // Новый запрос отменил предыдущий — это нормально.
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            if (reset) ShowEmpty(ex.Message);
            SetStatus("Modrinth: " + ex.Message, error: true);
            MoreButton.Visibility = Visibility.Collapsed;
        }
    }

    private async Task LoadCategoriesAsync(string projectType, CancellationToken ct = default)
    {
        if (string.Equals(_categoriesFor, projectType, StringComparison.OrdinalIgnoreCase)) return;

        _categoriesFor = projectType;
        _selectedCategories.Clear();

        _suppressCategories = true;
        _categoryChoices.Clear();

        var categories = await ModrinthClient.GetCategoriesAsync(projectType, ct);
        foreach (var category in categories)
        {
            _categoryChoices.Add(new ModChoice
            {
                Id = category.Name,
                Name = category.DisplayName,
            });
        }

        _suppressCategories = false;
    }

    private async void Category_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressCategories || !_ready) return;

        _selectedCategories.Clear();
        foreach (var choice in _categoryChoices.Where(c => c.IsSelected))
            _selectedCategories[choice.Id] = true;

        await LoadModrinthAsync(reset: true);
    }

    private async void Sort_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready || _current?.Provider != ContentProvider.Modrinth) return;
        await LoadModrinthAsync(reset: true);
    }

    private async void More_Click(object sender, RoutedEventArgs e)
    {
        await LoadModrinthAsync(reset: false);
    }

    // --- Установка ---

    private async void Install_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement el || el.Tag is not ContentEntry entry) return;
        await InstallEntryAsync(entry);
    }

    private async Task InstallEntryAsync(ContentEntry entry)
    {
        if (_busy) return;

        switch (entry.Provider)
        {
            case ContentProvider.NingMine when entry.Tag is ModInfo mod:
                await InstallNingMineAsync(mod);
                break;

            case ContentProvider.Modrinth when entry.Tag is ModrinthProject project:
                await InstallModrinthAsync(project);
                break;
        }
    }

    private async Task InstallNingMineAsync(ModInfo mod)
    {
        if (_catalog == null || _busy) return;

        _busy = true;
        try
        {
            SetStatus($"{(mod.IsInstalled ? "Обновляю" : "Устанавливаю")} «{mod.Name}»…");
            var report = await ModManager.InstallWithDependenciesAsync(_instance, _catalog, mod.Id);

            if (report.Failed.Count > 0)
                SetStatus($"Ошибка: {report.Failed[0]}", error: true);
            else
                SetStatus("Готово: " + report.Summary());

            ContentChanged?.Invoke();
            await ReloadAsync();
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            SetStatus($"Ошибка установки «{mod.Name}»: {ex.Message}", error: true);
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task InstallModrinthAsync(ModrinthProject project)
    {
        if (_busy) return;

        _busy = true;
        try
        {
            var progress = new Progress<string>(message => SetStatus(message));
            var result = await ModrinthClient.InstallAsync(_instance, project, _instance.McVersion, _instance.Loader, progress);

            string text = "Готово: " + result.Summary;

            if (result.Dependencies.Count > 0)
                text += " · зависимости: " + string.Join(", ", result.Dependencies);

            string nav = result.TargetFolder switch
            {
                "resourcepacks" => " · появится на вкладке «Ресурспаки»",
                "shaderpacks" => " · появится на вкладке «Шейдеры»",
                "datapacks" => " · файл в папке datapacks инстанса",
                _ => "",
            };

            SetStatus(text + nav);
            ContentChanged?.Invoke();
            await ReloadAsync();
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            SetStatus($"Ошибка установки «{project.Title}»: {ex.Message}", error: true);
        }
        finally
        {
            _busy = false;
        }
    }

    private async void Bulk_Click(object sender, RoutedEventArgs e)
    {
        if (_catalog == null || _busy || _current?.Provider != ContentProvider.NingMine) return;

        var missing = SectionMods().Where(m => !m.IsInstalled).ToList();

        if (missing.Count == 0)
        {
            SetStatus("В этом разделе всё уже установлено");
            return;
        }

        _busy = true;
        BulkButton.IsEnabled = false;
        RefreshButton.IsEnabled = false;

        int installed = 0;
        var failed = new List<string>();

        try
        {
            for (int i = 0; i < missing.Count; i++)
            {
                var mod = missing[i];
                SetStatus($"Скачиваю {i + 1} из {missing.Count}: «{mod.Name}»…");

                try
                {
                    var report = await ModManager.InstallWithDependenciesAsync(_instance, _catalog, mod.Id);
                    if (report.Failed.Count > 0) failed.AddRange(report.Failed);
                    else installed++;
                }
                catch (Exception ex)
                {
                    Log.Error(ex);
                    failed.Add($"{mod.Name}: {ex.Message}");
                }
            }

            SetStatus(failed.Count == 0
                ? $"Готово: установлено {installed} модов"
                : $"Установлено {installed}, ошибок {failed.Count}: {string.Join("; ", failed.Take(3))}",
                error: failed.Count > 0);

            ContentChanged?.Invoke();
            await ReloadAsync();
        }
        finally
        {
            _busy = false;
            BulkButton.IsEnabled = true;
            RefreshButton.IsEnabled = true;
        }
    }

    /// <summary>Пересобирает счётчики разделов и перечитывает выбранный раздел.</summary>
    private async Task ReloadAsync()
    {
        var current = _current;
        if (current == null) return;

        _suppressNav = true;
        await BuildNavAsync();

        var match = _nav.FirstOrDefault(n =>
            n.Provider == current.Provider &&
            string.Equals(n.FolderId, current.FolderId, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(n.ProjectType, current.ProjectType, StringComparison.OrdinalIgnoreCase));

        NavList.SelectedItem = match ?? _nav.FirstOrDefault();
        _suppressNav = false;

        if (NavList.SelectedItem is ContentNavItem item) await LoadSectionAsync(item);
    }

    // --- Страница проекта Modrinth ---

    private ModrinthProject? _detailProject;
    private ModrinthVersion? _detailVersion;

    /// <summary>Мод официального списка, чья страница открыта (null для чистого Modrinth-проекта).</summary>
    private ModInfo? _detailCatalogMod;

    /// <summary>Автотесты интерфейса: открыть страницу первого результата (NINGLAUNCHER_CONTENT_DETAIL=first).</summary>
    private void MaybeOpenTestDetail()
    {
        if (_testDetailStarted) return;
        if (Environment.GetEnvironmentVariable("NINGLAUNCHER_CONTENT_DETAIL") != "first") return;
        if (_entries.FirstOrDefault() is not { } first) return;

        _testDetailStarted = true;

        if (first.Tag is ModrinthProject project)
        {
            _ = Dispatcher.BeginInvoke(new Action(async () => await OpenDetailAsync(project)),
                System.Windows.Threading.DispatcherPriority.Background);
        }
        else if (first.Tag is ModInfo mod && mod.IsModrinthSource)
        {
            _ = Dispatcher.BeginInvoke(new Action(async () => await OpenCatalogModrinthDetailAsync(mod)),
                System.Windows.Threading.DispatcherPriority.Background);
        }
    }

    private async void Row_Click(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left) return;
        if (sender is not FrameworkElement { Tag: ContentEntry entry }) return;

        if (entry.Provider == ContentProvider.Modrinth && entry.Tag is ModrinthProject project)
        {
            await OpenDetailAsync(project);
            return;
        }

        if (entry.Tag is ModInfo mod && mod.IsModrinthSource)
        {
            await OpenCatalogModrinthDetailAsync(mod);
            return;
        }

        if (entry.HasLink) OpenUrl(entry.LinkUrl);
    }

    private async void OpenLink_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: ContentEntry entry }) OpenUrl(entry.LinkUrl);
    }

    private void DetailOpenBrowser_Click(object sender, RoutedEventArgs e) =>
        OpenUrl(_detailProject?.WebUrl ?? "");

    /// <summary>Официальный мод сайта, файл которого берётся с Modrinth: показываем его страницу.</summary>
    private async Task OpenCatalogModrinthDetailAsync(ModInfo mod)
    {
        if (string.IsNullOrWhiteSpace(mod.ModrinthId))
        {
            OpenUrl(mod.LinkUrl);
            return;
        }

        try
        {
            SetStatus($"Открываю «{mod.Name}»…");
            var project = await ModrinthClient.GetProjectAsync(mod.ModrinthId);

            if (project == null)
            {
                OpenUrl(mod.ModrinthWebUrl);
                return;
            }

            if (string.IsNullOrWhiteSpace(project.Title)) project.Title = mod.Name;
            await OpenDetailAsync(project, mod);
            SetStatus("");
        }
        catch (Exception ex)
        {
            Log.Info($"[Content] Страница {mod.ModrinthId}: {ex.Message}");
            OpenUrl(mod.ModrinthWebUrl);
        }
    }

    private async Task OpenDetailAsync(ModrinthProject project, ModInfo? catalogMod = null)
    {
        _detailProject = project;
        _detailVersion = null;
        _detailCatalogMod = catalogMod;

        DetailOverlay.Visibility = Visibility.Visible;
        FillDetailHeader(project);
        DetailVersion.Text = "Загружаю…";
        DetailDepsList.ItemsSource = null;
        DetailNoDeps.Visibility = Visibility.Collapsed;
        DetailBody.Text = "";
        DetailStatus.Text = "Загружаю страницу мода…";
        SetDetailStatusColor(false);
        UpdateDetailInstallButton();

        try
        {
            var details = await ModrinthClient.LoadDetailsAsync(project, _instance.McVersion, _instance.Loader);

            if (!ReferenceEquals(_detailProject, project)) return;

            _detailVersion = details.Version;
            FillDetailHeader(details.Project);

            string build = string.IsNullOrWhiteSpace(_instance.McVersion)
                ? "любую версию игры"
                : _instance.McVersion + (_instance.Loader.Length > 0 ? " · " + _instance.Loader : "");

            DetailVersion.Text = details.Version == null
                ? $"Для {build} версии нет — загляните в другую сборку или установите вручную."
                : details.VersionText + FileText(details.Version);

            var dependencies = details.Dependencies
                .Select(d => new ContentDependencyRow
                {
                    Title = string.IsNullOrWhiteSpace(d.Title) ? d.Slug : d.Title,
                    Note = " — обязательная, скачается вместе с модом",
                })
                .ToList();

            DetailDepsList.ItemsSource = dependencies;
            DetailNoDeps.Visibility = dependencies.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            DetailBody.Text = CleanMarkdown(details.Project.Body, details.Project.Description);
            DetailStatus.Text = details.Version == null ? "Нет версии под эту сборку" : "";
            SetDetailStatusColor(details.Version == null);
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            if (!ReferenceEquals(_detailProject, project)) return;

            DetailBody.Text = CleanMarkdown("", project.Description);
            DetailStatus.Text = "Не удалось загрузить страницу: " + ex.Message;
            SetDetailStatusColor(true);
        }

        UpdateDetailInstallButton();

        // Отладка/автотесты: NINGLAUNCHER_CONTENT_DETAIL_INSTALL=1 — нажать «Установить» на странице.
        if (Environment.GetEnvironmentVariable("NINGLAUNCHER_CONTENT_DETAIL_INSTALL") == "1" && _detailVersion != null)
        {
            _ = Dispatcher.BeginInvoke(new Action(() => DetailInstall_Click(this, new RoutedEventArgs())),
                System.Windows.Threading.DispatcherPriority.Background);
        }
    }

    private void FillDetailHeader(ModrinthProject project)
    {
        DetailTitle.Text = string.IsNullOrWhiteSpace(project.Title) ? project.Slug : project.Title;
        DetailType.Text = TypeLabel(project.ProjectType);
        DetailMeta.Text = DetailMetaText(project);

        var icon = LoadImage(project.IconUrl);
        DetailIcon.Source = icon;
    }

    private async void DetailInstall_Click(object sender, RoutedEventArgs e)
    {
        var project = _detailProject;
        if (project == null || IsProjectInstalled(project.Id)) return;

        DetailInstallButton.IsEnabled = false;
        DetailStatus.Text = $"Устанавливаю «{project.Title}» с обязательными зависимостями…";
        SetDetailStatusColor(false);

        // Мод официального списка ставим через каталог: так сохраняются его папки, пресеты и бейдж.
        if (_detailCatalogMod != null) await InstallNingMineAsync(_detailCatalogMod);
        else await InstallModrinthAsync(project);

        if (!ReferenceEquals(_detailProject, project)) return;

        UpdateDetailInstallButton();
        bool installed = IsProjectInstalled(project.Id);
        DetailStatus.Text = installed ? "Установлено вместе с обязательными зависимостями" : "Не удалось установить — смотрите статус внизу окна";
        SetDetailStatusColor(!installed);
    }

    private void UpdateDetailInstallButton()
    {
        if (_detailProject == null) return;

        bool installed = IsProjectInstalled(_detailProject.Id);
        DetailInstallButton.Content = installed ? "Установлено" : "Установить";
        DetailInstallButton.IsEnabled = !installed && !_busy && _detailVersion != null;
    }

    private bool IsProjectInstalled(string projectId)
    {
        if (ModrinthStore.List(_instance).Any(i =>
                ModrinthStore.FileExists(_instance, i) &&
                string.Equals(i.ProjectId, projectId, StringComparison.OrdinalIgnoreCase)))
            return true;

        return _catalog?.Mods.Any(m =>
            m.IsInstalled && string.Equals(m.ModrinthId, projectId, StringComparison.OrdinalIgnoreCase)) == true;
    }

    private void DetailBack_Click(object sender, RoutedEventArgs e) => CloseDetail();
    private void DetailClose_Click(object sender, RoutedEventArgs e) => CloseDetail();

    private void DetailOverlay_MouseDown(object sender, MouseButtonEventArgs e)
    {
        // Клик по затемнению (вне карточки) закрывает страницу.
        if (e.OriginalSource is Grid grid && ReferenceEquals(grid, DetailOverlay)) CloseDetail();
    }

    private void CloseDetail()
    {
        DetailOverlay.Visibility = Visibility.Collapsed;
        DetailIcon.Source = null;
        _detailProject = null;
        _detailVersion = null;
        _detailCatalogMod = null;
    }

    private void SetDetailStatusColor(bool error) =>
        DetailStatus.Foreground = error
            ? (Brush)(TryFindResource("Danger") ?? Brushes.OrangeRed)
            : (Brush)(TryFindResource("Muted") ?? Brushes.Gray);

    private void OpenUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return;

        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            SetStatus("Не удалось открыть ссылку в браузере", true);
        }
    }

    private static string TypeLabel(string type) => type switch
    {
        "resourcepack" => "РЕСУРСПАК",
        "shader" => "ШЕЙДЕР",
        "datapack" => "ДАТАПАК",
        "modpack" => "МОДПАК",
        "plugin" => "ПЛАГИН",
        _ => "МОД",
    };

    private static string DetailMetaText(ModrinthProject project)
    {
        var parts = new List<string>();

        if (!string.IsNullOrWhiteSpace(project.Author)) parts.Add(project.Author);
        if (project.Downloads > 0) parts.Add(ModrinthProject.FormatDownloads(project.Downloads) + " скачиваний");
        parts.AddRange(project.Categories.Where(c => !string.IsNullOrWhiteSpace(c)).Take(3));
        if (!string.IsNullOrWhiteSpace(project.License?.Name)) parts.Add(project.License!.Name);
        if (project.Updated.Year > 2000) parts.Add("обновлён " + project.Updated.ToLocalTime().ToString("dd.MM.yyyy"));

        return string.Join(" · ", parts);
    }

    private static string FileText(ModrinthVersion version)
    {
        var file = version.PrimaryFile;
        if (file == null) return "";

        string size = file.Size switch
        {
            >= 1024L * 1024 * 1024 => $"{file.Size / 1024.0 / 1024 / 1024:0.#} ГБ",
            >= 1024 * 1024 => $"{file.Size / 1024.0 / 1024:0.#} МБ",
            >= 1024 => $"{file.Size / 1024.0:0.#} КБ",
            _ => $"{file.Size} Б",
        };

        return $" · {file.FileName} ({size})";
    }

    private static ImageSource? LoadImage(string url)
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

    /// <summary>Markdown Modrinth → простой текст: без картинок, тегов и разметки.</summary>
    private static string CleanMarkdown(string? markdown, string? fallback)
    {
        string text = string.IsNullOrWhiteSpace(markdown) ? fallback ?? "" : markdown!;
        if (string.IsNullOrWhiteSpace(text)) return "Описание не заполнено.";

        text = Regex.Replace(text, @"```[a-zA-Z]*", "");
        text = Regex.Replace(text, @"!\[[^\]]*\]\([^)]*\)", "");
        text = Regex.Replace(text, @"<br\s*/?>", "\n", RegexOptions.IgnoreCase);
        text = Regex.Replace(text, @"</(p|div|li|h[1-6]|ul|ol)>", "\n", RegexOptions.IgnoreCase);
        text = Regex.Replace(text, @"<li[^>]*>", "• ", RegexOptions.IgnoreCase);
        text = Regex.Replace(text, @"<[^>]+>", "");
        text = Regex.Replace(text, @"&amp;", "&");
        text = Regex.Replace(text, @"&lt;", "<");
        text = Regex.Replace(text, @"&gt;", ">");
        text = Regex.Replace(text, @"&quot;", "\"");
        text = Regex.Replace(text, @"&#39;", "'");
        text = Regex.Replace(text, @"^\s*#{1,6}\s*(.+)$", "$1", RegexOptions.Multiline);
        text = Regex.Replace(text, @"^\s*[-*+]\s+", "• ", RegexOptions.Multiline);
        text = Regex.Replace(text, @"^\s*\d+\.\s+", "", RegexOptions.Multiline);
        text = Regex.Replace(text, @"\[([^\]]+)\]\(([^)]+)\)", "$1 ($2)");
        text = Regex.Replace(text, @"\*\*(.+?)\*\*", "$1");
        text = Regex.Replace(text, @"__(.+?)__", "$1");
        text = Regex.Replace(text, @"`([^`]*)`", "$1");
        text = Regex.Replace(text, @"\n{3,}", "\n\n");

        if (text.Length > 6000) text = text[..6000] + "\n…";

        return text.Trim();
    }

    // --- Поиск, обновление, закрытие ---

    private async void Search_TextChanged(object sender, TextChangedEventArgs e)
    {
        SearchPlaceholder.Visibility = string.IsNullOrWhiteSpace(SearchBox.Text)
            ? Visibility.Visible
            : Visibility.Collapsed;

        if (!_ready) return;

        if (_current?.Provider == ContentProvider.NingMine)
        {
            await LoadNingMineAsync();
            return;
        }

        _searchCts?.Cancel();
        var cts = new CancellationTokenSource();
        _searchCts = cts;

        try
        {
            await Task.Delay(400, cts.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (!cts.IsCancellationRequested) await LoadModrinthAsync(reset: true, cts.Token);
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e)
    {
        if (_current == null) return;

        if (_current.Provider == ContentProvider.Modrinth)
        {
            _categoriesFor = null;
            await LoadModrinthAsync(reset: true);
        }
        else
        {
            await ReloadAsync();
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => CloseRequested?.Invoke();

    private void ShowEmpty(string text)
    {
        EmptyText.Text = text;
        EmptyText.Visibility = string.IsNullOrWhiteSpace(text) ? Visibility.Collapsed : Visibility.Visible;
    }

    private void SetStatus(string text, bool error = false)
    {
        StatusText.Text = text;
        StatusText.Foreground = error
            ? (Brush)(TryFindResource("Danger") ?? Brushes.OrangeRed)
            : (Brush)(TryFindResource("Muted") ?? Brushes.Gray);
    }

    private static string InitialOf(string? title)
    {
        var name = (title ?? "").Trim();
        return name.Length == 0 ? "?" : name[..1].ToUpperInvariant();
    }
}
