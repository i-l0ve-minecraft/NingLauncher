using System.Security.Cryptography;
using System.Text.Json;
using NingLauncher.Models;

namespace NingLauncher.Services;

public sealed class ModSyncReport
{
    public List<string> Installed { get; } = new();
    public List<string> Updated { get; } = new();
    public List<string> Enabled { get; } = new();
    public List<string> Disabled { get; } = new();
    public List<string> Failed { get; } = new();
    public List<string> Warnings { get; } = new();

    public bool HasFailures => Failed.Count > 0;

    public string Summary()
    {
        var parts = new List<string>();
        if (Installed.Count > 0) parts.Add($"установлено {Installed.Count}");
        if (Updated.Count > 0) parts.Add($"обновлено {Updated.Count}");
        if (Enabled.Count > 0) parts.Add($"включено {Enabled.Count}");
        if (Disabled.Count > 0) parts.Add($"выключено {Disabled.Count}");
        if (Failed.Count > 0) parts.Add($"ошибок {Failed.Count}");

        return parts.Count == 0 ? "изменений нет" : string.Join(", ", parts);
    }
}

/// <summary>
/// Установка и синхронизация модов инстанса: обязательные моды, пресеты,
/// включение/выключение, обновления. Файлы — в mods/, состояние — в mods.json.
/// </summary>
public static class ModManager
{
    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("NingLauncher/3.0");
        return client;
    }

    private static bool AllowLocalFiles =>
        !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("NINGLAUNCHER_MODS_JSON"));

    // --- Сканирование ---

    /// <summary>Собирает состояние каталога применительно к инстансу + локальные jar'ы.</summary>
    public static List<ModInfo> Scan(Instance instance, ModCatalog catalog)
    {
        var state = ModStateStore.Load(instance);
        string modsDir = instance.ModsDir;
        Directory.CreateDirectory(modsDir);

        var result = new List<ModInfo>();
        var usedFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool stateChanged = false;

        foreach (var mod in catalog.Mods)
        {
            var entry = state.Get(mod.Id);

            string fileName = SanitizeFileName(
                !string.IsNullOrWhiteSpace(entry?.FileName) ? entry.FileName : DefaultFileName(mod));

            string enabledPath = Path.Combine(modsDir, fileName);
            string disabledPath = enabledPath + ".disabled";

            // Миграция со старого лаунчера: файлы назывались «<id>.jar».
            if (!File.Exists(enabledPath) && !File.Exists(disabledPath))
            {
                string legacyName = SanitizeFileName(mod.Id + ".jar");
                string legacyEnabled = Path.Combine(modsDir, legacyName);
                string legacyDisabled = legacyEnabled + ".disabled";

                if (File.Exists(legacyEnabled) || File.Exists(legacyDisabled))
                {
                    fileName = legacyName;
                    enabledPath = legacyEnabled;
                    disabledPath = legacyDisabled;

                    // Запоминаем, что мод взят из старого формата.
                    state.Set(mod.Id, new ModStateEntry
                    {
                        Version = mod.Version,
                        FileName = legacyName,
                        Enabled = File.Exists(legacyEnabled),
                        Source = "catalog",
                        InstalledAt = entry?.InstalledAt ?? DateTime.UtcNow,
                    });

                    stateChanged = true;
                }
            }

            mod.LocalFileName = fileName;
            mod.IsInstalled = File.Exists(enabledPath) || File.Exists(disabledPath);
            mod.IsEnabled = File.Exists(enabledPath);
            mod.LocalSha256 = entry?.Sha256 ?? "";
            mod.IsUpdateAvailable = false;

            if (mod.IsInstalled)
            {
                usedFiles.Add(fileName);
                usedFiles.Add(fileName + ".disabled");

                try
                {
                    long size = new FileInfo(mod.IsEnabled ? enabledPath : disabledPath).Length;

                    if (!string.IsNullOrEmpty(mod.Sha256) && !string.IsNullOrEmpty(entry?.Sha256))
                    {
                        // Оба хэша известны — обновление определяем по ним.
                        mod.IsUpdateAvailable = !string.Equals(entry.Sha256, mod.Sha256, StringComparison.OrdinalIgnoreCase);
                    }
                    else if (mod.FileSize > 0 && size != mod.FileSize)
                    {
                        mod.IsUpdateAvailable = true;
                    }
                }
                catch (Exception ex)
                {
                    Log.Info($"[Mods] Не удалось прочитать {fileName}: {ex.Message}");
                }
            }

            result.Add(mod);
        }

        if (stateChanged) ModStateStore.Save(instance, state);

        // Моды с Modrinth: в каталоге сайта их нет, но в списке установленных они должны быть.
        AddModrinthMods(instance, catalog, usedFiles, result);

        // Файлы, которых нет в каталоге — показываем как локальные.
        foreach (var file in Directory.GetFiles(modsDir))
        {
            string name = Path.GetFileName(file);
            if (!name.EndsWith(".jar", StringComparison.OrdinalIgnoreCase) &&
                !name.EndsWith(".jar.disabled", StringComparison.OrdinalIgnoreCase))
                continue;

            if (usedFiles.Contains(name)) continue;

            bool enabled = name.EndsWith(".jar", StringComparison.OrdinalIgnoreCase);
            string displayName = enabled ? name : name[..^".disabled".Length];

            result.Add(new ModInfo
            {
                Id = "local:" + displayName,
                Name = displayName,
                Description = "Локальный файл: нет в каталоге сайта",
                IsLocal = true,
                LocalFileName = displayName,
                IsInstalled = true,
                IsEnabled = enabled,
                FileName = displayName,
            });
        }

        return result
            .OrderByDescending(m => m.Required)
            .ThenBy(m => m.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// Добавляет в результат моды, установленные с Modrinth (modrinth.json).
    /// Иначе они попали бы в «локальные файлы» без названия и иконки.
    /// </summary>
    private static void AddModrinthMods(Instance instance, ModCatalog catalog,
        HashSet<string> usedFiles, List<ModInfo> result)
    {
        string modsDir = instance.ModsDir;

        foreach (var item in ModrinthStore.List(instance))
        {
            if (!string.Equals(item.ProjectType, "mod", StringComparison.OrdinalIgnoreCase)) continue;
            if (!ModrinthStore.FileExists(instance, item)) continue;

            string fileName = SanitizeFileName(item.FileName);
            string enabledPath = Path.Combine(modsDir, fileName);
            string disabledPath = enabledPath + ".disabled";
            bool enabled = File.Exists(enabledPath);

            string id = "modrinth:" + item.ProjectId;
            if (catalog.Mods.Any(m => string.Equals(m.Id, id, StringComparison.OrdinalIgnoreCase))) continue;

            // Тот же файл уже показан как мод каталога — второй строкой не дублируем.
            if (result.Any(r => string.Equals(r.LocalFileName, fileName, StringComparison.OrdinalIgnoreCase))) continue;

            usedFiles.Add(fileName);
            usedFiles.Add(fileName + ".disabled");

            result.Add(new ModInfo
            {
                Id = id,
                Name = string.IsNullOrWhiteSpace(item.Title) ? Path.GetFileNameWithoutExtension(fileName) : item.Title,
                Description = "Modrinth" + (string.IsNullOrWhiteSpace(item.Version) ? "" : " · версия " + item.Version),
                Version = item.Version,
                FileName = fileName,
                LocalFileName = fileName,
                IsModrinth = true,
                RemoteIconUrl = item.IconUrl,
                IsInstalled = true,
                IsEnabled = enabled,
            });
        }
    }

    // --- Операции с файлами ---
    public static async Task SetEnabledAsync(Instance instance, ModInfo mod, bool enabled, CancellationToken ct = default)
    {
        await BackupService.BeforeModChangeAsync(instance, ct);
        if (mod.IsLocal)
        {
            MoveLocal(instance, mod, enabled);
            return;
        }

        if (mod.Required && !enabled)
            throw new InvalidOperationException($"«{mod.Name}» обязательный мод, его нельзя выключить.");

        string modsDir = instance.ModsDir;
        string enabledPath = Path.Combine(modsDir, mod.LocalFileName);
        string disabledPath = enabledPath + ".disabled";

        if (enabled)
        {
            if (File.Exists(disabledPath)) File.Move(disabledPath, enabledPath, true);
            else if (!File.Exists(enabledPath))
                throw new InvalidOperationException($"Файл мода «{mod.Name}» не найден.");
        }
        else
        {
            if (File.Exists(enabledPath)) File.Move(enabledPath, disabledPath, true);
        }

        var state = ModStateStore.Load(instance);
        var entry = state.Get(mod.Id);

        if (entry != null)
        {
            entry.Enabled = enabled;
            state.Set(mod.Id, entry);
            ModStateStore.Save(instance, state);
        }

        mod.IsEnabled = enabled;
        await Task.CompletedTask;
    }

    private static void MoveLocal(Instance instance, ModInfo mod, bool enabled)
    {
        string modsDir = instance.ModsDir;
        string file = Path.Combine(modsDir, mod.LocalFileName);
        string disabled = file + ".disabled";

        if (enabled)
        {
            if (File.Exists(disabled)) File.Move(disabled, file, true);
        }
        else
        {
            if (File.Exists(file)) File.Move(file, disabled, true);
        }

        mod.IsEnabled = enabled;
    }

    /// <summary>Скачивает мод (или обновляет) и сохраняет состояние.</summary>
    public static async Task InstallAsync(Instance instance, ModInfo mod, bool enable, CancellationToken ct = default)
    {
        if (mod.IsLocal) return;
        using var backupBatch = BackupService.BeginBatch();
        await BackupService.BeforeModChangeAsync(instance, ct);

        // Мод в официальном списке, но файл и зависимости берём с Modrinth.
        if (mod.IsModrinthSource && await TryInstallFromModrinthAsync(instance, mod, enable, ct)) return;

        if (string.IsNullOrWhiteSpace(mod.ResolvedDownloadUrl))
            throw new InvalidOperationException($"У мода «{mod.Name}» нет ссылки на скачивание.");

        byte[] bytes = await DownloadAsync(mod, ct);

        if (mod.FileSize > 0 && bytes.Length != mod.FileSize)
            throw new InvalidOperationException($"Размер файла не совпал: ожидалось {mod.FileSize}, получено {bytes.Length}.");

        string sha = Convert.ToHexString(SHA256.HashData(bytes));

        if (!string.IsNullOrWhiteSpace(mod.Sha256) &&
            !string.Equals(sha, mod.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("SHA-256 файла не совпал с каталогом.");

        string modsDir = instance.ModsDir;
        Directory.CreateDirectory(modsDir);

        string fileName = SanitizeFileName(
            !string.IsNullOrWhiteSpace(mod.FileName) ? mod.FileName : DefaultFileName(mod));

        string enabledPath = Path.Combine(modsDir, fileName);
        string disabledPath = enabledPath + ".disabled";

        await SafeFiles.WriteAtomicAsync(enable ? enabledPath : disabledPath, bytes, ct);
        string other = enable ? disabledPath : enabledPath;
        if (File.Exists(other)) File.Delete(other);

        // Если раньше файл назывался иначе (например, сменился fileName в каталоге) — убираем старый.
        var previous = ModStateStore.Load(instance).Get(mod.Id);
        if (previous != null && !string.IsNullOrEmpty(previous.FileName) &&
            !string.Equals(previous.FileName, fileName, StringComparison.OrdinalIgnoreCase))
        {
            string oldPath = Path.Combine(modsDir, SanitizeFileName(previous.FileName));
            try
            {
                if (File.Exists(oldPath)) File.Delete(oldPath);
                if (File.Exists(oldPath + ".disabled")) File.Delete(oldPath + ".disabled");
                InstanceHealthService.Forget(instance, "mods/" + SanitizeFileName(previous.FileName));
            }
            catch (Exception ex)
            {
                Log.Info($"[Mods] Не удалось удалить старый файл {oldPath}: {ex.Message}");
            }
        }

        var state = ModStateStore.Load(instance);
        bool wasInstalled = mod.IsInstalled;

        state.Set(mod.Id, new ModStateEntry
        {
            Version = mod.Version,
            FileName = fileName,
            Sha256 = sha,
            Enabled = enable,
            Source = "catalog",
            InstalledAt = state.Get(mod.Id)?.InstalledAt ?? DateTime.UtcNow,
        });

        ModStateStore.Save(instance, state);
        InstanceHealthService.Record(instance, "mods/" + fileName, mod.ResolvedDownloadUrl, sha, "SHA256");

        mod.LocalFileName = fileName;
        mod.IsInstalled = true;
        mod.IsEnabled = enable;
        mod.IsUpdateAvailable = false;
        mod.LocalSha256 = sha;

        Log.Info($"[Mods] {(wasInstalled ? "Обновлён" : "Установлен")} {mod.Id} ({fileName})");
    }

    /// <summary>
    /// Мод из официального списка, у которого файл и зависимости лежат на Modrinth:
    /// подбирает версию под сборку, скачивает файл (с зависимостями) и пишет состояние.
    /// false — Modrinth недоступен, можно попробовать обычную ссылку каталога.
    /// </summary>
    private static async Task<bool> TryInstallFromModrinthAsync(Instance instance, ModInfo mod, bool enable,
        CancellationToken ct)
    {
        string projectRef = !string.IsNullOrWhiteSpace(mod.ModrinthId)
            ? mod.ModrinthId
            : ModrinthClient.ExtractProjectId(mod.ResolvedDownloadUrl);

        if (string.IsNullOrWhiteSpace(projectRef)) return false;

        try
        {
            var result = await ModrinthClient.InstallProjectAsync(
                instance, projectRef, instance.McVersion, instance.Loader, null, ct);

            string modsDir = instance.ModsDir;
            Directory.CreateDirectory(modsDir);

            string fileName = SanitizeFileName(result.FileName);
            string enabledPath = Path.Combine(modsDir, fileName);
            string disabledPath = enabledPath + ".disabled";

            var state = ModStateStore.Load(instance);
            var previous = state.Get(mod.Id);

            // Прежний файл с другим именем убираем: двух копий одного мода быть не должно.
            if (previous != null && !string.IsNullOrEmpty(previous.FileName) &&
                !string.Equals(previous.FileName, fileName, StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    string oldPath = Path.Combine(modsDir, SanitizeFileName(previous.FileName));
                    if (File.Exists(oldPath)) File.Delete(oldPath);
                    if (File.Exists(oldPath + ".disabled")) File.Delete(oldPath + ".disabled");
                    InstanceHealthService.Forget(instance, "mods/" + SanitizeFileName(previous.FileName));
                }
                catch (Exception ex)
                {
                    Log.Info($"[Mods] Не удалось удалить старый файл {previous.FileName}: {ex.Message}");
                }
            }

            if (enable && File.Exists(disabledPath)) File.Move(disabledPath, enabledPath, true);
            else if (!enable && File.Exists(enabledPath)) File.Move(enabledPath, disabledPath, true);

            string sha = "";
            string current = File.Exists(enabledPath) ? enabledPath : disabledPath;
            if (File.Exists(current)) sha = Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(current, ct)));

            state.Set(mod.Id, new ModStateEntry
            {
                Version = result.Version,
                FileName = fileName,
                Sha256 = sha,
                Enabled = enable,
                Source = "modrinth",
                InstalledAt = state.Get(mod.Id)?.InstalledAt ?? DateTime.UtcNow,
            });

            ModStateStore.Save(instance, state);

            mod.LocalFileName = fileName;
            mod.IsInstalled = true;
            mod.IsEnabled = enable;
            mod.IsUpdateAvailable = false;
            mod.LocalSha256 = sha;

            Log.Info($"[Mods] Modrinth-мод {mod.Id} → {fileName} ({result.Version})");
            return true;
        }
        catch (Exception ex)
        {
            Log.Info($"[Mods] Modrinth для «{mod.Name}»: {ex.Message}");

            if (string.IsNullOrWhiteSpace(mod.ResolvedDownloadUrl))
                throw new InvalidOperationException($"Мод «{mod.Name}» берётся с Modrinth: {ex.Message}", ex);

            return false;
        }
    }

    public static void Delete(Instance instance, ModInfo mod)
    {
        if (BackupService.GameRunning?.Invoke() == true) throw new InvalidOperationException("Закройте игру перед изменением модов.");
        if (mod.Required)
            throw new InvalidOperationException($"«{mod.Name}» обязательный мод, его нельзя удалить.");

        string file = Path.Combine(instance.ModsDir, mod.LocalFileName);

        try
        {
            if (File.Exists(file)) File.Delete(file);
            if (File.Exists(file + ".disabled")) File.Delete(file + ".disabled");
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            throw;
        }

        if (!mod.IsLocal)
        {
            var state = ModStateStore.Load(instance);
            state.Remove(mod.Id);
            ModStateStore.Save(instance, state);
        }

        if (mod.IsModrinth && mod.Id.StartsWith("modrinth:", StringComparison.OrdinalIgnoreCase))
            ModrinthStore.Remove(instance, mod.Id["modrinth:".Length..]);

        InstanceHealthService.Forget(instance, "mods/" + mod.LocalFileName);
        mod.IsInstalled = false;
        mod.IsEnabled = false;
        mod.IsUpdateAvailable = false;
    }

    // --- Синхронизация ---

    /// <summary>Ставит и включает обязательные моды и их обязательные зависимости.</summary>
    public static async Task<ModSyncReport> EnsureRequiredAsync(Instance instance, ModCatalog catalog, CancellationToken ct = default)
    {
        var report = new ModSyncReport();

        var modsById = catalog.Mods.ToDictionary(m => m.Id, StringComparer.OrdinalIgnoreCase);
        var seed = catalog.Mods.Where(m => m.Required).Select(m => m.Id).ToList();
        if (seed.Count == 0) return report;

        var desired = ExpandDependencies(modsById, seed, report);
        var current = Scan(instance, catalog).ToDictionary(m => m.Id, StringComparer.OrdinalIgnoreCase);

        foreach (var id in desired)
        {
            if (!modsById.TryGetValue(id, out var mod)) continue;

            try
            {
                if (!current.TryGetValue(id, out var state) || !state.IsInstalled)
                {
                    await InstallAsync(instance, mod, enable: true, ct);
                    report.Installed.Add(mod.Name);
                }
                else if (!state.IsEnabled)
                {
                    await SetEnabledAsync(instance, mod, true, ct);
                    report.Enabled.Add(mod.Name);
                    if (state.IsUpdateAvailable)
                    {
                        await InstallAsync(instance, mod, enable: true, ct);
                        report.Updated.Add(mod.Name);
                    }
                }
                else if (state.IsUpdateAvailable)
                {
                    await InstallAsync(instance, mod, enable: true, ct);
                    report.Updated.Add(mod.Name);
                }
            }
            catch (Exception ex)
            {
                Log.Error(ex);
                report.Failed.Add($"{mod.Name}: {ex.Message}");
            }
        }

        // Зависимости, которые есть только на Modrinth (указаны в каталоге).
        await InstallModrinthDepsAsync(instance, desired, modsById, report, ct);

        return report;
    }

    /// <summary>
    /// Включает набор пресетов: ставит отсутствующие моды, включает их,
    /// а установленные моды, которых нет в наборе (и не обязательные), выключает.
    /// </summary>
    public static async Task<ModSyncReport> ApplyPresetsAsync(Instance instance, ModCatalog catalog,
        IReadOnlyCollection<string> presetIds, CancellationToken ct = default)
    {
        var report = new ModSyncReport();

        // Снимок для отката: состояние и включённость файлов до применения пресета.
        SaveUndoSnapshot(instance);

        var modsById = catalog.Mods.ToDictionary(m => m.Id, StringComparer.OrdinalIgnoreCase);
        var seed = new List<string>(catalog.Mods.Where(m => m.Required).Select(m => m.Id));

        foreach (var presetId in presetIds)
        {
            var preset = catalog.Presets.FirstOrDefault(p =>
                string.Equals(p.Id, presetId, StringComparison.OrdinalIgnoreCase));

            if (preset == null)
            {
                report.Warnings.Add($"Пресет «{presetId}» не найден");
                continue;
            }

            foreach (var id in preset.ModIds)
            {
                if (!modsById.ContainsKey(id))
                    report.Warnings.Add($"В пресете «{preset.Name}» неизвестный мод {id}");
                else
                    seed.Add(id);
            }
        }

        var desired = ExpandDependencies(modsById, seed, report);

        // 1. Обязательные — всегда на месте.
        foreach (var mod in catalog.Mods.Where(m => m.Required))
        {
            try
            {
                if (!mod.IsInstalled)
                {
                    await InstallAsync(instance, mod, enable: true, ct);
                    report.Installed.Add(mod.Name);
                }
                else if (!mod.IsEnabled)
                {
                    await SetEnabledAsync(instance, mod, true, ct);
                    report.Enabled.Add(mod.Name);
                }
            }
            catch (Exception ex)
            {
                Log.Error(ex);
                report.Failed.Add($"{mod.Name}: {ex.Message}");
            }
        }

        // 2. Всё, чего нет в наборе — выключаем (кроме обязательных и локальных).
        foreach (var mod in catalog.Mods)
        {
            if (mod.Required || !mod.IsInstalled || !mod.IsEnabled || desired.Contains(mod.Id)) continue;

            try
            {
                await SetEnabledAsync(instance, mod, false, ct);
                report.Disabled.Add(mod.Name);
            }
            catch (Exception ex)
            {
                Log.Error(ex);
                report.Failed.Add($"{mod.Name}: {ex.Message}");
            }
        }

        // 3. Всё из набора — включаем/скачиваем.
        foreach (var id in desired)
        {
            if (!modsById.TryGetValue(id, out var mod)) continue;

            try
            {
                if (!mod.IsInstalled)
                {
                    await InstallAsync(instance, mod, enable: true, ct);
                    report.Installed.Add(mod.Name);
                }
                else if (!mod.IsEnabled)
                {
                    await SetEnabledAsync(instance, mod, true, ct);
                    report.Enabled.Add(mod.Name);
                }
            }
            catch (Exception ex)
            {
                Log.Error(ex);
                report.Failed.Add($"{mod.Name}: {ex.Message}");
            }
        }

        var state = ModStateStore.Load(instance);
        state.ActivePresets = presetIds.ToList();
        ModStateStore.Save(instance, state);

        // Зависимости, которые есть только на Modrinth (указаны в каталоге).
        await InstallModrinthDepsAsync(instance, desired, modsById, report, ct);

        return report;
    }

    /// <summary>
    /// Ставит один мод из каталога вместе с его обязательными зависимостями
    /// (для кнопки «Установить» в окне контента).
    /// </summary>
    public static async Task<ModSyncReport> InstallWithDependenciesAsync(Instance instance, ModCatalog catalog,
        string modId, CancellationToken ct = default)
    {
        var report = new ModSyncReport();
        var modsById = catalog.Mods.ToDictionary(m => m.Id, StringComparer.OrdinalIgnoreCase);

        if (!modsById.ContainsKey(modId))
        {
            report.Failed.Add($"Мод {modId} не найден в каталоге");
            return report;
        }

        var desired = ExpandDependencies(modsById, new[] { modId }, report);
        var current = Scan(instance, catalog).ToDictionary(m => m.Id, StringComparer.OrdinalIgnoreCase);

        foreach (var id in desired)
        {
            if (!modsById.TryGetValue(id, out var mod)) continue;

            try
            {
                current.TryGetValue(id, out var state);

                if (state == null || !state.IsInstalled)
                {
                    await InstallAsync(instance, mod, enable: true, ct);
                    report.Installed.Add(mod.Name);
                }
                else if (!state.IsEnabled)
                {
                    await SetEnabledAsync(instance, mod, true, ct);
                    report.Enabled.Add(mod.Name);
                }
                else if (state.IsUpdateAvailable)
                {
                    await InstallAsync(instance, mod, enable: true, ct);
                    report.Updated.Add(mod.Name);
                }
            }
            catch (Exception ex)
            {
                Log.Error(ex);
                report.Failed.Add($"{mod.Name}: {ex.Message}");
            }
        }

        // Зависимости, которые есть только на Modrinth (указаны в каталоге).
        await InstallModrinthDepsAsync(instance, desired, modsById, report, ct);

        return report;
    }

    public static async Task<ModSyncReport> UpdateAsync(Instance instance, ModInfo mod, CancellationToken ct = default)    {
        var report = new ModSyncReport();
        bool enable = mod.IsEnabled;

        try
        {
            await InstallAsync(instance, mod, enable, ct);
            report.Updated.Add(mod.Name);
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            report.Failed.Add($"{mod.Name}: {ex.Message}");
        }

        return report;
    }

    public static async Task<ModSyncReport> UpdateAllAsync(Instance instance, ModCatalog catalog, CancellationToken ct = default)
    {
        using var backupBatch = BackupService.BeginBatch();
        var report = new ModSyncReport();

        foreach (var mod in catalog.Mods.Where(m => m.IsInstalled && m.IsUpdateAvailable).ToList())
        {
            try
            {
                await InstallAsync(instance, mod, mod.IsEnabled, ct);
                report.Updated.Add(mod.Name);
            }
            catch (Exception ex)
            {
                Log.Error(ex);
                report.Failed.Add($"{mod.Name}: {ex.Message}");
            }
        }

        return report;
    }

    // --- Откат применения пресета ---

    private sealed class ModUndoSnapshot
    {
        public string StateJson { get; set; } = "";
        public List<ModUndoFile> Files { get; set; } = new();
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }

    private sealed class ModUndoFile
    {
        public string Name { get; set; } = "";
        public bool Enabled { get; set; }
    }

    private static readonly JsonSerializerOptions UndoOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    private static string UndoPath(Instance instance) => Path.Combine(instance.Dir, "mods.undo.json");

    public static bool HasUndo(Instance instance) => File.Exists(UndoPath(instance));

    /// <summary>Перед применением пресета запоминаем состояние и включённость файлов.</summary>
    private static void SaveUndoSnapshot(Instance instance)
    {
        try
        {
            var state = ModStateStore.Load(instance);
            var files = new List<ModUndoFile>();

            if (Directory.Exists(instance.ModsDir))
            {
                foreach (var file in Directory.GetFiles(instance.ModsDir))
                {
                    string name = Path.GetFileName(file);

                    if (name.EndsWith(".jar", StringComparison.OrdinalIgnoreCase))
                        files.Add(new ModUndoFile { Name = name, Enabled = true });
                    else if (name.EndsWith(".jar.disabled", StringComparison.OrdinalIgnoreCase))
                        files.Add(new ModUndoFile { Name = name[..^".disabled".Length], Enabled = false });
                }
            }

            var snapshot = new ModUndoSnapshot
            {
                StateJson = JsonSerializer.Serialize(state, UndoOptions),
                Files = files,
            };

            File.WriteAllText(UndoPath(instance), JsonSerializer.Serialize(snapshot, UndoOptions));
        }
        catch (Exception ex)
        {
            Log.Error(ex);
        }
    }

    /// <summary>Откатывает последнее применение пресета: файлы и mods.json.</summary>
    public static async Task<ModSyncReport> UndoLastAsync(Instance instance)
    {
        await BackupService.BeforeModChangeAsync(instance, default);
        var report = new ModSyncReport();
        string path = UndoPath(instance);

        if (!File.Exists(path))
        {
            report.Warnings.Add("Нечего отменять");
            return report;
        }

        try
        {
            var snapshot = JsonSerializer.Deserialize<ModUndoSnapshot>(File.ReadAllText(path), UndoOptions);
            if (snapshot == null) return report;

            string modsDir = instance.ModsDir;
            int changed = 0;

            foreach (var file in snapshot.Files)
            {
                string enabledPath = Path.Combine(modsDir, file.Name);
                string disabledPath = enabledPath + ".disabled";

                if (file.Enabled)
                {
                    if (File.Exists(disabledPath) && !File.Exists(enabledPath))
                    {
                        File.Move(disabledPath, enabledPath);
                        changed++;
                    }
                }
                else if (File.Exists(enabledPath) && !File.Exists(disabledPath))
                {
                    File.Move(enabledPath, disabledPath);
                    changed++;
                }
            }

            if (!string.IsNullOrWhiteSpace(snapshot.StateJson))
            {
                var state = JsonSerializer.Deserialize<ModState>(snapshot.StateJson, UndoOptions);
                if (state != null) ModStateStore.Save(instance, state);
            }

            File.Delete(path);
            report.Warnings.Add(changed == 0 ? "Откат выполнен (файлы не менялись)" : $"Откат выполнен, файлов изменено: {changed}");
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            report.Failed.Add(ex.Message);
        }

        await Task.CompletedTask;
        return report;
    }

    // --- Локальные моды ---

    /// <summary>Копирует сторонний jar в mods/ инстанса и возвращает имя файла.</summary>
    public static string AddLocal(Instance instance, string sourcePath)
    {
        if (BackupService.GameRunning?.Invoke() == true) throw new InvalidOperationException("Закройте игру перед изменением модов.");
        if (!File.Exists(sourcePath)) throw new FileNotFoundException("Файл не найден", sourcePath);
        if (!sourcePath.EndsWith(".jar", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Нужен .jar файл");

        Directory.CreateDirectory(instance.ModsDir);

        string dir = instance.ModsDir;
        string baseName = SanitizeFileName(Path.GetFileName(sourcePath));
        string target = Path.Combine(dir, baseName);
        int n = 2;

        while (File.Exists(target) || File.Exists(target + ".disabled"))
            target = Path.Combine(dir, Path.GetFileNameWithoutExtension(baseName) + $"-{n++}.jar");

        File.Copy(sourcePath, target);
        Log.Info($"[Mods] Добавлен локальный мод {Path.GetFileName(target)}");
        return Path.GetFileName(target);
    }

    // --- Зависимости ---

    private static HashSet<string> ExpandDependencies(Dictionary<string, ModInfo> modsById,
        IEnumerable<string> seed, ModSyncReport report)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var queue = new Queue<string>();

        foreach (var id in seed)
        {
            if (modsById.ContainsKey(id)) queue.Enqueue(id);
            else report.Warnings.Add($"Неизвестный мод {id}");
        }

        while (queue.Count > 0)
        {
            string id = queue.Dequeue();
            if (!result.Add(id)) continue;

            foreach (var dep in modsById[id].DependencyIds)
            {
                if (modsById.ContainsKey(dep)) queue.Enqueue(dep);
                else report.Warnings.Add($"Для «{modsById[id].Name}» нет зависимости {dep}");
            }
        }

        return result;
    }

    /// <summary>
    /// Доставляет зависимости, которые в каталоге помечены как modrinth-проекты
    /// ({"modrinth": "sodium"} или {"source":"modrinth","id":"sodium"}).
    /// Версия подбирается под инстанс, вложенные зависимости тоже скачиваются.
    /// </summary>
    private static async Task InstallModrinthDepsAsync(Instance instance, IEnumerable<string> modIds,
        Dictionary<string, ModInfo> modsById, ModSyncReport report, CancellationToken ct)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var id in modIds)
        {
            if (!modsById.TryGetValue(id, out var mod)) continue;

            foreach (var project in mod.ModrinthDependencyIds)
            {
                if (!seen.Add(project)) continue;

                try
                {
                    var dep = await ModrinthClient.InstallProjectAsync(
                        instance, project, instance.McVersion, instance.Loader, null, ct);

                    if (!dep.Skipped) report.Installed.Add(dep.ProjectTitle + " (Modrinth)");
                }
                catch (Exception ex)
                {
                    Log.Info($"[Mods] Modrinth-зависимость {project}: {ex.Message}");
                    report.Warnings.Add($"Не удалось скачать зависимость «{project}» с Modrinth: {ex.Message}");
                }
            }
        }
    }

    // --- Скачивание ---

    private static async Task<byte[]> DownloadAsync(ModInfo mod, CancellationToken ct)
    {
        string url = mod.ResolvedDownloadUrl;

        if (url.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
        {
            if (!AllowLocalFiles)
                throw new InvalidOperationException("Локальные file:// ссылки разрешены только с отладочным каталогом.");

            var uri = new Uri(url);
            return await File.ReadAllBytesAsync(uri.LocalPath, ct);
        }

        return await DownloadManager.Shared.GetBytesAsync(url, "Моды", ct);
    }

    // --- Утилиты ---

    public static string DefaultFileName(ModInfo mod) =>
        !string.IsNullOrWhiteSpace(mod.FileName) ? mod.FileName : mod.Id + ".jar";

    public static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(name.Select(c => invalid.Contains(c) || c == '/' || c == '\\' ? '_' : c).ToArray());
        if (string.IsNullOrWhiteSpace(cleaned)) cleaned = "mod.jar";
        if (!cleaned.EndsWith(".jar", StringComparison.OrdinalIgnoreCase) && !cleaned.EndsWith(".jar.disabled", StringComparison.OrdinalIgnoreCase))
            cleaned += ".jar";
        return cleaned;
    }
}
