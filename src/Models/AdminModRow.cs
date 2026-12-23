namespace NingLauncher.Models;

/// <summary>Мод официального каталога в админ-панели (ответ /api/v1/admin/mods).</summary>
public sealed class AdminModRow
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public string FolderId { get; set; } = "";
    public string FolderName { get; set; } = "";
    public string Version { get; set; } = "";
    public string McVersion { get; set; } = "";
    public string Loader { get; set; } = "";
    public string Source { get; set; } = "";
    public string Modrinth { get; set; } = "";
    public string DownloadUrl { get; set; } = "";
    public string IconUrl { get; set; } = "";
    public string FileName { get; set; } = "";
    public string Sha256 { get; set; } = "";
    public bool EnabledByDefault { get; set; }
    public bool Required { get; set; }
    public bool HasFile { get; set; }

    public string Subtitle => string.Join(" · ", new[]
    {
        FolderName, Loader, McVersion,
        string.IsNullOrWhiteSpace(Version) ? "" : "v" + Version,
    }.Where(x => !string.IsNullOrWhiteSpace(x)));

    public string SourceLabel => string.Equals(Source, "modrinth", StringComparison.OrdinalIgnoreCase)
        ? "Modrinth"
        : !string.IsNullOrWhiteSpace(Modrinth) ? "Modrinth"
        : HasFile ? "Файл сайта"
        : !string.IsNullOrWhiteSpace(DownloadUrl) ? "Ссылка"
        : "Нет файла";

    public bool HasIcon => !string.IsNullOrWhiteSpace(IconUrl);
    public bool HasJar => HasFile;

    public string FileInfo => HasFile
        ? $"jar: {FileName}"
        : string.IsNullOrWhiteSpace(DownloadUrl) ? "файл не загружен" : "ссылка: " + DownloadUrl;
}

/// <summary>Папка каталога для выпадающего списка в админке.</summary>
public sealed class AdminFolderOption
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string Label => string.IsNullOrWhiteSpace(Name) || Name == Id ? Id : $"{Name} ({Id})";

    // ComboBox со стилем показывает ToString(), поэтому выводим читаемое имя.
    public override string ToString() => Label;
}
