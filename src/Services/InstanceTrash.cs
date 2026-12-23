namespace NingLauncher.Services;

/// <summary>Удалённый инстанс в корзине лаунчера (.ninglauncher\trash).</summary>
public sealed class TrashEntry
{
    public string Path { get; init; } = "";
    public string FolderName { get; init; } = "";
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public DateTime When { get; init; }
    public long Bytes { get; init; }

    public string WhenText => When == default ? "—" : When.ToString("dd.MM.yyyy HH:mm");
    public string SizeText => InstancePack.SizeTextOf(Bytes);
    public string Subtitle => $"{WhenText}  ·  {SizeText}";
    public string Initial => string.IsNullOrWhiteSpace(Name) || Name == "?" ? "?" : Name[..1].ToUpperInvariant();
}

/// <summary>Просмотр корзины, восстановление и окончательная очистка.</summary>
public static class InstanceTrash
{
    public static List<TrashEntry> List()
    {
        var result = new List<TrashEntry>();

        try
        {
            if (!Directory.Exists(Paths.TrashDir)) return result;

            foreach (var dir in Directory.EnumerateDirectories(Paths.TrashDir))
            {
                var folder = System.IO.Path.GetFileName(dir);
                var manifest = InstanceStore.LoadManifest(dir);

                // Имя папки в корзине: <id>-<yyyyMMdd-HHmmss>
                string id = folder;
                DateTime when = Directory.GetLastWriteTime(dir);

                var match = System.Text.RegularExpressions.Regex.Match(folder, @"^(?<id>.+)-(?<stamp>\d{8}-\d{6})$");
                if (match.Success)
                {
                    id = match.Groups["id"].Value;
                    if (DateTime.TryParseExact(match.Groups["stamp"].Value, "yyyyMMdd-HHmmss", null,
                            System.Globalization.DateTimeStyles.None, out var parsed))
                        when = parsed;
                }

                result.Add(new TrashEntry
                {
                    Path = dir,
                    FolderName = folder,
                    Id = manifest?.Id ?? id,
                    Name = string.IsNullOrWhiteSpace(manifest?.Name) ? id : manifest!.Name,
                    When = when,
                    Bytes = DirectorySize(dir),
                });
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex);
        }

        return result.OrderByDescending(e => e.When).ToList();
    }

    /// <summary>Возвращает инстанс в versions\&lt;id&gt; (id подбирается уникальным) и отдаёт его вызвавшему.</summary>
    public static (Instance? Instance, string? Error) Restore(TrashEntry entry, IEnumerable<string> takenIds)
    {
        try
        {
            if (!Directory.Exists(entry.Path)) return (null, "Папка корзины уже удалена");

            var manifest = InstanceStore.LoadManifest(entry.Path);
            string name = string.IsNullOrWhiteSpace(manifest?.Name) ? entry.Id : manifest!.Name;
            string id = InstanceStore.NewId(string.IsNullOrWhiteSpace(manifest?.Id) ? name : manifest!.Id, takenIds);

            var target = System.IO.Path.Combine(Paths.InstancesDir, id);
            Directory.CreateDirectory(Paths.InstancesDir);
            Directory.Move(entry.Path, target);

            var instance = InstanceStore.LoadManifest(target);
            if (instance == null)
            {
                // Манифеста нет (старая корзина) — собираем инстанс по имени папки.
                instance = new Instance
                {
                    Id = id,
                    Name = name,
                    McVersion = "",
                    VersionId = "",
                };
            }

            instance.Id = id;
            instance.Name = string.IsNullOrWhiteSpace(instance.Name) ? name : instance.Name;
            InstanceStore.EnsureLayout(instance);

            Log.Info($"[Trash] Восстановлен «{instance.Name}» → {target}");
            return (instance, null);
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            return (null, ex.Message);
        }
    }

    public static bool Delete(TrashEntry entry)
    {
        try
        {
            if (Directory.Exists(entry.Path)) Directory.Delete(entry.Path, true);
            Log.Info($"[Trash] Окончательно удалено: {entry.Path}");
            return true;
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            return false;
        }
    }

    public static int Clear()
    {
        int removed = 0;
        foreach (var entry in List())
        {
            if (Delete(entry)) removed++;
        }

        return removed;
    }

    public static long TotalBytes() => List().Sum(e => e.Bytes);

    private static long DirectorySize(string dir)
    {
        try
        {
            return Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories)
                .Sum(f => new FileInfo(f).Length);
        }
        catch
        {
            return 0;
        }
    }
}
