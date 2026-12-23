using System.IO.Compression;
using System.Text.Json;

namespace NingLauncher.Services;

/// <summary>
/// Сборка в один файл: экспорт/импорт .ningpack и клонирование инстанса.
/// В архив попадают моды, миры, ресурспаки, конфиги и mods.json, но не логи,
/// краш-репорты и резервные копии — их вес не нужен на другом компьютере.
/// </summary>
public static class InstancePack
{
    public const string Extension = ".ningpack";
    public const string Filter = "Сборка NingLauncher (*.ningpack)|*.ningpack";

    private const int Format = 1;

    private static readonly string[] ExcludedDirs = { "logs", "crash-reports", "backups" };

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    public sealed class PackInfo
    {
        public int Format { get; set; } = InstancePack.Format;
        public string Launcher { get; set; } = "NingLauncher";
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public bool IncludeSaves { get; set; } = true;
        public Instance? Instance { get; set; }
    }

    public sealed class ExportResult
    {
        public string Path { get; init; } = "";
        public int Files { get; init; }
        public long Bytes { get; init; }
        public string SizeText => SizeTextOf(Bytes);
    }

    public static string SizeTextOf(long bytes)
    {
        if (bytes < 1024) return $"{bytes} Б";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:0.#} КБ";
        if (bytes < 1024L * 1024 * 1024) return $"{bytes / (1024.0 * 1024):0.#} МБ";
        return $"{bytes / (1024.0 * 1024 * 1024):0.##} ГБ";
    }

    /// <summary>Кладёт сборку в .ningpack: pack.json + instance.json + mods.json + data/.</summary>
    public static ExportResult Export(Instance instance, string targetPath, bool includeSaves = true, bool includeMods = true)
    {
        var root = instance.Dir;
        if (!Directory.Exists(root)) throw new DirectoryNotFoundException("Папка инстанса не найдена: " + root);

        var meta = new Instance
        {
            Id = instance.Id,
            Name = instance.Name,
            VersionId = instance.VersionId,
            McVersion = instance.McVersion,
            Loader = instance.Loader,
            RootDir = null,
            RamMbOverride = instance.RamMbOverride,
            PreLaunch = instance.PreLaunch,
            Wrapper = instance.Wrapper,
            PostExit = instance.PostExit,
            CreatedAt = instance.CreatedAt,
            LastPlayedAt = instance.LastPlayedAt,
        };

        var info = new PackInfo { Format = Format, IncludeSaves = includeSaves, Instance = meta };

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(targetPath))!);

        int files = 0;

        using (var stream = File.Create(targetPath))
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
        {
            WriteJson(zip, "pack.json", info);
            WriteJson(zip, "instance.json", meta);

            var modsState = Path.Combine(root, "mods.json");
            if (includeMods && File.Exists(modsState)) zip.CreateEntryFromFile(modsState, "mods.json", CompressionLevel.Optimal);

            foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
            {
                var relative = Path.GetRelativePath(root, file).Replace('\\', '/');
                if (IsExcluded(relative, includeSaves, includeMods)) continue;
                if (relative is "instance.json" or "mods.json") continue;

                var entry = zip.CreateEntry("data/" + relative, CompressionLevel.Optimal);
                using var entryStream = entry.Open();
                using var source = File.OpenRead(file);
                source.CopyTo(entryStream);
                files++;
            }
        }

        long bytes = new FileInfo(targetPath).Length;
        Log.Info($"[Pack] Экспорт «{instance.Name}» → {targetPath} ({files} файлов, {SizeTextOf(bytes)})");

        return new ExportResult { Path = targetPath, Files = files, Bytes = bytes };
    }

    /// <summary>Разворачивает .ningpack в новую папку versions\&lt;id&gt;. Id подбирается уникальный.</summary>
    public static (Instance? Instance, string? Error) Import(string packPath, IEnumerable<string> takenIds, string? nameOverride = null)
    {
        try
        {
            using var zip = ZipFile.OpenRead(packPath);

            var meta = ReadMeta(zip);
            if (meta == null) return (null, "В архиве нет instance.json — это не сборка NingLauncher");

            var name = string.IsNullOrWhiteSpace(nameOverride) ? meta.Name : nameOverride!;
            if (string.IsNullOrWhiteSpace(name)) name = Path.GetFileNameWithoutExtension(packPath);

            var instance = new Instance
            {
                Id = InstanceStore.NewId(name, takenIds),
                Name = name,
                VersionId = meta.VersionId,
                McVersion = meta.McVersion,
                Loader = meta.Loader,
                RamMbOverride = meta.RamMbOverride,
                PreLaunch = meta.PreLaunch ?? "",
                Wrapper = meta.Wrapper ?? "",
                PostExit = meta.PostExit ?? "",
            };

            InstanceStore.EnsureLayout(instance);
            var root = Path.GetFullPath(instance.Dir) + Path.DirectorySeparatorChar;

            int restored = 0;

            foreach (var entry in zip.Entries)
            {
                if (entry.FullName.EndsWith('/')) continue;

                if (entry.FullName == "mods.json")
                {
                    var modsTarget = Path.Combine(instance.Dir, "mods.json");
                    entry.ExtractToFile(modsTarget, true);
                    continue;
                }

                if (!entry.FullName.StartsWith("data/", StringComparison.Ordinal)) continue;

                var relative = entry.FullName["data/".Length..];
                var target = Path.GetFullPath(Path.Combine(instance.Dir, relative.Replace('/', Path.DirectorySeparatorChar)));

                // Защита от «../» в архиве: файл должен остаться внутри папки инстанса.
                if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue;

                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                entry.ExtractToFile(target, true);
                restored++;
            }

            InstanceStore.EnsureLayout(instance);
            Log.Info($"[Pack] Импорт {packPath} → «{instance.Name}» ({instance.Id}), файлов: {restored}");

            return (instance, null);
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            return (null, ex.Message);
        }
    }

    /// <summary>Копия инстанса: та же версия и моды, отдельная папка и миры (по желанию).</summary>
    public static Instance? Clone(Instance source, IEnumerable<string> takenIds, bool includeSaves = true)
    {
        try
        {
            var clone = new Instance
            {
                Id = InstanceStore.NewId(source.Name + " копия", takenIds),
                Name = source.Name + " (копия)",
                VersionId = source.VersionId,
                McVersion = source.McVersion,
                Loader = source.Loader,
                RamMbOverride = source.RamMbOverride,
                PreLaunch = source.PreLaunch,
                Wrapper = source.Wrapper,
                PostExit = source.PostExit,
            };

            InstanceStore.EnsureLayout(clone);

            int copied = 0;
            var root = source.Dir;

            foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
            {
                var relative = Path.GetRelativePath(root, file);
                if (IsExcluded(relative.Replace('\\', '/'), includeSaves, includeMods: true)) continue;
                if (relative is "instance.json") continue;

                var target = Path.Combine(clone.Dir, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(file, target, true);
                copied++;
            }

            InstanceStore.SaveManifest(clone);
            Log.Info($"[Instance] Клон «{source.Name}» → «{clone.Name}» ({clone.Id}), файлов: {copied}");
            return clone;
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            return null;
        }
    }

    public static bool IsExcluded(string relative, bool includeSaves, bool includeMods)
    {
        var first = relative.Split('/', 2)[0];
        if (ExcludedDirs.Contains(first, StringComparer.OrdinalIgnoreCase)) return true;
        if (!includeSaves && first.Equals("saves", StringComparison.OrdinalIgnoreCase)) return true;
        if (!includeMods && first.Equals("mods", StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    private static Instance? ReadMeta(ZipArchive zip)
    {
        try
        {
            var entry = zip.GetEntry("instance.json");
            if (entry != null)
            {
                using var stream = entry.Open();
                return JsonSerializer.Deserialize<Instance>(stream, JsonOpts);
            }

            var pack = zip.GetEntry("pack.json");
            if (pack == null) return null;

            using var packStream = pack.Open();
            var info = JsonSerializer.Deserialize<PackInfo>(packStream, JsonOpts);
            return info?.Instance;
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            return null;
        }
    }

    private static void WriteJson<T>(ZipArchive zip, string name, T value)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
        using var stream = entry.Open();
        JsonSerializer.Serialize(stream, value, JsonOpts);
    }
}
