namespace NingLauncher.Services;

/// <summary>
/// Переход со схемы 1 (профили + общий .minecraft) на схему 2 (инстансы в versions\,
/// общий кэш в shared\). Миграция идемпотентна: повторный запуск ничего не ломает.
/// </summary>
public static class LayoutMigration
{
    public static void Run(Config cfg)
    {
        bool changed = false;

        try
        {
            // Раскладка создаётся сразу: даже без инстансов shared\ должен существовать,
            // иначе первый же install будет создавать его в случайном месте.
            foreach (var dir in new[]
                     {
                         Paths.InstancesDir, Paths.SharedDir, Paths.SharedLibraries,
                         Paths.SharedAssets, Paths.SharedVersions, Paths.SharedRuntime,
                     })
            {
                TryCreateDirectory(dir);
            }

            // Общий кэш может остаться от прерванной миграции — переносим при любой схеме.
            changed |= MoveShared(Paths.LegacyMcDir);

            if (cfg.Instances.Count == 0 && cfg.Profiles is { Count: > 0 })
            {
                MigrateProfiles(cfg);
                changed = true;
            }

            // Папки инстансов, которых нет в config.json (конфиг перезаписали, обновились
            // со старой сборки и т.п.) — восстанавливаем по instance.json.
            changed |= RecoverInstances(cfg);

            foreach (var instance in cfg.Instances)
                InstanceStore.EnsureLayout(instance);

            // Если активный инстанс потерялся (удалён/битый конфиг) — выбираем первый.
            if (cfg.Instances.Count > 0 && cfg.Instances.All(i => i.Id != cfg.ActiveInstance))
            {
                cfg.ActiveInstance = cfg.Instances[0].Id;
                changed = true;
            }

            RemoveEmptyLegacyDir();

            // Первый запуск: конфига ещё нет — сохраняем, чтобы файл существовал сразу.
            if (changed || cfg.Schema != 2 || !File.Exists(Paths.ConfigFile))
            {
                cfg.Schema = 2;
                cfg.Profiles = null;
                cfg.ActiveProfile = null;
                cfg.Save();
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex);
        }
    }

    private static void MigrateProfiles(Config cfg)
    {
        var legacy = cfg.Profiles!;
        bool firstManaged = true;

        foreach (var profile in legacy)
        {
            var instance = new Instance
            {
                Id = InstanceStore.NewId(profile.Name, cfg.Instances.Select(i => i.Id)),
                Name = profile.Name,
                VersionId = profile.VersionId,
                McVersion = profile.McVersion,
                Loader = profile.Loader,
                RootDir = profile.RootDir,
                RamMbOverride = profile.RamMbOverride,
                PreLaunch = profile.PreLaunch,
                Wrapper = profile.Wrapper,
                PostExit = profile.PostExit,
                LastLogPath = profile.LastLogPath,
                CreatedAt = DateTime.UtcNow,
            };

            // Первый управляемый профиль забирает содержимое старого .minecraft
            // (моды, миры, ресурспаки, options.txt, config). Остальные профили делили
            // тот же каталог, поэтому получают пустые инстансы.
            if (!instance.IsExternal && firstManaged)
            {
                Directory.CreateDirectory(instance.Dir);
                MoveGameContents(Paths.LegacyMcDir, instance.Dir);
                firstManaged = false;
            }

            InstanceStore.EnsureLayout(instance);
            cfg.Instances.Add(instance);
        }

        var activeLegacy = legacy.FirstOrDefault(p => p.Id == cfg.ActiveProfile) ?? legacy.FirstOrDefault();
        int activeIndex = activeLegacy == null ? -1 : legacy.IndexOf(activeLegacy);
        cfg.ActiveInstance = activeIndex >= 0 && activeIndex < cfg.Instances.Count
            ? cfg.Instances[activeIndex].Id
            : cfg.Instances.FirstOrDefault()?.Id ?? "";

        Log.Info($"[Migration] Профилей перенесено в инстансы: {cfg.Instances.Count}");
    }

    /// <summary>Добавляет инстансы, папки которых есть на диске, но нет в конфиге.</summary>
    private static bool RecoverInstances(Config cfg)
    {
        if (!Directory.Exists(Paths.InstancesDir)) return false;

        bool recovered = false;

        foreach (var dir in Directory.GetDirectories(Paths.InstancesDir))
        {
            string id = Path.GetFileName(dir);

            if (cfg.Instances.Any(i => string.Equals(i.Id, id, StringComparison.OrdinalIgnoreCase)))
                continue;

            var instance = InstanceStore.LoadManifest(dir);
            if (instance == null)
            {
                Log.Info($"[Migration] Папка versions\\{id} без instance.json — пропускаю");
                continue;
            }

            cfg.Instances.Add(instance);
            recovered = true;
            Log.Info($"[Migration] Восстановлен инстанс {id} по instance.json");
        }

        return recovered;
    }

    /// <summary>libraries/assets/versions/runtime/resources → shared\ (слиянием).</summary>
    private static bool MoveShared(string legacyRoot)    {
        if (!Directory.Exists(legacyRoot)) return false;

        bool moved = false;
        Directory.CreateDirectory(Paths.SharedDir);

        foreach (var name in new[] { "libraries", "assets", "versions", "runtime", "resources" })
        {
            var source = Path.Combine(legacyRoot, name);
            if (!Directory.Exists(source)) continue;

            var target = Path.Combine(Paths.SharedDir, name);
            Directory.CreateDirectory(target);

            foreach (var entry in Directory.GetFileSystemEntries(source))
            {
                var dest = Path.Combine(target, Path.GetFileName(entry));

                try
                {
                    if (Directory.Exists(entry))
                    {
                        if (!Directory.Exists(dest)) Directory.Move(entry, dest);
                    }
                    else if (!File.Exists(dest))
                    {
                        File.Move(entry, dest);
                    }
                }
                catch (Exception ex)
                {
                    Log.Error(ex);
                }
            }

            TryDeleteEmpty(source);
            moved = true;
        }

        return moved;
    }

    /// <summary>Остатки игрового каталога (mods, saves, options.txt, ...) → папка инстанса.</summary>
    private static void MoveGameContents(string legacyRoot, string instanceDir)
    {
        if (!Directory.Exists(legacyRoot)) return;

        foreach (var entry in Directory.GetFileSystemEntries(legacyRoot))
        {
            var name = Path.GetFileName(entry);
            if (IsSharedName(name)) continue;

            var dest = Path.Combine(instanceDir, name);

            try
            {
                if (Directory.Exists(entry))
                {
                    if (!Directory.Exists(dest)) Directory.Move(entry, dest);
                }
                else if (!File.Exists(dest))
                {
                    File.Move(entry, dest);
                }
            }
            catch (Exception ex)
            {
                Log.Error(ex);
            }
        }

        RemoveEmptyLegacyDir();
    }

    private static bool IsSharedName(string name) =>
        name is "libraries" or "assets" or "versions" or "runtime" or "resources";

    private static void RemoveEmptyLegacyDir()
    {
        try
        {
            var dir = Paths.LegacyMcDir;
            if (!Directory.Exists(dir)) return;

            if (!Directory.EnumerateFileSystemEntries(dir).Any())
            {
                Directory.Delete(dir);
                Log.Info("[Migration] Старый .minecraft удалён (всё перенесено)");
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex);
        }
    }

    private static void TryCreateDirectory(string dir)
    {
        try { Directory.CreateDirectory(dir); }
        catch (Exception ex) { Log.Error(ex); }
    }

    private static void TryDeleteEmpty(string dir)
    {
        try
        {
            if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any())
                Directory.Delete(dir);
        }
        catch { }
    }
}
