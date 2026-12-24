using System.IO.Compression;
namespace NingLauncher.Services;
public sealed class SnapshotStore
{
    private static readonly SemaphoreSlim Gate = new(1, 1);
    public static string[] List(string root) => Directory.Exists(root)
        ? Directory.GetFiles(root, "*.zip").OrderByDescending(Path.GetFileName).ToArray() : Array.Empty<string>();
    public static async Task<string> CreateAsync(string source, string root, int keep, CancellationToken ct = default)
    {
        await Gate.WaitAsync(ct);
        try { return await Task.Run(() => Create(source, root, keep, ct), ct); }
        finally { Gate.Release(); }
    }
    private static string Create(string source, string root, int keep, CancellationToken ct)
    {
        SafeFiles.RejectLinks(root); Directory.CreateDirectory(root);
        string dest = Path.Combine(root, DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fffffff") + ".zip");
        try
        {
            using (var zip = ZipFile.Open(dest + ".tmp", ZipArchiveMode.Create))
                foreach (string folder in new[] { "saves", "config" })
                {
                    zip.CreateEntry(folder + "/");
                    foreach (var file in SafeFiles.Files(Path.Combine(source, folder)))
                    { ct.ThrowIfCancellationRequested(); zip.CreateEntryFromFile(file, Path.GetRelativePath(source, file).Replace('\\', '/'), CompressionLevel.Fastest); }
                }
            ct.ThrowIfCancellationRequested(); File.Move(dest + ".tmp", dest);
            foreach (var old in List(root).Skip(Math.Clamp(keep, 1, 100))) File.Delete(old);
            return dest;
        }
        finally { if (File.Exists(dest + ".tmp")) File.Delete(dest + ".tmp"); }
    }
    public static async Task RestoreAsync(string source, string root, string archive, int keep, CancellationToken ct = default)
    {
        if (!List(root).Contains(archive, StringComparer.OrdinalIgnoreCase)) throw new IOException("Неизвестный снимок");
        await Gate.WaitAsync(ct);
        try
        {
            await Task.Run(() =>
            {
                string stage = Path.Combine(source, ".restore-" + Guid.NewGuid().ToString("N"));
                string rollback = stage + "-previous";
                var moved = new List<string>(); var installed = new List<string>();
                try
                {
                    SafeFiles.RejectLinks(source); SafeFiles.RejectLinks(archive);
                    SafeFiles.ExtractZip(archive, stage, ct: ct);
                    if (!Directory.Exists(Path.Combine(stage, "saves")) || !Directory.Exists(Path.Combine(stage, "config")))
                        throw new IOException("В снимке должны присутствовать каталоги saves и config");
                    if (Directory.EnumerateFileSystemEntries(stage).Any(p => Path.GetFileName(p) is not ("saves" or "config")))
                        throw new IOException("Архив содержит посторонние файлы");
                    // Stage before rotation: selected snapshot may be the oldest.
                    Create(source, root, keep, ct);
                    Directory.CreateDirectory(rollback);
                    foreach (string folder in new[] { "saves", "config" })
                    {
                        ct.ThrowIfCancellationRequested();
                        string target = SafeFiles.Under(source, folder);
                        if (Directory.Exists(target)) { Directory.Move(target, Path.Combine(rollback, folder)); moved.Add(folder); }
                        string from = Path.Combine(stage, folder);
                        if (Directory.Exists(from)) { Directory.Move(from, target); installed.Add(folder); }
                    }
                }
                catch
                {
                    foreach (var folder in installed) Directory.Delete(Path.Combine(source, folder), true);
                    foreach (var folder in moved) Directory.Move(Path.Combine(rollback, folder), Path.Combine(source, folder));
                    throw;
                }
                finally { if (Directory.Exists(stage)) Directory.Delete(stage, true); }
                // Only discard the previous tree after both replacements succeeded.
                if (Directory.Exists(rollback)) Directory.Delete(rollback, true);
            }, ct);
        }
        finally { Gate.Release(); }
    }
}
