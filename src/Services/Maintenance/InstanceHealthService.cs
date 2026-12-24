using System.Security.Cryptography;
using System.Text.Json;
namespace NingLauncher.Services;
public sealed record HealthItem(string Path, string Status, bool Repairable, ManagedFileRecord? Record = null, bool Library = false)
{
    public string Summary => $"{Path} — {Status}";
}
public static class InstanceHealthService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };
    public static void Record(Instance instance, string path, string url, string hash, string algorithm)
    {
        SafeFiles.Under(instance.Dir, path);
        instance.ManagedFiles.RemoveAll(f => f.Path.Equals(path, StringComparison.OrdinalIgnoreCase));
        instance.ManagedFiles.Add(new() { Path = path, Url = url, Hash = hash, Algorithm = algorithm });
        InstanceStore.SaveManifest(instance);
    }
    public static void Forget(Instance instance, string path)
    {
        instance.ManagedFiles.RemoveAll(f => f.Path.Equals(path, StringComparison.OrdinalIgnoreCase));
        InstanceStore.SaveManifest(instance);
    }
    public static async Task<List<HealthItem>> CheckAsync(Instance instance, CancellationToken ct = default)
    {
        var result = new List<HealthItem>();
        var records = instance.ManagedFiles.ToList();
        // Pre-3.6 catalog records have hashes but no pinned URL; detect without guessing a replacement.
        foreach (var old in ModStateStore.Load(instance).Mods.Values.Where(m => m.Sha256.Length > 0))
            if (!records.Any(r => r.Path.Equals("mods/" + old.FileName, StringComparison.OrdinalIgnoreCase)))
                records.Add(new() { Path = "mods/" + old.FileName, Hash = old.Sha256 });
        var known = records.Select(r => r.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var record in records)
        {
            ct.ThrowIfCancellationRequested();
            string path = SafeFiles.Under(instance.Dir, record.Path);
            string category = Path.GetRelativePath(instance.Dir, path).Replace('\\', '/').Split('/')[0].ToLowerInvariant();
            bool mutable = category is "config" or "saves";
            if (category == "mods" && !File.Exists(path) && File.Exists(path + ".disabled")) path += ".disabled";
            bool exists = File.Exists(path);
            bool matches = exists && !string.IsNullOrEmpty(record.Hash) && await FileHashes.MatchesAsync(path, record.Hash, record.Algorithm, ct);
            result.Add(new(record.Path, matches ? "OK" : string.IsNullOrEmpty(record.Hash) ? "Нет эталонного хеша: не проверен" : mutable ? "Пользовательские данные: изменены/отсутствуют; только восстановление снимка"
                : exists ? "Хеш не совпал" : "Отсутствует", !matches && !mutable && (category is "mods" or "libraries") && IsHttps(record.Url) && record.Hash.Length > 0, record));
        }
        foreach (string folder in new[] { "mods", "config", "saves", "libraries" })
        {
            string root = SafeFiles.Under(instance.Dir, folder);
            if (!Directory.Exists(root)) { result.Add(new(folder + "/", "Каталог отсутствует (может быть ещё не создан игрой)", false)); continue; }
            int untracked = 0;
            foreach (var file in SafeFiles.Files(root))
            {
                ct.ThrowIfCancellationRequested();
                string relative = Path.GetRelativePath(instance.Dir, file).Replace('\\', '/');
                if (known.Contains(relative) || relative.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase) && known.Contains(relative[..^9])) continue;
                if (folder == "mods" && file.EndsWith(".jar", StringComparison.OrdinalIgnoreCase))
                {
                    // Identify only an exact existing file. Never infer a missing/corrupt mod's latest version.
                    try
                    {
                        await using var stream = File.OpenRead(file);
                        string hash = Convert.ToHexString(await SHA512.HashDataAsync(stream, ct)).ToLowerInvariant();
                        using var response = await Http.GetAsync("https://api.modrinth.com/v2/version_file/" + hash + "?algorithm=sha512", ct);
                        if (response.IsSuccessStatusCode)
                        {
                            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
                            var match = json.RootElement.GetProperty("files").EnumerateArray().FirstOrDefault(f =>
                                f.GetProperty("hashes").GetProperty("sha512").GetString() == hash);
                            if (match.ValueKind != JsonValueKind.Undefined)
                            {
                                Record(instance, relative, match.GetProperty("url").GetString()!, hash, "SHA512");
                                result.Add(new(relative, "OK · Modrinth", false)); continue;
                            }
                        }
                    }
                    catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
                    { result.Add(new(relative, "Modrinth недоступен: не проверен", false)); continue; }
                }
                untracked++;
            }
            if (untracked > 0) result.Add(new(folder + "/", $"Без эталонного хеша: {untracked}; не считаются повреждёнными", false));
        }
        await CheckLibraries(instance, result, ct);
        return result;
    }
    private static bool IsHttps(string url) => Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == "https";
    private static async Task CheckLibraries(Instance instance, List<HealthItem> result, CancellationToken ct)
    {
        string versions = instance.IsExternal ? Path.Combine(instance.Dir, "versions") : Paths.SharedVersions;
        string libraries = instance.IsExternal ? Path.Combine(instance.Dir, "libraries") : Paths.SharedLibraries;
        string id = instance.VersionId;
        var visited = new HashSet<string>();
        while (!string.IsNullOrWhiteSpace(id) && visited.Add(id) && visited.Count <= 8)
        {
            string manifest = SafeFiles.Under(versions, id + "/" + id + ".json");
            if (!File.Exists(manifest)) { result.Add(new("manifest/" + id, "Манифест отсутствует; используйте «Починить файлы игры»", false)); break; }
            using var json = JsonDocument.Parse(await File.ReadAllTextAsync(manifest, ct));
            if (json.RootElement.TryGetProperty("libraries", out var libs))
                foreach (var lib in libs.EnumerateArray())
                {
                    if (!Allowed(lib) || !lib.TryGetProperty("downloads", out var downloads) || !downloads.TryGetProperty("artifact", out var artifact)) continue;
                    if (!artifact.TryGetProperty("path", out var p) || !artifact.TryGetProperty("sha1", out var h)) continue;
                    string relative = p.GetString()!; string path = SafeFiles.Under(libraries, relative);
                    if (await FileHashes.MatchesAsync(path, h.GetString()!, "SHA1", ct)) continue;
                    string url = artifact.TryGetProperty("url", out var u) ? u.GetString() ?? "" : "";
                    result.Add(new("libraries/" + relative, File.Exists(path) ? "Хеш не совпал" : "Отсутствует", IsHttps(url),
                        new() { Path = relative, Url = url, Hash = h.GetString()!, Algorithm = "SHA1" }, true));
                }
            id = json.RootElement.TryGetProperty("inheritsFrom", out var parent) ? parent.GetString() ?? "" : "";
        }
    }
    private static bool Allowed(JsonElement library)
    {
        if (!library.TryGetProperty("rules", out var rules)) return true;
        bool allow = false;
        foreach (var rule in rules.EnumerateArray())
        {
            if (rule.TryGetProperty("features", out _)) continue;
            if (rule.TryGetProperty("os", out var os))
            {
                if (os.TryGetProperty("name", out var name) && name.GetString() != "windows") continue;
                if (os.TryGetProperty("arch", out var arch) && arch.GetString() != (Environment.Is64BitOperatingSystem ? "x86_64" : "x86")) continue;
                // OS-version rules are delegated to CmlLib rather than guessing.
                if (os.TryGetProperty("version", out _)) continue;
            }
            allow = rule.GetProperty("action").GetString() == "allow";
        }
        return allow;
    }
    public static async Task RepairAsync(Instance instance, IEnumerable<HealthItem> findings, CancellationToken ct = default)
    {
        if (BackupService.GameRunning?.Invoke() == true) throw new InvalidOperationException("Закройте игру перед ремонтом.");
        var fix = findings.Where(f => f.Repairable && f.Record != null).ToArray();
        if (fix.Length == 0) return;
        // Validate every target independently of the UI findings before any backup or download.
        foreach (var item in fix)
        {
            var record = item.Record!;
            if (!IsHttps(record.Url) || string.IsNullOrWhiteSpace(record.Hash)) throw new IOException("Нет безопасного эталона файла");
            if (!item.Library)
            {
                string target = SafeFiles.Under(instance.Dir, record.Path);
                string category = Path.GetRelativePath(instance.Dir, target).Replace('\\', '/').Split('/')[0].ToLowerInvariant();
                if (category is not ("mods" or "libraries")) throw new IOException("Ремонт пользовательских данных запрещён");
            }
        }
        await BackupService.CreateAsync(instance, ct);
        foreach (var item in fix)
        {
            var record = item.Record!;
            string root = item.Library ? instance.IsExternal ? Path.Combine(instance.Dir, "libraries") : Paths.SharedLibraries : instance.Dir;
            string target = SafeFiles.Under(root, record.Path);
            if (!item.Library && !File.Exists(target) && File.Exists(target + ".disabled")) target += ".disabled";
            // Preserve the damaged original separately, including mod jars (snapshot scope is saves/config).
            if (File.Exists(target))
            {
                string previous = SafeFiles.Under(Path.Combine(BackupService.Root(instance), "replaced", DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fffffff")), record.Path);
                Directory.CreateDirectory(Path.GetDirectoryName(previous)!); File.Copy(target, previous);
            }
            await DownloadManager.Shared.DownloadAsync(record.Url, target, "Проверка сборки", ct, record.Hash, record.Algorithm);
        }
    }
}
