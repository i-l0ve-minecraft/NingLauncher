using System.Text.Json.Serialization;
using NingLauncher.Services;

namespace NingLauncher.Models;

/// <summary>Мод из каталога сайта (или локальный jar, которого нет в каталоге).</summary>
public class ModInfo
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";

    // Старая схема каталога: одна папка на мод.
    public string FolderId { get; set; } = "";
    public string FolderName { get; set; } = "";

    public string Url { get; set; } = "";
    public string DownloadUrl { get; set; } = "";

    /// <summary>Источник файла: пусто — сайт, "modrinth" — файл берётся с Modrinth.</summary>
    public string Source { get; set; } = "";

    /// <summary>Проект Modrinth (id или slug), если мод в официальном списке, а файл — с Modrinth.</summary>
    public string ModrinthId { get; set; } = "";

    /// <summary>Slug проекта Modrinth (для ссылки на страницу).</summary>
    public string ModrinthSlug { get; set; } = "";
    public string Version { get; set; } = "";
    public string McVersion { get; set; } = "";
    public string Loader { get; set; } = "";
    public string FileName { get; set; } = "";
    public bool EnabledByDefault { get; set; }
    public string Icon { get; set; } = "";
    public long FileSize { get; set; }

    // --- Новая схема каталога (теги вместо контейнеров) ---
    /// <summary>Обязательный мод: ставится и включается сам, выключать нельзя.</summary>
    public bool Required { get; set; }

    /// <summary>SHA-256 файла (если сервер отдаёт).</summary>
    public string Sha256 { get; set; } = "";

    /// <summary>Пресеты, в которые входит мод.</summary>
    public List<string> Presets { get; set; } = new();

    /// <summary>Id модов-зависимостей (обязательные зависимости).</summary>
    [JsonIgnore] public List<string> DependencyIds { get; set; } = new();

    /// <summary>Зависимости, которые нужно скачать с Modrinth (проект/слаг).</summary>
    [JsonIgnore] public List<string> ModrinthDependencyIds { get; set; } = new();

    /// <summary>Версии игры, с которыми совместим мод (пусто — ограничений нет/неизвестно).</summary>
    public List<string> GameVersions { get; set; } = new();

    /// <summary>Загрузчики (fabric/quilt/forge/neoforge/vanilla).</summary>
    public List<string> Loaders { get; set; } = new();

    [JsonIgnore] public List<string> PresetNames { get; set; } = new();

    /// <summary>Папки-теги: мод может быть в нескольких.</summary>
    public List<string> FolderIds { get; set; } = new();

    [JsonIgnore] public List<string> FolderNames { get; set; } = new();

    /// <summary>Иконка по прямой ссылке (моды с Modrinth — там URL внешний, не с медиа-сервера).</summary>
    public string RemoteIconUrl { get; set; } = "";

    [JsonIgnore]
    public string IconUrl => !string.IsNullOrEmpty(RemoteIconUrl)
        ? RemoteIconUrl
        : string.IsNullOrEmpty(Icon) ? "" : ApiClient.MediaUrl(Icon);

    [JsonIgnore]
    public string ResolvedDownloadUrl => string.IsNullOrEmpty(DownloadUrl)
        ? ""
        : DownloadUrl.StartsWith("http") || DownloadUrl.StartsWith("file:")
            ? DownloadUrl
            : "http://d2.linterna.cloud:4148" + DownloadUrl;

    // --- Состояние в инстансе (заполняется сканированием) ---
    [JsonIgnore] public bool IsInstalled { get; set; }
    [JsonIgnore] public bool IsEnabled { get; set; }
    [JsonIgnore] public bool IsUpdateAvailable { get; set; }

    /// <summary>Файл лежит в mods/, но его нет в каталоге.</summary>
    [JsonIgnore] public bool IsLocal { get; set; }

    /// <summary>Мод установлен с Modrinth (есть запись в mods.json).</summary>
    [JsonIgnore] public bool IsModrinth { get; set; }

    /// <summary>«Modrinth» / «Локальный» — для строки установленного мода.</summary>
    [JsonIgnore]
    public string OriginLabel => IsModrinth || IsModrinthSource ? "Modrinth" : IsLocal ? "Локальный файл" : "";

    [JsonIgnore] public bool HasOrigin => OriginLabel.Length > 0;

    /// <summary>Каталог сайта, но файл лежит на Modrinth.</summary>
    [JsonIgnore] public bool IsModrinthSource =>
        !IsLocal && (string.Equals(Source, "modrinth", StringComparison.OrdinalIgnoreCase) ||
                     !string.IsNullOrWhiteSpace(ModrinthId) ||
                     IsModrinthDownloadUrl(DownloadUrl));

    /// <summary>Страница мода на Modrinth (если файл оттуда).</summary>
    [JsonIgnore]
    public string ModrinthWebUrl
    {
        get
        {
            if (!IsModrinthSource) return "";
            string slug = !string.IsNullOrWhiteSpace(ModrinthSlug) ? ModrinthSlug : ModrinthId;
            return slug.Length == 0 ? "https://modrinth.com" : "https://modrinth.com/mod/" + slug;
        }
    }

    /// <summary>Ссылка для значка: страница Modrinth или страница мода на сайте.</summary>
    [JsonIgnore]
    public string LinkUrl =>
        IsModrinthSource ? ModrinthWebUrl :
        Url.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? Url : "";

    [JsonIgnore] public bool HasLink => LinkUrl.Length > 0;

    internal static bool IsModrinthDownloadUrl(string? url) =>
        !string.IsNullOrWhiteSpace(url) && url.Contains("modrinth.com/", StringComparison.OrdinalIgnoreCase);

    /// <summary>Имя файла в папке инстанса.</summary>
    [JsonIgnore] public string LocalFileName { get; set; } = "";

    /// <summary>Локальный SHA-256 установленного файла.</summary>
    [JsonIgnore] public string LocalSha256 { get; set; } = "";

    [JsonIgnore]
    public string Badges
    {
        get
        {
            var parts = new List<string>();
            if (Required) parts.Add("Обязательный");
            parts.AddRange(PresetNames);
            parts.AddRange(FolderNames);
            return string.Join(" · ", parts.Where(p => !string.IsNullOrWhiteSpace(p)));
        }
    }

    [JsonIgnore] public bool HasBadges => !string.IsNullOrEmpty(Badges);

    /// <summary>Обязательный мод нельзя выключать и удалять.</summary>
    [JsonIgnore] public bool CanToggle => !Required;

    [JsonIgnore] public bool CanDelete => !Required;

    /// <summary>Совместим с версией игры и загрузчиком инстанса (см. ModCompat).</summary>
    [JsonIgnore] public bool IsCompatible { get; set; } = true;

    /// <summary>Причина несовместимости: «Не совместим: игра 1.20.1 · загрузчик forge».</summary>
    [JsonIgnore] public string CompatNote { get; set; } = "";

    [JsonIgnore] public bool HasCompatWarning => !IsCompatible;

    [JsonIgnore] public string VersionLabel => string.IsNullOrWhiteSpace(Version) ? "—" : Version;

    [JsonIgnore] public string FileLabel => IsLocal ? LocalFileName : (string.IsNullOrEmpty(LocalFileName) ? FileName : LocalFileName);
}

public class ModGroup
{
    public string Id { get; set; } = "";
    public string DisplayName { get; set; } = "";
}
