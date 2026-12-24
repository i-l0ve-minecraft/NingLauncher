using System.Text.Json;

namespace NingLauncher.Core.Gallery;

public sealed record ScreenshotFolder(string Id, string Name, string Directory);
public sealed record ScreenshotEntry(string Key, string InstanceId, string InstanceName, string Path,
    DateTime ModifiedUtc, long Length, bool IsFavorite)
{
    public string FileName => System.IO.Path.GetFileName(Path);
}
public sealed record ScreenshotScan(IReadOnlyList<ScreenshotEntry> Items, IReadOnlyList<string> Warnings);

/// <summary>Read-only index of original files. Favorites are the only data this service writes.</summary>
public sealed class ScreenshotLibrary
{
    private readonly string _favoritesFile;
    private readonly HashSet<string> _favorites;
    private readonly object _gate = new();
    private readonly StringComparer _paths = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    public string? Warning { get; }
    private readonly bool _canSave = true;

    public ScreenshotLibrary(string favoritesFile)
    {
        _favoritesFile = favoritesFile;
        try
        {
            _favorites = File.Exists(favoritesFile)
                ? new(JsonSerializer.Deserialize<string[]>(File.ReadAllText(favoritesFile)) ?? throw new JsonException(), StringComparer.Ordinal)
                : new(StringComparer.Ordinal);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            _favorites = new(StringComparer.Ordinal);
            _canSave = false; // Never replace an unreadable user file with an empty list.
            Warning = "Не удалось прочитать избранное. Файл сохранён без изменений; проверьте screenshot-favorites.json и перезапустите лаунчер.";
        }
    }

    public ScreenshotScan Scan(IEnumerable<ScreenshotFolder> folders, CancellationToken ct = default)
    {
        var result = new List<ScreenshotEntry>();
        var warnings = new List<string>();
        var seen = new HashSet<string>(_paths);
        HashSet<string> favorites;
        lock (_gate) favorites = new(_favorites, StringComparer.Ordinal);
        foreach (var folder in folders)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                // No recursive traversal: Minecraft writes directly into screenshots/.
                foreach (var path in Directory.EnumerateFiles(folder.Directory))
                {
                    ct.ThrowIfCancellationRequested();
                    if (!IsImage(path)) continue;
                    try
                    {
                        var info = new FileInfo(path);
                        if ((info.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                        var full = System.IO.Path.GetFullPath(path);
                        if (!seen.Add(full)) continue;
                        // Instance ID survives a display-name change and moving the data root.
                        var key = folder.Id + "/" + info.Name;
                        result.Add(new(key, folder.Id, folder.Name, full, info.LastWriteTimeUtc, info.Length, favorites.Contains(key)));
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { warnings.Add(folder.Name + ": файл недоступен"); }
                }
            }
            catch (DirectoryNotFoundException) { } // A new instance may not have a screenshots folder yet.
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            { warnings.Add(folder.Name + ": папка скриншотов недоступна"); }
        }
        if (Warning != null) warnings.Add(Warning);
        return new(Order(result).ToArray(), warnings.Distinct().ToArray());
    }

    public IReadOnlyList<ScreenshotEntry> WithCurrentFavorites(IEnumerable<ScreenshotEntry> items)
    {
        lock (_gate) return Order(items.Select(x => x with { IsFavorite = _favorites.Contains(x.Key) })).ToArray();
    }

    public static bool IsImage(string path) => System.IO.Path.GetExtension(path).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".bmp";
    public static IOrderedEnumerable<ScreenshotEntry> Order(IEnumerable<ScreenshotEntry> items) => items
        .OrderByDescending(x => x.IsFavorite).ThenByDescending(x => x.ModifiedUtc).ThenBy(x => x.Key, StringComparer.Ordinal);

    public void SetFavorite(string key, bool value)
    {
        lock (_gate)
        {
            if (!_canSave) throw new IOException(Warning);
            var next = new HashSet<string>(_favorites, StringComparer.Ordinal);
            if (value) next.Add(key); else next.Remove(key);
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(_favoritesFile))!);
            string temp = _favoritesFile + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    JsonSerializer.Serialize(stream, next.OrderBy(x => x).ToArray());
                    stream.Flush(true);
                }
                File.Move(temp, _favoritesFile, true);
                _favorites.Clear();
                _favorites.UnionWith(next);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
    }
}
