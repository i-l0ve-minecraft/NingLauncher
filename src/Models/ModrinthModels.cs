using System.Text.Json;
using System.Text.Json.Serialization;

namespace NingLauncher.Models;

/// <summary>
/// Проект с Modrinth (мод, ресурспак, шейдер, датапак).
/// Поля повторяют ответы https://api.modrinth.com/v2: у поиска id приходит как project_id,
/// у карточки проекта — как id, поэтому оба варианта разбираются в одно свойство.
/// </summary>
public sealed class ModrinthProject
{
    [JsonPropertyName("project_id")] public string? ProjectIdAlias { get; set; }
    [JsonPropertyName("id")] public string? IdAlias { get; set; }

    [JsonIgnore]
    public string Id => !string.IsNullOrWhiteSpace(ProjectIdAlias) ? ProjectIdAlias!
        : !string.IsNullOrWhiteSpace(IdAlias) ? IdAlias!
        : Slug;
    [JsonPropertyName("slug")] public string Slug { get; set; } = "";
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    [JsonPropertyName("description")] public string Description { get; set; } = "";
    [JsonPropertyName("author")] public string Author { get; set; } = "";
    [JsonPropertyName("project_type")] public string ProjectType { get; set; } = "";
    [JsonPropertyName("icon_url")] public string? IconUrlRaw { get; set; }

    [JsonPropertyName("categories")] public List<string> Categories { get; set; } = new();
    [JsonPropertyName("versions")] public List<string> GameVersions { get; set; } = new();
    [JsonPropertyName("downloads")] public long Downloads { get; set; }

    // --- Полная карточка проекта (/project/{id}) ---
    [JsonPropertyName("body")] public string Body { get; set; } = "";
    [JsonPropertyName("source_url")] public string SourceUrl { get; set; } = "";
    [JsonPropertyName("issues_url")] public string IssuesUrl { get; set; } = "";
    [JsonPropertyName("wiki_url")] public string WikiUrl { get; set; } = "";
    [JsonPropertyName("discord_url")] public string DiscordUrl { get; set; } = "";
    [JsonPropertyName("published")] public DateTime Published { get; set; }
    [JsonPropertyName("updated")] public DateTime Updated { get; set; }
    [JsonPropertyName("license")]
    [JsonConverter(typeof(ModrinthLicenseConverter))]
    public ModrinthLicense? License { get; set; }
    [JsonPropertyName("client_side")] public string ClientSide { get; set; } = "";
    [JsonPropertyName("server_side")] public string ServerSide { get; set; } = "";

    [JsonIgnore] public string IconUrl => IconUrlRaw ?? "";

    /// <summary>«2,4 млн скачиваний · optimization · fabric» — строка под описанием.</summary>
    [JsonIgnore]
    public string Meta
    {
        get
        {
            var parts = new List<string>();
            if (Downloads > 0) parts.Add(FormatDownloads(Downloads) + " скачиваний");
            parts.AddRange(Categories.Where(c => !string.IsNullOrWhiteSpace(c)).Take(4));
            if (!string.IsNullOrWhiteSpace(Author)) parts.Add(Author);
            return string.Join(" · ", parts);
        }
    }

    [JsonIgnore] public bool HasIcon => !string.IsNullOrWhiteSpace(IconUrl);

    /// <summary>Раздел страницы проекта на modrinth.com.</summary>
    [JsonIgnore]
    public string WebPath => ProjectType switch
    {
        "resourcepack" => "resourcepack",
        "shader" => "shader",
        "datapack" => "datapack",
        "modpack" => "modpack",
        "plugin" => "plugin",
        _ => "mod",
    };

    /// <summary>Страница проекта в браузере.</summary>
    [JsonIgnore]
    public string WebUrl =>
        "https://modrinth.com/" + WebPath + "/" + (string.IsNullOrWhiteSpace(Slug) ? Id : Slug);

    [JsonIgnore]
    public string DownloadsText => Downloads > 0 ? FormatDownloads(Downloads) + " скачиваний" : "";

    [JsonIgnore]
    public string AuthorText => Author;

    [JsonIgnore] public bool HasAuthor => !string.IsNullOrWhiteSpace(Author);

    public static string FormatDownloads(long value) => value switch
    {
        >= 1_000_000 => $"{value / 1_000_000.0:0.#} млн",
        >= 1_000 => $"{value / 1_000.0:0.#} тыс",
        _ => value.ToString(),
    };
}

/// <summary>Лицензия проекта Modrinth.</summary>
public sealed class ModrinthLicense
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("url")] public string Url { get; set; } = "";
}

/// <summary>
/// Лицензия приходит по-разному: в поиске это строка ("lgpl-3"), в карточке проекта —
/// объект {"id":"...","name":"...","url":"..."}. Конвертер понимает оба варианта.
/// </summary>
public sealed class ModrinthLicenseConverter : JsonConverter<ModrinthLicense>
{
    public override ModrinthLicense? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.Null:
                return null;

            case JsonTokenType.String:
            {
                string id = reader.GetString() ?? "";
                return new ModrinthLicense { Id = id, Name = id };
            }

            case JsonTokenType.StartObject:
            {
                using var doc = JsonDocument.ParseValue(ref reader);
                var root = doc.RootElement;

                string Get(string name) =>
                    root.ValueKind == JsonValueKind.Object &&
                    root.TryGetProperty(name, out var value) &&
                    value.ValueKind == JsonValueKind.String
                        ? value.GetString() ?? ""
                        : "";

                string id = Get("id");
                string name = Get("name");
                return new ModrinthLicense { Id = id, Name = string.IsNullOrWhiteSpace(name) ? id : name, Url = Get("url") };
            }

            default:
                reader.Skip();
                return null;
        }
    }

    public override void Write(Utf8JsonWriter writer, ModrinthLicense value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        writer.WriteString("id", value.Id);
        writer.WriteString("name", value.Name);
        writer.WriteString("url", value.Url);
        writer.WriteEndObject();
    }
}

/// <summary>Данные для страницы проекта в лаунчере.</summary>
public sealed class ModrinthProjectDetails
{
    public ModrinthProject Project { get; set; } = new();
    public ModrinthVersion? Version { get; set; }
    public List<ModrinthProject> Dependencies { get; } = new();
    public bool VersionAvailable => Version != null;

    public string VersionText => Version == null
        ? "Нет версии под эту сборку"
        : $"Версия {Version.Label}" +
          (Version.GameVersions.Count > 0 ? " · " + string.Join(", ", Version.GameVersions.Take(3)) : "") +
          (Version.Loaders.Count > 0 ? " · " + string.Join("/", Version.Loaders.Take(3)) : "");
}

/// <summary>Раздел Modrinth из /tag/project_type (моды, ресурспаки, шейдеры, датапаки).</summary>
public sealed class ModrinthProjectType
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("project_type")] public string ProjectType { get; set; } = "";
    [JsonPropertyName("header")] public string Header { get; set; } = "";

    /// <summary>Куда складывать файлы внутри инстанса (пусто — установка не поддерживается).</summary>
    [JsonIgnore]
    public string TargetFolder => Name switch
    {
        "mod" => "mods",
        "resourcepack" => "resourcepacks",
        "shader" => "shaderpacks",
        "datapack" => "datapacks",
        _ => "",
    };

    [JsonIgnore]
    public string DisplayName => Name switch
    {
        "mod" => "Моды",
        "resourcepack" => "Ресурспаки",
        "shader" => "Шейдеры",
        "datapack" => "Датапаки",
        "modpack" => "Модпаки",
        "plugin" => "Плагины",
        _ => string.IsNullOrWhiteSpace(Header) ? Name : Header,
    };

    [JsonIgnore] public bool CanInstall => TargetFolder.Length > 0;
}

/// <summary>Категория Modrinth для фильтра внутри раздела.</summary>
public sealed class ModrinthCategory
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("project_type")] public string ProjectType { get; set; } = "";
    [JsonPropertyName("header")] public string Header { get; set; } = "";

    [JsonIgnore]
    public string DisplayName
    {
        get
        {
            if (string.IsNullOrWhiteSpace(Name)) return "";
            return char.ToUpperInvariant(Name[0]) + Name[1..];
        }
    }
}

public sealed class ModrinthVersion
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("project_id")] public string ProjectId { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("version_number")] public string VersionNumber { get; set; } = "";
    [JsonPropertyName("version_type")] public string VersionType { get; set; } = "";
    [JsonPropertyName("game_versions")] public List<string> GameVersions { get; set; } = new();
    [JsonPropertyName("loaders")] public List<string> Loaders { get; set; } = new();
    [JsonPropertyName("files")] public List<ModrinthFile> Files { get; set; } = new();
    [JsonPropertyName("dependencies")] public List<ModrinthDependency> Dependencies { get; set; } = new();
    [JsonPropertyName("date_published")] public DateTime DatePublished { get; set; }

    [JsonIgnore]
    public ModrinthFile? PrimaryFile =>
        Files.FirstOrDefault(f => f.Primary && f.Url.Length > 0) ??
        Files.FirstOrDefault(f => f.Url.Length > 0);

    [JsonIgnore] public string Label => string.IsNullOrWhiteSpace(VersionNumber) ? Name : VersionNumber;
}

public sealed class ModrinthFile
{
    [JsonPropertyName("url")] public string Url { get; set; } = "";
    [JsonPropertyName("filename")] public string FileName { get; set; } = "";
    [JsonPropertyName("primary")] public bool Primary { get; set; }
    [JsonPropertyName("size")] public long Size { get; set; }
    [JsonPropertyName("hashes")] public ModrinthHashes Hashes { get; set; } = new();
}

public sealed class ModrinthHashes
{
    [JsonPropertyName("sha1")] public string Sha1 { get; set; } = "";
    [JsonPropertyName("sha512")] public string Sha512 { get; set; } = "";
}

public sealed class ModrinthDependency
{
    [JsonPropertyName("version_id")] public string? VersionId { get; set; }
    [JsonPropertyName("project_id")] public string? ProjectId { get; set; }
    [JsonPropertyName("dependency_type")] public string DependencyType { get; set; } = "";

    [JsonIgnore] public bool Required => string.Equals(DependencyType, "required", StringComparison.OrdinalIgnoreCase);
}

/// <summary>Результат установки файла с Modrinth.</summary>
public sealed class ModrinthInstallResult
{
    public string ProjectTitle { get; init; } = "";
    public string Version { get; init; } = "";
    public string FileName { get; init; } = "";
    public string TargetFolder { get; init; } = "";
    public bool Skipped { get; init; }
    public List<string> Dependencies { get; } = new();

    public string Summary => Skipped
        ? $"«{ProjectTitle}» уже установлен"
        : $"«{ProjectTitle}» {Version} → {TargetFolder}";
}
