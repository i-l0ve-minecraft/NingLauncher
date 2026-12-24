namespace NingLauncher.Services;
public sealed class StorageItem
{
    public bool Selected { get; set; }
    public string Name { get; init; } = "";
    public string Category { get; init; } = "";
    public string Path { get; init; } = "";
    public long Bytes { get; init; }
    public string Size => InstancePack.SizeTextOf(Bytes);
}
public static class StorageService
{
    public static List<StorageItem> Scan(Config cfg)
    {
        var rows = new List<StorageItem>();
        foreach (var instance in cfg.Instances.Where(i => !i.IsExternal))
        {
            string dir = SafeFiles.Under(Paths.InstancesDir, instance.Id);
            if (!Directory.Exists(dir)) continue;
            // Disjoint cleanup scopes: mods and legacy backups are excluded from the instance data row.
            Add(instance.Name + " · моды", "Моды", Path.Combine(dir, "mods"));
            Add(instance.Name + " · старые бэкапы", "Бэкапы", Path.Combine(dir, "backups"));
            foreach (var sub in Directory.EnumerateDirectories(dir).Where(d => Path.GetFileName(d) is not ("mods" or "backups")))
                Add(instance.Name + " · " + Path.GetFileName(sub), "Сборки", sub);
        }
        Add("Снимки сборок и config.json", "Бэкапы", Path.Combine(Paths.AppDir, "backups"));
        return rows;
        void Add(string name, string category, string path)
        {
            if (!Directory.Exists(path)) return;
            long size = SafeFiles.Files(path).Sum(f => new FileInfo(f).Length);
            rows.Add(new() { Name = name, Category = category, Path = path, Bytes = size });
        }
    }
    public static void Clean(Config cfg, IEnumerable<StorageItem> selected)
    {
        if (BackupService.GameRunning?.Invoke() == true || DownloadManager.Shared.IsBusy) throw new InvalidOperationException("Закройте игру и дождитесь завершения загрузок.");
        // Recreate allowlist at time of deletion; never accept arbitrary user-entered paths.
        var allowed = Scan(cfg).Select(i => i.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var row in selected)
        {
            if (!allowed.Contains(row.Path)) throw new IOException("Каталог больше не принадлежит выбранной сборке");
            SafeFiles.Files(row.Path).ToArray(); // Reject nested links before deleting anything in this scope.
            Directory.Delete(row.Path, true);
        }
    }
}
