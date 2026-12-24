using NingLauncher.Services;
namespace NingLauncher.Core.Import;

/// <summary>Allowlisted, cancellable copying. Destination must be new; no writes to the source.</summary>
public static class ImportCopier
{
    private static readonly (ImportParts Part, string[] Names)[] Groups =
    {
        (ImportParts.Settings, new[] { "options.txt", "optionsof.txt", "optionsshaders.txt" }),
        (ImportParts.Mods, new[] { "mods" }), (ImportParts.Config, new[] { "config", "defaultconfigs", "kubejs", "scripts" }),
        (ImportParts.Worlds, new[] { "saves" }), (ImportParts.Resources, new[] { "resourcepacks", "shaderpacks" }),
        (ImportParts.Screenshots, new[] { "screenshots" }), (ImportParts.Servers, new[] { "servers.dat" })
    };
    public static ImportPlan Plan(ImportCandidate candidate, ImportParts parts, CancellationToken ct = default)
    {
        if (!candidate.Supported) throw new IOException(candidate.Problem);
        string root = Path.GetFullPath(candidate.GameDirectory); SafeFiles.RejectLinks(root);
        if (!Directory.Exists(root)) throw new DirectoryNotFoundException("Исходная папка больше не существует.");
        var files = new List<ImportFile>();
        foreach (var group in Groups.Where(g => parts.HasFlag(g.Part)))
        foreach (string name in group.Names)
        {
            ct.ThrowIfCancellationRequested(); string source = SafeFiles.Under(root, name);
            if (File.Exists(source)) AddFile(source);
            else if (Directory.Exists(source)) Walk(source, 0);
        }
        return new(candidate, parts, files);
        void Walk(string dir, int depth)
        {
            ct.ThrowIfCancellationRequested(); SafeFiles.RejectLinks(dir);
            if (depth > 64) throw new IOException("Слишком глубокая вложенность папок.");
            foreach (var file in Directory.EnumerateFiles(dir)) AddFile(file);
            foreach (var child in Directory.EnumerateDirectories(dir)) Walk(child, depth + 1);
        }
        void AddFile(string path)
        {
            ct.ThrowIfCancellationRequested(); SafeFiles.RejectLinks(path);
            if (files.Count >= 250_000) throw new IOException("В одной сборке более 250 000 файлов. Переносите данные частями вручную.");
            var info = new FileInfo(path);
            files.Add(new(path, Path.GetRelativePath(root, path), info.Length, info.LastWriteTimeUtc));
        }
    }
    public static async Task CopyAsync(ImportPlan plan, string destination, IProgress<(long Done, long Total)>? progress = null, CancellationToken ct = default)
    {
        destination = Path.GetFullPath(destination); string source = Path.GetFullPath(plan.Candidate.GameDirectory);
        if (Overlaps(source, destination)) throw new IOException("Папки источника и назначения пересекаются.");
        SafeFiles.RejectLinks(destination); SafeFiles.RejectLinks(source);
        if (Directory.Exists(destination) || File.Exists(destination)) throw new IOException("Папка назначения уже существует.");
        ct.ThrowIfCancellationRequested();
        Directory.CreateDirectory(destination); long copied = 0; long lastReport = -1000;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            long total = plan.Bytes; var buffer = new byte[128 * 1024];
            foreach (var file in plan.Files)
            {
                ct.ThrowIfCancellationRequested();
                // Recheck the source after the preview; never follow newly introduced links.
                string inputPath = SafeFiles.Under(source, file.Relative);
                if (!Path.GetFullPath(file.Source).Equals(inputPath, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)) throw new IOException("Изменился путь источника.");
                var before = new FileInfo(inputPath);
                if (!before.Exists || before.Length != file.Length || before.LastWriteTimeUtc != file.Modified) throw new IOException("Исходные файлы изменились. Закройте игру и повторите поиск.");
                string outputPath = SafeFiles.Under(destination, file.Relative);
                Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
                await using (var input = new FileStream(inputPath, FileMode.Open, FileAccess.Read, FileShare.Read, buffer.Length, true))
                await using (var output = new FileStream(outputPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, buffer.Length, true))
                {
                    long size = 0; int count;
                    while ((count = await input.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                    {
                        size += count; if (size > file.Length) throw new IOException("Размер исходного файла изменился.");
                        await output.WriteAsync(buffer.AsMemory(0, count), ct).ConfigureAwait(false); copied += count;
                        if (clock.ElapsedMilliseconds - lastReport >= 100)
                        { lastReport = clock.ElapsedMilliseconds; progress?.Report((copied, total)); }
                    }
                    if (size != file.Length) throw new IOException("Исходный файл прочитан не полностью.");
                }
                before.Refresh();
                if (before.Length != file.Length || before.LastWriteTimeUtc != file.Modified) throw new IOException("Исходный файл изменился во время копирования.");
                File.SetLastWriteTimeUtc(outputPath, file.Modified);
            }
            ct.ThrowIfCancellationRequested(); progress?.Report((copied, plan.Bytes));
        }
        catch
        {
            // Only our newly created destination is eligible for rollback.
            if (Directory.Exists(destination)) Directory.Delete(destination, true);
            throw;
        }
    }
    public static bool Overlaps(string a, string b)
    {
        a = Path.GetFullPath(a).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        b = Path.GetFullPath(b).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return a.StartsWith(b, comparison) || b.StartsWith(a, comparison);
    }
}
