using System.IO.Compression;

namespace NingLauncher.Services;

public sealed class WorldBackupInfo
{
    public string Path { get; set; } = "";
    public string FileName { get; set; } = "";
    public string WorldName { get; set; } = "";
    public long Size { get; set; }
    public DateTime CreatedAt { get; set; }

    public string SizeText => Size >= 1024L * 1024 * 1024
        ? $"{Size / 1024.0 / 1024 / 1024:0.0} ГБ"
        : $"{Size / 1024.0 / 1024:0.0} МБ";

    public string WhenText => CreatedAt.ToString("dd.MM.yyyy HH:mm");

    /// <summary>Готовая строка для UI: дата и размер.</summary>
    public string SubText => WhenText + " · " + SizeText;
}

/// <summary>
/// Резервные копии миров инстанса: zip в versions\&lt;id&gt;\backups\worlds.
/// Храним несколько последних копий на мир, старые удаляем.
/// </summary>
public static class WorldBackup
{
    private const int KeepPerWorld = 3;

    public static string RootFor(Instance instance) => Path.Combine(instance.Dir, "backups", "worlds");

    public static string DeletedRootFor(Instance instance) => Path.Combine(instance.Dir, "backups", "deleted-worlds");

    public static List<WorldBackupInfo> List(Instance instance)
    {
        var root = RootFor(instance);
        if (!Directory.Exists(root)) return new List<WorldBackupInfo>();

        var result = new List<WorldBackupInfo>();

        foreach (var file in Directory.GetFiles(root, "*.zip"))
        {
            try
            {
                var info = new FileInfo(file);
                var (world, created) = ParseName(Path.GetFileNameWithoutExtension(file));

                result.Add(new WorldBackupInfo
                {
                    Path = file,
                    FileName = Path.GetFileName(file),
                    WorldName = world,
                    Size = info.Length,
                    CreatedAt = created,
                });
            }
            catch (Exception ex)
            {
                Log.Info($"[Worlds] Не удалось прочитать бэкап {file}: {ex.Message}");
            }
        }

        return result.OrderByDescending(b => b.CreatedAt).ToList();
    }

    public static async Task<WorldBackupInfo?> CreateAsync(Instance instance, string worldPath, CancellationToken ct = default)
    {
        string world = Path.GetFileName(worldPath);
        if (!Directory.Exists(worldPath)) return null;

        Directory.CreateDirectory(RootFor(instance));

        string safeWorld = SafeName(world);
        string file = Path.Combine(RootFor(instance), $"{safeWorld}__{DateTime.Now:yyyyMMdd-HHmmss}.zip");

        await Task.Run(() => ZipFile.CreateFromDirectory(worldPath, file, CompressionLevel.Fastest, false), ct);

        CleanupOld(instance, safeWorld);

        return new WorldBackupInfo
        {
            Path = file,
            FileName = Path.GetFileName(file),
            WorldName = world,
            Size = new FileInfo(file).Length,
            CreatedAt = DateTime.Now,
        };
    }

    public static async Task<List<WorldBackupInfo>> CreateAllAsync(Instance instance, CancellationToken ct = default)
    {
        var created = new List<WorldBackupInfo>();
        if (!Directory.Exists(instance.SavesDir)) return created;

        foreach (var worldDir in Directory.GetDirectories(instance.SavesDir))
        {
            ct.ThrowIfCancellationRequested();

            try
            {
                var backup = await CreateAsync(instance, worldDir, ct);
                if (backup != null) created.Add(backup);
            }
            catch (Exception ex)
            {
                Log.Error(ex);
            }
        }

        return created;
    }

    /// <summary>Восстанавливает мир: текущую папку откладываем рядом, бэкап распаковываем на место.</summary>
    public static async Task<string> RestoreAsync(Instance instance, WorldBackupInfo backup, CancellationToken ct = default)
    {
        if (!File.Exists(backup.Path))
            throw new FileNotFoundException("Файл бэкапа не найден", backup.Path);

        Directory.CreateDirectory(instance.SavesDir);

        string target = Path.Combine(instance.SavesDir, backup.WorldName);

        if (Directory.Exists(target))
        {
            string old = target + ".old-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
            Directory.Move(target, old);
        }

        await Task.Run(() => ZipFile.ExtractToDirectory(backup.Path, target), ct);
        return target;
    }

    public static void DeleteBackup(WorldBackupInfo backup)
    {
        try
        {
            if (File.Exists(backup.Path)) File.Delete(backup.Path);
        }
        catch (Exception ex)
        {
            Log.Error(ex);
        }
    }

    /// <summary>Удаление мира не стирает данные: папка переносится в backups\deleted-worlds.</summary>
    public static string? MoveWorldToTrash(Instance instance, string worldPath)
    {
        try
        {
            Directory.CreateDirectory(DeletedRootFor(instance));

            string name = Path.GetFileName(worldPath);
            string target = Path.Combine(DeletedRootFor(instance), $"{name}-{DateTime.Now:yyyyMMdd-HHmmss}");

            Directory.Move(worldPath, target);
            Log.Info($"[Worlds] Мир «{name}» перенесён в {target}");
            return target;
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            return null;
        }
    }

    private static void CleanupOld(Instance instance, string safeWorld)
    {
        try
        {
            var old = Directory.GetFiles(RootFor(instance), safeWorld + "__*.zip")
                .Select(f => new FileInfo(f))
                .OrderByDescending(f => f.CreationTime)
                .Skip(KeepPerWorld)
                .ToList();

            foreach (var file in old)
            {
                try { file.Delete(); } catch { }
            }
        }
        catch (Exception ex)
        {
            Log.Info($"[Worlds] Не удалось удалить старые бэкапы: {ex.Message}");
        }
    }

    private static (string World, DateTime CreatedAt) ParseName(string fileName)
    {
        int index = fileName.LastIndexOf("__", StringComparison.Ordinal);

        if (index <= 0) return (fileName, DateTime.Now);

        string world = fileName[..index];
        string stamp = fileName[(index + 2)..];

        if (DateTime.TryParseExact(stamp, "yyyyMMdd-HHmmss", null,
                System.Globalization.DateTimeStyles.None, out var created))
            return (world, created);

        return (world, DateTime.Now);
    }

    private static string SafeName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray());
        return string.IsNullOrWhiteSpace(cleaned) ? "world" : cleaned;
    }
}
