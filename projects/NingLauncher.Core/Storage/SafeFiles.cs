using System.IO.Compression;
namespace NingLauncher.Services;
public static class SafeFiles
{
    public static string Under(string root, string relative)
    {
        if (string.IsNullOrWhiteSpace(relative) || relative.Contains(':') || Path.IsPathRooted(relative)) throw new IOException("Недопустимый путь");
        root = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        string full = Path.GetFullPath(Path.Combine(root, relative.Replace('\\', '/')));
        if (!full.StartsWith(root, (OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))) throw new IOException("Путь выходит за каталог");
        RejectLinks(root); RejectLinks(full);
        return full;
    }
    public static void RejectLinks(string path)
    {
        for (string? p = Path.GetFullPath(path); p != null; p = Path.GetDirectoryName(p))
            if ((File.Exists(p) || Directory.Exists(p)) && (File.GetAttributes(p) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Ссылки и junction не поддерживаются: " + Path.GetFileName(p));
    }
    public static IEnumerable<string> Files(string root)
    {
        RejectLinks(root);
        if (!Directory.Exists(root)) yield break;
        foreach (var file in Directory.EnumerateFiles(root)) { RejectLinks(file); yield return file; }
        foreach (var dir in Directory.EnumerateDirectories(root))
            foreach (var file in Files(dir)) yield return file;
    }
    public static async Task WriteAtomicAsync(string target, byte[] bytes, CancellationToken ct = default)
    {
        RejectLinks(target); Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(target))!);
        string temp = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try { await File.WriteAllBytesAsync(temp, bytes, ct); ct.ThrowIfCancellationRequested(); File.Move(temp, target, true); }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
    public static void ExtractZip(string archive, string target, long maxBytes = 8L * 1024 * 1024 * 1024, CancellationToken ct = default)
    {
        using var zip = ZipFile.OpenRead(archive);
        long total = 0;
        foreach (var entry in zip.Entries)
        {
            ct.ThrowIfCancellationRequested();
            if ((entry.ExternalAttributes >> 16 & 0xF000) == 0xA000) throw new IOException("Ссылка в архиве");
            string path = Under(target, entry.FullName);
            total = checked(total + entry.Length);
            if (total > maxBytes) throw new IOException("Слишком большой архив");
            if (entry.FullName.EndsWith('/')) { Directory.CreateDirectory(path); continue; }
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var input = entry.Open(); using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
            var buffer = new byte[65536]; int count; long actual = 0;
            while ((count = input.Read(buffer, 0, buffer.Length)) > 0)
            { ct.ThrowIfCancellationRequested(); actual += count; if (actual > entry.Length) throw new IOException("Размер записи архива не совпадает"); output.Write(buffer, 0, count); }
            if (actual != entry.Length) throw new IOException("Неполная запись архива");
        }
    }
}
