using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using NingLauncher.Models;

namespace NingLauncher.Services;

/// <summary>Параметры поиска по Modrinth (повторяет поиск официального лаунчера Modrinth).</summary>
public sealed class ModrinthSearchQuery
{
    public string ProjectType { get; init; } = "mod";
    public string Query { get; init; } = "";

    /// <summary>relevance | downloads | follows | newest | updated.</summary>
    public string Index { get; init; } = "relevance";

    /// <summary>Выбранные категории Modrinth (facet categories:&lt;name&gt;).</summary>
    public List<string> Categories { get; init; } = new();

    /// <summary>Версия игры и загрузчик инстанса — идут в facets, как в Modrinth App.</summary>
    public string GameVersion { get; init; } = "";
    public string Loader { get; init; } = "";

    public int Limit { get; init; } = 20;
    public int Offset { get; init; }
}

/// <summary>
/// Клиент публичного API Modrinth (https://api.modrinth.com/v2).
/// Список разделов и категорий берётся из /tag/project_type и /tag/category — тех же,
/// что использует официальный лаунчер Modrinth, а не из захардкоженного списка.
/// </summary>
public static class ModrinthClient
{
    private const string DefaultApiBase = "https://api.modrinth.com/v2/";

    /// <summary>Отладка/тесты: NINGLAUNCHER_MODRINTH_API подменяет адрес API (локальный мок).</summary>
    private static string ApiBase
    {
        get
        {
            var custom = Environment.GetEnvironmentVariable("NINGLAUNCHER_MODRINTH_API");
            if (string.IsNullOrWhiteSpace(custom)) return DefaultApiBase;
            return custom.EndsWith('/') ? custom : custom + "/";
        }
    }

    private static readonly HttpClient Http = CreateClient();

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    // Ответы справочников кэшируются на время работы лаунчера: они меняются редко.
    private static readonly object CacheLock = new();
    private static List<ModrinthProjectType>? _projectTypes;
    private static readonly Dictionary<string, List<ModrinthCategory>> CategoryCache = new(StringComparer.OrdinalIgnoreCase);

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(2) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("NingLauncher/3.3.2 (NingMine launcher; modrinth integration)");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        return client;
    }

    /// <summary>Разделы контента Modrinth, которые лаунчер умеет устанавливать в инстанс.</summary>
    public static async Task<List<ModrinthProjectType>> GetProjectTypesAsync(CancellationToken ct = default)
    {
        lock (CacheLock)
        {
            if (_projectTypes != null) return _projectTypes;
        }

        try
        {
            var list = await GetJsonAsync<List<ModrinthProjectType>>("tag/project_type", ct) ?? new();
            var supported = list.Where(t => t.TargetFolder.Length > 0).ToList();

            // Порядок как в официальном лаунчере Modrinth: моды, ресурспаки, шейдеры, датапаки.
            var order = new[] { "mod", "resourcepack", "shader", "datapack" };
            supported = supported
                .OrderBy(t => Array.IndexOf(order, t.Name) is var i && i < 0 ? 99 : i)
                .ToList();

            if (supported.Count == 0) supported = FallbackProjectTypes();

            lock (CacheLock) _projectTypes = supported;
            return supported;
        }
        catch (Exception ex)
        {
            Log.Info($"[Modrinth] Не удалось получить разделы: {ex.Message}");
            return FallbackProjectTypes();
        }
    }

    private static List<ModrinthProjectType> FallbackProjectTypes() => new()
    {
        new ModrinthProjectType { Name = "mod", ProjectType = "mod", Header = "Моды" },
        new ModrinthProjectType { Name = "resourcepack", ProjectType = "resourcepack", Header = "Ресурспаки" },
        new ModrinthProjectType { Name = "shader", ProjectType = "shader", Header = "Шейдеры" },
        new ModrinthProjectType { Name = "datapack", ProjectType = "datapack", Header = "Датапаки" },
    };

    /// <summary>Категории раздела (для чипов-фильтров).</summary>
    public static async Task<List<ModrinthCategory>> GetCategoriesAsync(string projectType, CancellationToken ct = default)
    {
        lock (CacheLock)
        {
            if (CategoryCache.TryGetValue(projectType, out var cached)) return cached;
        }

        try
        {
            var list = await GetJsonAsync<List<ModrinthCategory>>("tag/category", ct) ?? new();
            var filtered = list
                .Where(c => string.Equals(c.ProjectType, projectType, StringComparison.OrdinalIgnoreCase))
                .Where(c => !string.IsNullOrWhiteSpace(c.Name))
                .ToList();

            lock (CacheLock) CategoryCache[projectType] = filtered;
            return filtered;
        }
        catch (Exception ex)
        {
            Log.Info($"[Modrinth] Не удалось получить категории {projectType}: {ex.Message}");
            return new List<ModrinthCategory>();
        }
    }

    /// <summary>Поиск проектов. Фильтры по версии игры/загрузчику уходят в facets.</summary>
    public static async Task<List<ModrinthProject>> SearchAsync(ModrinthSearchQuery query, CancellationToken ct = default)
    {
        var facets = new List<List<string>> { new() { "project_type:" + query.ProjectType } };

        foreach (var category in query.Categories.Where(c => !string.IsNullOrWhiteSpace(c)))
            facets.Add(new List<string> { "categories:" + category });

        if (!string.IsNullOrWhiteSpace(query.GameVersion))
            facets.Add(new List<string> { "versions:" + query.GameVersion });

        // Загрузчики — категории Modrinth, но только у модов и модпаков.
        if (!string.IsNullOrWhiteSpace(query.Loader) &&
            query.ProjectType is "mod" or "modpack")
        {
            facets.Add(new List<string> { "categories:" + query.Loader });
        }

        var url = new StringBuilder(ApiBase)
            .Append("search?query=").Append(Uri.EscapeDataString(query.Query ?? ""))
            .Append("&index=").Append(Uri.EscapeDataString(query.Index))
            .Append("&offset=").Append(query.Offset)
            .Append("&limit=").Append(Math.Clamp(query.Limit, 1, 100))
            .Append("&facets=").Append(Uri.EscapeDataString(JsonSerializer.Serialize(facets)));

        var response = await GetJsonAsync<ModrinthSearchResponse>(url.ToString(), ct);
        return response?.Hits ?? new List<ModrinthProject>();
    }

    private sealed class ModrinthSearchResponse
    {
        [System.Text.Json.Serialization.JsonPropertyName("hits")]
        public List<ModrinthProject> Hits { get; set; } = new();

        [System.Text.Json.Serialization.JsonPropertyName("total_hits")]
        public long TotalHits { get; set; }
    }

    /// <summary>Ссылка ведёт на Modrinth (сайт или CDN с файлами).</summary>
    public static bool IsModrinthUrl(string? url) =>
        !string.IsNullOrWhiteSpace(url) && url.Contains("modrinth.com", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Достаёт id проекта из ссылки Modrinth:
    /// https://cdn.modrinth.com/data/&lt;id&gt;/versions/... или https://modrinth.com/mod/&lt;slug&gt;.
    /// </summary>
    public static string ExtractProjectId(string? url)
    {
        if (!IsModrinthUrl(url)) return "";

        var data = Regex.Match(url!, @"/data/([A-Za-z0-9]{5,})/", RegexOptions.IgnoreCase);
        if (data.Success) return data.Groups[1].Value;

        var page = Regex.Match(url!,
            @"modrinth\.com/(?:mod|resourcepack|shader|datapack|modpack|plugin)/([A-Za-z0-9_\-]+)",
            RegexOptions.IgnoreCase);

        return page.Success ? page.Groups[1].Value : "";
    }

    /// <summary>Проект Modrinth по id/slug.</summary>
    public static async Task<ModrinthProject?> GetProjectAsync(string idOrSlug, CancellationToken ct = default) =>
        await GetJsonAsync<ModrinthProject>("project/" + Uri.EscapeDataString(idOrSlug), ct);

    /// <summary>Конкретная версия по её id (нужна для зависимостей, где указан только version_id).</summary>
    public static async Task<ModrinthVersion?> GetVersionAsync(string versionId, CancellationToken ct = default) =>
        await GetJsonAsync<ModrinthVersion>("version/" + Uri.EscapeDataString(versionId), ct);

    /// <summary>Проект уже стоит в инстансе (через Modrinth или как мод официального списка).</summary>
    public static bool IsProjectInstalled(Instance instance, string projectId)
    {
        if (string.IsNullOrWhiteSpace(projectId)) return false;

        return ModrinthStore.List(instance).Any(i =>
            string.Equals(i.ProjectId, projectId, StringComparison.OrdinalIgnoreCase) &&
            ModrinthStore.FileExists(instance, i));
    }

    /// <summary>Скачивает проект по id/slug (для модов официального списка, у которых файл с Modrinth).</summary>
    public static async Task<ModrinthInstallResult> InstallProjectAsync(Instance instance, string projectRef,
        string mcVersion, string loader, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        var project = await GetProjectAsync(projectRef, ct)
                      ?? throw new InvalidOperationException($"Проект Modrinth «{projectRef}» не найден");

        return await InstallAsync(instance, project, mcVersion, loader, progress, ct);
    }

    /// <summary>Страница проекта: полное описание, версия под сборку и обязательные зависимости.</summary>
    public static async Task<ModrinthProjectDetails> LoadDetailsAsync(ModrinthProject project,
        string mcVersion, string loader, CancellationToken ct = default)
    {
        var details = new ModrinthProjectDetails { Project = project };

        try
        {
            var full = await GetProjectAsync(project.Id, ct);
            if (full != null)
            {
                if (string.IsNullOrWhiteSpace(full.ProjectType)) full.ProjectType = project.ProjectType;
                if (string.IsNullOrWhiteSpace(full.IconUrlRaw)) full.IconUrlRaw = project.IconUrlRaw;
                if (string.IsNullOrWhiteSpace(full.Description)) full.Description = project.Description;
                if (string.IsNullOrWhiteSpace(full.Author)) full.Author = project.Author;
                if (full.Downloads == 0) full.Downloads = project.Downloads;
                details.Project = full;
            }
        }
        catch (Exception ex)
        {
            Log.Info($"[Modrinth] Карточка {project.Id}: {ex.Message}");
        }

        try
        {
            details.Version = await FindVersionAsync(details.Project, mcVersion, loader, ct);
        }
        catch (Exception ex)
        {
            Log.Info($"[Modrinth] Версии {project.Id}: {ex.Message}");
        }

        if (details.Version != null)
        {
            var required = details.Version.Dependencies.Where(d => d.Required).ToList();

            var resolved = await Task.WhenAll(required.Select(d => ResolveDependencyProjectAsync(d, ct)));
            details.Dependencies.AddRange(resolved.Where(p => p != null)!);
        }

        return details;
    }

    private static async Task<ModrinthProject?> ResolveDependencyProjectAsync(ModrinthDependency dependency,
        CancellationToken ct)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(dependency.ProjectId))
                return await GetProjectAsync(dependency.ProjectId!, ct);

            if (!string.IsNullOrWhiteSpace(dependency.VersionId))
            {
                var version = await GetVersionAsync(dependency.VersionId!, ct);
                if (!string.IsNullOrWhiteSpace(version?.ProjectId))
                    return await GetProjectAsync(version!.ProjectId, ct);
            }
        }
        catch (Exception ex)
        {
            Log.Info($"[Modrinth] Зависимость {dependency.ProjectId ?? dependency.VersionId}: {ex.Message}");
        }

        return null;
    }

    /// <summary>
    /// Подходящая версия проекта: сначала с фильтрами по игре/загрузчику, затем самая свежая.
    /// </summary>
    public static async Task<ModrinthVersion?> FindVersionAsync(ModrinthProject project,
        string mcVersion, string loader, CancellationToken ct = default)
    {
        bool loaderKnown = project.ProjectType is "mod" or "modpack";
        string path = "project/" + Uri.EscapeDataString(project.Id) + "/version";

        var filters = new List<string>();
        if (!string.IsNullOrWhiteSpace(mcVersion))
            filters.Add("game_versions=" + Uri.EscapeDataString(JsonSerializer.Serialize(new[] { mcVersion })));

        if (loaderKnown && !string.IsNullOrWhiteSpace(loader) &&
            !string.Equals(loader, "vanilla", StringComparison.OrdinalIgnoreCase))
        {
            filters.Add("loaders=" + Uri.EscapeDataString(JsonSerializer.Serialize(new[] { loader })));
        }

        if (filters.Count > 0)
        {
            var exact = await GetJsonAsync<List<ModrinthVersion>>(path + "?" + string.Join("&", filters), ct);
            if (exact is { Count: > 0 }) return exact[0];
        }

        var all = await GetJsonAsync<List<ModrinthVersion>>(path, ct);
        if (all == null || all.Count == 0) return null;

        // Для модов без фильтров всё равно не берём версию под другой загрузчик, если можно.
        if (loaderKnown && !string.IsNullOrWhiteSpace(loader) && !string.Equals(loader, "vanilla", StringComparison.OrdinalIgnoreCase))
        {
            var sameLoader = all.FirstOrDefault(v =>
                v.Loaders.Any(l => string.Equals(l, loader, StringComparison.OrdinalIgnoreCase)));
            if (sameLoader != null) return sameLoader;
        }

        return all[0];
    }

    /// <summary>
    /// Скачивает файл проекта в папку инстанса (mods/resourcepacks/shaderpacks/datapacks),
    /// для модов ставит обязательные зависимости и записывает состояние в mods.json.
    /// </summary>
    public static async Task<ModrinthInstallResult> InstallAsync(Instance instance, ModrinthProject project,
        string mcVersion, string loader, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        using var backupBatch = BackupService.BeginBatch();
        return await InstallCoreAsync(instance, project, mcVersion, loader, progress, new HashSet<string>(StringComparer.OrdinalIgnoreCase), ct);
    }

    private static async Task<ModrinthInstallResult> InstallCoreAsync(Instance instance, ModrinthProject project,
        string mcVersion, string loader, IProgress<string>? progress, HashSet<string> visited, CancellationToken ct)
    {
        string folder = project.ProjectType switch
        {
            "mod" => "mods",
            "resourcepack" => "resourcepacks",
            "shader" => "shaderpacks",
            "datapack" => "datapacks",
            _ => "",
        };

        if (folder.Length == 0)
            throw new InvalidOperationException($"Раздел «{project.ProjectType}» нельзя установить в инстанс");

        if (!visited.Add(project.Id))
            return new ModrinthInstallResult { ProjectTitle = project.Title, Skipped = true };

        progress?.Report($"Ищу версию «{project.Title}»…");
        var version = await FindVersionAsync(project, mcVersion, loader, ct)
                      ?? throw new InvalidOperationException($"Для «{project.Title}» нет версии под {mcVersion} {loader}".Trim());

        var file = version.PrimaryFile
                   ?? throw new InvalidOperationException($"У версии «{version.Label}» нет файла для скачивания");

        string targetDir = folder == "mods" ? instance.ModsDir : Path.Combine(instance.Dir, folder);
        Directory.CreateDirectory(targetDir);

        string fileName = SanitizeFileName(file.FileName, folder);
        string target = Path.Combine(targetDir, fileName);

        bool skipDownload = File.Exists(target) && file.Size > 0 && new FileInfo(target).Length == file.Size;
        if (skipDownload && !string.IsNullOrWhiteSpace(file.Hashes.Sha512))
            skipDownload = await FileHashes.MatchesAsync(target, file.Hashes.Sha512, "SHA512", ct);
        var result = new ModrinthInstallResult
        {
            ProjectTitle = project.Title,
            Version = version.Label,
            FileName = fileName,
            TargetFolder = folder,
            Skipped = skipDownload,
        };

        if (!result.Skipped)
        {
            await BackupService.BeforeModChangeAsync(instance, ct);
            progress?.Report($"Скачиваю «{project.Title}» {version.Label}…");

            byte[] bytes;
            try
            {
                bytes = await DownloadManager.Shared.GetBytesAsync(file.Url, "Modrinth", ct);
            }
            catch (HttpRequestException ex)
            {
                Log.Info($"[Modrinth] Скачивание {file.Url}: {ex.Message}");
                throw new InvalidOperationException("Не удалось скачать файл с Modrinth. Проверьте интернет и попробуйте снова.");
            }

            if (file.Size > 0 && bytes.Length != file.Size)
                throw new InvalidOperationException($"Размер файла не совпал: ожидалось {file.Size}, получено {bytes.Length}");

            if (!string.IsNullOrWhiteSpace(file.Hashes.Sha512))
            {
                string sha512 = Convert.ToHexString(SHA512.HashData(bytes));
                if (!string.Equals(sha512, file.Hashes.Sha512, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Контрольная сумма SHA-512 файла не совпала");
            }

            await SafeFiles.WriteAtomicAsync(target, bytes, ct);
            Log.Info($"[Modrinth] Установлен {project.Slug} {version.Label} → {target}");
        }
        else
        {
            Log.Info($"[Modrinth] {project.Slug} {version.Label} уже на месте");
        }

        // Preserve the previous mod instead of leaving two versions active or deleting it.
        var previous = ModrinthStore.List(instance).FirstOrDefault(p => p.ProjectId == project.Id && p.ProjectType == "mod");
        if (folder == "mods" && previous != null && previous.FileName != fileName &&
            Path.GetFileName(previous.FileName) == previous.FileName)
        {
            string old = SafeFiles.Under(targetDir, previous.FileName);
            bool disabled = !File.Exists(old) && File.Exists(old + ".disabled");
            if (File.Exists(old) || File.Exists(old + ".disabled"))
            {
                await BackupService.BeforeModChangeAsync(instance, ct);
                if (disabled && File.Exists(target + ".disabled")) throw new IOException("Новая версия уже отключена: проверьте файлы мода вручную.");
                string archive = SafeFiles.Under(BackupService.Root(instance), "replaced");
                Directory.CreateDirectory(archive);
                foreach (string original in new[] { old, old + ".disabled" })
                    if (File.Exists(original))
                    {
                        SafeFiles.RejectLinks(original);
                        File.Move(original, Path.Combine(archive, Guid.NewGuid().ToString("N") + "-" + Path.GetFileName(original)));
                    }
                if (disabled) File.Move(target, target + ".disabled");
                InstanceHealthService.Forget(instance, "mods/" + previous.FileName);
            }
        }
        if (!string.IsNullOrWhiteSpace(file.Hashes.Sha512))
            InstanceHealthService.Record(instance, folder + "/" + fileName, file.Url, file.Hashes.Sha512, "SHA512");
        if (folder == "mods")
            SaveModState(instance, project, version, fileName);
        else
            SavePackState(instance, project, version, fileName);

        // Обязательные зависимости: официальный лаунчер тоже их доставляет.
        foreach (var dependency in version.Dependencies.Where(d => d.Required))
        {
            try
            {
                var depProject = await ResolveDependencyProjectAsync(dependency, ct);
                if (depProject == null || !string.Equals(depProject.ProjectType, "mod", StringComparison.OrdinalIgnoreCase)) continue;

                // Уже установлен (например, как зависимость другого мода) — не качаем второй раз.
                if (IsProjectInstalled(instance, depProject.Id))
                {
                    result.Dependencies.Add(depProject.Title + " (уже установлен)");
                    continue;
                }

                var depResult = await InstallCoreAsync(instance, depProject, mcVersion, loader, progress, visited, ct);
                if (!depResult.Skipped) result.Dependencies.Add(depProject.Title);
            }
            catch (Exception ex)
            {
                Log.Info($"[Modrinth] Зависимость {dependency.ProjectId}: {ex.Message}");
            }
        }

        return result;
    }

    /// <summary>Запись в modrinth.json, чтобы мод с Modrinth появился в списке установленных.</summary>
    private static void SaveModState(Instance instance, ModrinthProject project, ModrinthVersion version, string fileName) =>
        SaveState(instance, "mod", project, version, fileName);

    private static void SavePackState(Instance instance, ModrinthProject project, ModrinthVersion version, string fileName) =>
        SaveState(instance, project.ProjectType, project, version, fileName);

    private static void SaveState(Instance instance, string projectType, ModrinthProject project,
        ModrinthVersion version, string fileName)
    {
        ModrinthStore.AddOrUpdate(instance, new ModrinthInstalledItem
        {
            ProjectId = project.Id,
            Slug = project.Slug,
            ProjectType = projectType,
            Title = string.IsNullOrWhiteSpace(project.Title) ? project.Slug : project.Title,
            Version = version.Label,
            FileName = fileName,
            IconUrl = project.IconUrl,
            InstalledAt = DateTime.UtcNow,
        });
    }

    private static string SanitizeFileName(string name, string folder)
    {
        string fallbackExtension = folder switch
        {
            "resourcepacks" or "shaderpacks" or "datapacks" => ".zip",
            _ => ".jar",
        };

        var invalid = Path.GetInvalidFileNameChars();
        string cleaned = new string((name ?? "").Select(c => invalid.Contains(c) || c == '/' || c == '\\' ? '_' : c).ToArray()).Trim();

        if (string.IsNullOrWhiteSpace(cleaned))
            cleaned = "modrinth" + fallbackExtension;

        if (!cleaned.Contains('.'))
            cleaned += fallbackExtension;

        return cleaned;
    }

    private static async Task<T?> GetJsonAsync<T>(string url, CancellationToken ct)
    {
        // Справочники и версии запрашиваются относительными путями — добавляем базовый адрес API.
        string full = url.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? url : ApiBase + url;

        HttpResponseMessage response;

        try
        {
            response = await Http.GetAsync(full, ct);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new InvalidOperationException("Modrinth не ответил вовремя. Попробуйте ещё раз.");
        }
        catch (HttpRequestException ex)
        {
            Log.Info($"[Modrinth] Сеть: {ex.Message}");
            throw new InvalidOperationException("Не удалось подключиться к Modrinth. Проверьте интернет и попробуйте снова.");
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                string reason = response.StatusCode switch
                {
                    HttpStatusCode.TooManyRequests => "Modrinth временно ограничил запросы, попробуйте через минуту",
                    HttpStatusCode.NotFound => "На Modrinth ничего не найдено",
                    HttpStatusCode.ServiceUnavailable or HttpStatusCode.BadGateway => "Modrinth недоступен, попробуйте позже",
                    _ => $"Modrinth вернул ошибку {(int)response.StatusCode}",
                };

                throw new InvalidOperationException(reason);
            }

            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            return await JsonSerializer.DeserializeAsync<T>(stream, JsonOptions, ct);
        }
    }
}
