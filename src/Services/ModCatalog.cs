using System.Text.Json;
using NingLauncher.Models;

namespace NingLauncher.Services;

public sealed class CatalogPreset
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public List<string> ModIds { get; set; } = new();
}

/// <summary>
/// Каталог модов с сайта. Поддерживает новую схему (required/presets/folders/sha256)
/// и старую (folderId + префикс pr: для пресетов), чтобы не ломаться, пока сервер не обновлён.
/// </summary>
public sealed class ModCatalog
{
    public List<ModInfo> Mods { get; } = new();
    public List<CatalogPreset> Presets { get; } = new();
    public List<ModGroup> Folders { get; } = new();
    public int Revision { get; private set; }

    /// <summary>Каталог из отладочного файла (NINGLAUNCHER_MODS_JSON), а не с сайта.</summary>
    public bool IsDebug { get; private set; }

    public static async Task<ModCatalog> LoadAsync(ApiClient api, CancellationToken ct = default, bool requireValid = false)
    {
        string? debugFile = Environment.GetEnvironmentVariable("NINGLAUNCHER_MODS_JSON");

        string json;
        bool debug = false;

        if (!requireValid && !string.IsNullOrWhiteSpace(debugFile) && File.Exists(debugFile))
        {
            json = await File.ReadAllTextAsync(debugFile, ct);
            debug = true;
            Log.Info($"[Mods] Каталог из отладочного файла: {debugFile}");
        }
        else
        {
            json = await api.GetRawAsync("mods", ct);
        }

        if (requireValid) NingLauncher.Core.Notifications.RequiredCatalog.Validate(json);
        var catalog = new ModCatalog { IsDebug = debug };
        catalog.Parse(json);
        return catalog;
    }

    private void Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        if (root.ValueKind == JsonValueKind.Array)
        {
            ParseLegacy(root);
            return;
        }

        if (root.ValueKind != JsonValueKind.Object) return;

        if (root.TryGetProperty("revision", out var rev) && rev.TryGetInt32(out int revision))
            Revision = revision;

        // Справочники папок и пресетов
        if (root.TryGetProperty("folders", out var foldersEl) && foldersEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var folder in foldersEl.EnumerateArray())
            {
                var group = new ModGroup
                {
                    Id = Str(folder, "id"),
                    DisplayName = Str(folder, "name"),
                };

                if (!string.IsNullOrEmpty(group.Id)) Folders.Add(group);
            }
        }

        if (root.TryGetProperty("presets", out var presetsEl) && presetsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var preset in presetsEl.EnumerateArray())
            {
                Presets.Add(new CatalogPreset
                {
                    Id = Str(preset, "id"),
                    Name = Str(preset, "name"),
                    Description = Str(preset, "description"),
                    ModIds = StrArray(preset, "mods", "modIds"),
                });
            }
        }

        if (root.TryGetProperty("mods", out var modsEl) && modsEl.ValueKind == JsonValueKind.Array)
            ParseMods(modsEl);

        // required может быть отдельным списком id
        if (root.TryGetProperty("required", out var requiredEl) && requiredEl.ValueKind == JsonValueKind.Array)
        {
            var requiredIds = requiredEl.EnumerateArray()
                .Select(x => x.GetString() ?? "")
                .Where(x => x.Length > 0)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            foreach (var mod in Mods.Where(m => requiredIds.Contains(m.Id)))
                mod.Required = true;
        }

        Normalize();
    }

    private void ParseLegacy(JsonElement array)
    {
        ParseMods(array);

        // Пресеты в старой схеме — папки с префиксом pr:
        foreach (var mod in Mods)
        {
            bool presetFolder = mod.FolderId.StartsWith("pr:", StringComparison.OrdinalIgnoreCase) ||
                                mod.FolderName.StartsWith("pr:", StringComparison.OrdinalIgnoreCase);

            if (!presetFolder) continue;

            string id = (mod.FolderId.StartsWith("pr:") ? mod.FolderId : mod.FolderName).Substring(3).Trim();
            string name = (mod.FolderName.StartsWith("pr:") ? mod.FolderName : mod.FolderId).Substring(3).Trim();

            if (string.IsNullOrEmpty(id)) continue;

            if (!mod.Presets.Contains(id, StringComparer.OrdinalIgnoreCase))
                mod.Presets.Add(id);

            if (Presets.All(p => !string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase)))
            {
                Presets.Add(new CatalogPreset { Id = id, Name = string.IsNullOrEmpty(name) ? id : name });
            }
        }

        Normalize();
    }

    private void ParseMods(JsonElement array)
    {
        foreach (var el in array.EnumerateArray())
        {
            if (el.ValueKind != JsonValueKind.Object) continue;

            var dependencies = DependencyRefsOf(el);

            var mod = new ModInfo
            {
                Id = Str(el, "id"),
                Name = Str(el, "name"),
                Description = Str(el, "description"),
                FolderId = Str(el, "folderId"),
                FolderName = Str(el, "folderName"),
                Url = Str(el, "url"),
                DownloadUrl = Str(el, "downloadUrl"),
                Version = Str(el, "version"),
                McVersion = Str(el, "mcVersion"),
                Loader = Str(el, "loader"),
                FileName = Str(el, "fileName"),
                Icon = Str(el, "icon"),
                EnabledByDefault = Bool(el, "enabledByDefault"),
                Required = Bool(el, "required") || Bool(el, "isRequired"),
                Sha256 = Str(el, "sha256", "fileHash", "hash"),
                FileSize = Long(el, "fileSize"),
                Presets = StrArray(el, "presets"),
                FolderIds = StrArray(el, "folders"),
                DependencyIds = dependencies.Catalog,
                ModrinthDependencyIds = dependencies.Modrinth,
                GameVersions = StrArray(el, "gameVersions", "mcVersions", "versions"),
                Loaders = StrArray(el, "loaders", "loaderTypes"),
                Source = Str(el, "source"),
                ModrinthId = ModrinthIdOf(el),
                ModrinthSlug = Str(el, "modrinthSlug", "modrinth_slug"),
            };

            if (string.IsNullOrEmpty(mod.Id)) continue;

            // Мод из официального списка, но файл отдаёт Modrinth: источник и id проекта.
            if (ModrinthClient.IsModrinthUrl(mod.DownloadUrl) || ModrinthClient.IsModrinthUrl(mod.Url))
            {
                if (string.IsNullOrWhiteSpace(mod.Source)) mod.Source = "modrinth";
                if (string.IsNullOrWhiteSpace(mod.ModrinthId))
                    mod.ModrinthId = ModrinthClient.ExtractProjectId(mod.DownloadUrl) is { Length: > 0 } fromDownload
                        ? fromDownload
                        : ModrinthClient.ExtractProjectId(mod.Url);
            }

            // Старая схема: одиночные поля mcVersion/loader.
            if (mod.GameVersions.Count == 0 && !string.IsNullOrWhiteSpace(mod.McVersion))
                mod.GameVersions.Add(mod.McVersion);

            if (mod.Loaders.Count == 0 && !string.IsNullOrWhiteSpace(mod.Loader))
                mod.Loaders.Add(mod.Loader);

            mod.GameVersions = mod.GameVersions
                .Select(v => v.Trim().ToLowerInvariant())
                .Where(v => v.Length > 0)
                .Distinct()
                .ToList();

            mod.Loaders = mod.Loaders
                .Select(ModCompat.NormalizeLoader)
                .Where(v => v.Length > 0)
                .Distinct()
                .ToList();

            // Старая схема: папка-пресет через pr:
            if (mod.FolderId.StartsWith("pr:", StringComparison.OrdinalIgnoreCase))
                mod.Presets.Add(mod.FolderId[3..].Trim());
            else if (!string.IsNullOrEmpty(mod.FolderId))
                mod.FolderIds.Add(mod.FolderId);

            if (mod.FolderNames.Count == 0 && !string.IsNullOrEmpty(mod.FolderName) &&
                !mod.FolderName.StartsWith("pr:", StringComparison.OrdinalIgnoreCase))
                mod.FolderNames.Add(mod.FolderName);

            Mods.Add(mod);
        }
    }

    /// <summary>Заполняет человекочитаемые имена пресетов и папок, справочники папок.</summary>
    private void Normalize()
    {
        var presetNames = Presets.ToDictionary(p => p.Id, p => string.IsNullOrEmpty(p.Name) ? p.Id : p.Name,
            StringComparer.OrdinalIgnoreCase);

        if (Folders.Count == 0)
        {
            foreach (var mod in Mods)
            {
                if (string.IsNullOrEmpty(mod.FolderId) || mod.FolderId.StartsWith("pr:")) continue;
                if (Folders.All(f => !string.Equals(f.Id, mod.FolderId, StringComparison.OrdinalIgnoreCase)))
                    Folders.Add(new ModGroup { Id = mod.FolderId, DisplayName = string.IsNullOrEmpty(mod.FolderName) ? mod.FolderId : mod.FolderName });
            }
        }

        var folderNames = Folders.ToDictionary(f => f.Id, f => f.DisplayName, StringComparer.OrdinalIgnoreCase);

        foreach (var mod in Mods)
        {
            mod.PresetNames = mod.Presets
                .Select(p => presetNames.TryGetValue(p, out var n) ? n : p)
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .Distinct()
                .ToList();

            mod.FolderNames = mod.FolderIds
                .Select(f => folderNames.TryGetValue(f, out var n) ? n : f)
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .Distinct()
                .ToList();

            // Старая схема: единственная папка без справочника
            if (mod.FolderNames.Count == 0 && !string.IsNullOrWhiteSpace(mod.FolderName) &&
                !mod.FolderName.StartsWith("pr:", StringComparison.OrdinalIgnoreCase))
            {
                mod.FolderNames.Add(mod.FolderName);
            }
        }
    }

    // --- Разбор JSON ---

    /// <summary>
    /// Проект Modrinth в записи каталога: "modrinth": "sodium" | {"id": "...", "slug": "..."}
    /// либо поля modrinthId / modrinthProject / modrinthSlug.
    /// </summary>
    private static string ModrinthIdOf(JsonElement el)
    {
        string direct = Str(el, "modrinthId", "modrinthProject", "modrinthSlug");
        if (!string.IsNullOrWhiteSpace(direct)) return direct;

        if (!el.TryGetProperty("modrinth", out var value)) return "";

        if (value.ValueKind == JsonValueKind.String) return value.GetString() ?? "";
        if (value.ValueKind == JsonValueKind.Object) return Str(value, "id", "project", "projectId", "slug");

        return "";
    }

    private static string Str(JsonElement el, params string[] names)
    {
        foreach (var name in names)
        {
            if (!el.TryGetProperty(name, out var value)) continue;
            if (value.ValueKind == JsonValueKind.String) return value.GetString() ?? "";
        }

        return "";
    }

    private static bool Bool(JsonElement el, string name) =>        el.TryGetProperty(name, out var value) && value.ValueKind is JsonValueKind.True;

    private static long Long(JsonElement el, string name) =>
        el.TryGetProperty(name, out var value) && value.TryGetInt64(out var result) ? result : 0;

    private static List<string> StrArray(JsonElement el, params string[] names)
    {
        foreach (var name in names)
        {
            if (!el.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.Array) continue;
            return value.EnumerateArray()
                .Where(x => x.ValueKind == JsonValueKind.String)
                .Select(x => x.GetString() ?? "")
                .Where(x => x.Length > 0)
                .ToList();
        }

        return new List<string>();
    }

    /// <summary>
    /// Зависимости: массив строк ("id") или объектов {"id": "...", "required": true}.
    /// Обязательные (required по умолчанию true) пойдут в набор автоматически.
    /// Запись вида {"modrinth": "sodium"} или {"source":"modrinth","id":"sodium"} — зависимость
    /// с Modrinth: лаунчер подберёт её версию под инстанс и скачает отдельно.
    /// </summary>
    private static (List<string> Catalog, List<string> Modrinth) DependencyRefsOf(JsonElement el)
    {
        var catalog = new List<string>();
        var modrinth = new List<string>();

        void Add(JsonElement dep)
        {
            if (dep.ValueKind == JsonValueKind.String)
            {
                var id = dep.GetString();
                if (!string.IsNullOrWhiteSpace(id)) catalog.Add(id);
                return;
            }

            if (dep.ValueKind != JsonValueKind.Object) return;

            string mrRef = Str(dep, "modrinth", "project", "projectId");
            bool sourceIsModrinth = string.Equals(Str(dep, "source"), "modrinth", StringComparison.OrdinalIgnoreCase);
            string depId = Str(dep, "id", "modId");

            if (mrRef.Length == 0 && sourceIsModrinth && depId.Length > 0) mrRef = depId;
            if (mrRef.Length > 0 && depId.Length == 0) depId = mrRef;

            bool required = !dep.TryGetProperty("required", out var req) || req.ValueKind != JsonValueKind.False;
            if (!required) return;

            if (mrRef.Length > 0) modrinth.Add(mrRef);
            else if (!string.IsNullOrWhiteSpace(depId)) catalog.Add(depId);
        }

        if (el.TryGetProperty("dependencies", out var deps) && deps.ValueKind == JsonValueKind.Array)
        {
            foreach (var dep in deps.EnumerateArray()) Add(dep);
        }

        if (el.TryGetProperty("modrinthDependencies", out var mrDeps) && mrDeps.ValueKind == JsonValueKind.Array)
        {
            foreach (var dep in mrDeps.EnumerateArray()) Add(dep);
        }

        return (
            catalog.Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            modrinth.Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList());
    }
}
