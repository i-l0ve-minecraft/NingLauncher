using System.IO.Compression;

namespace NingLauncher.Services;
/// <summary>Ресурспак или шейдер в папке инстанса.</summary>
public sealed class PackItem
{
    public string Name { get; init; } = "";
    public string FileName { get; init; } = "";
    public string Path { get; init; } = "";

    /// <summary>"resourcepacks" или "shaderpacks" — чтобы обработчики знали папку.</summary>
    public string Kind { get; init; } = "";
    public bool IsEnabled { get; init; }
    public bool IsFolder { get; init; }
    public long Bytes { get; init; }

    public string SizeText => Bytes switch
    {
        < 1024 => $"{Bytes} Б",
        < 1024 * 1024 => $"{Bytes / 1024.0:0.#} КБ",
        _ => $"{Bytes / (1024.0 * 1024):0.#} МБ",
    };

    public string StatusText => IsEnabled ? "Включён" : "Выключен";
    public bool CanToggle => !IsFolder;
    public string ToggleTip => IsFolder ? "Папку нельзя отключить — удалите или перенесите вручную" : "Включить или выключить";
}

/// <summary>
/// Список и переключение ресурспаков/шейдеров. Выключение — переименование
/// в *.disabled, как это понимает сам Minecraft (файл остаётся на месте).
/// </summary>
public static class PackStore
{
    private const string DisabledSuffix = ".disabled";

    public static List<PackItem> List(string dir, string kind = "")
    {
        var items = new List<PackItem>();

        try
        {
            if (!Directory.Exists(dir)) return items;

            foreach (var path in Directory.EnumerateFileSystemEntries(dir))
            {
                var fileName = System.IO.Path.GetFileName(path);
                bool isFolder = Directory.Exists(path);

                if (fileName.StartsWith('.')) continue;

                bool enabled = true;
                string display = fileName;

                if (!isFolder && fileName.EndsWith(DisabledSuffix, StringComparison.OrdinalIgnoreCase))
                {
                    enabled = false;
                    display = fileName[..^DisabledSuffix.Length];
                }

                // Интересуют только архивы и папки — мусор не показываем.
                if (!isFolder && !display.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) continue;

                items.Add(new PackItem
                {
                    Name = isFolder ? display : System.IO.Path.GetFileNameWithoutExtension(display),
                    FileName = fileName,
                    Path = path,
                    Kind = kind,
                    IsEnabled = enabled,
                    IsFolder = isFolder,
                    Bytes = SizeOf(path, isFolder),
                });
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex);
        }

        return items
            .OrderByDescending(i => i.IsEnabled)
            .ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    /// <summary>Включает/выключает архив переименованием. Папки не трогаем.</summary>
    public static bool SetEnabled(PackItem item, bool enabled)
    {
        try
        {
            if (item.IsFolder) return false;
            if (item.IsEnabled == enabled) return true;

            var current = ResolvePath(item);
            var target = enabled
                ? current[..^DisabledSuffix.Length]
                : current + DisabledSuffix;

            if (File.Exists(target)) return false;

            File.Move(current, target);
            Log.Info($"[Packs] {item.Name}: {(enabled ? "включён" : "выключен")}");
            return true;
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            return false;
        }
    }

    /// <summary>Переносит ресурспак/шейдер в backups\deleted-packs — можно достать обратно.</summary>
    public static bool Delete(Instance instance, PackItem item, string kind)
    {
        try
        {
            var root = System.IO.Path.Combine(instance.Dir, "backups", "deleted-" + kind);
            Directory.CreateDirectory(root);

            var source = ResolvePath(item);
            var target = System.IO.Path.Combine(root, $"{System.IO.Path.GetFileName(source)}-{DateTime.Now:yyyyMMdd-HHmmss}");

            if (Directory.Exists(source)) Directory.Move(source, target);
            else File.Move(source, target);

            Log.Info($"[Packs] Удалён «{item.Name}» → {target}");
            return true;
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            return false;
        }
    }

    /// <summary>Копирует выбранный архив в папку инстанса.</summary>
    public static PackItem? AddFile(string dir, string sourceFile, string kind = "")
    {
        try
        {
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            if (!sourceFile.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Ресурспаки и шейдеры распространяются в .zip");

            var name = System.IO.Path.GetFileName(sourceFile);
            var target = System.IO.Path.Combine(dir, name);

            int n = 2;
            while (File.Exists(target))
            {
                var bare = System.IO.Path.GetFileNameWithoutExtension(name);
                target = System.IO.Path.Combine(dir, $"{bare}-{n++}.zip");
            }

            File.Copy(sourceFile, target);
            Log.Info($"[Packs] Добавлен {target}");

            return new PackItem
            {
                Name = System.IO.Path.GetFileNameWithoutExtension(target),
                FileName = System.IO.Path.GetFileName(target),
                Path = target,
                Kind = kind,
                IsEnabled = true,
                Bytes = new FileInfo(target).Length,
            };
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            return null;
        }
    }

    /// <summary>Актуальный путь: элемент мог быть переключён после сканирования списка.</summary>
    private static string ResolvePath(PackItem item)
    {
        if (File.Exists(item.Path) || Directory.Exists(item.Path)) return item.Path;

        var enabledPath = item.Path + DisabledSuffix;
        if (File.Exists(enabledPath)) return enabledPath;

        if (item.Path.EndsWith(DisabledSuffix, StringComparison.OrdinalIgnoreCase))
        {
            var restored = item.Path[..^DisabledSuffix.Length];
            if (File.Exists(restored)) return restored;
        }

        return item.Path;
    }

    private static long SizeOf(string path, bool isFolder)
    {
        try
        {
            if (!isFolder) return new FileInfo(path).Length;
            return Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length);
        }
        catch
        {
            return 0;
        }
    }
}
