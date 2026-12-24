using System.Diagnostics;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace NingLauncher.Services;

/// <summary>Найденная установка Java.</summary>
public sealed class JavaInfo
{
    public string Path { get; init; } = "";
    public string Version { get; init; } = "";
    public int Major { get; init; }
    public string Source { get; init; } = "";

    public string Display => Major > 0 ? $"Java {Major}  ·  {Version}" : "Java (версия неизвестна)";
    public override string ToString() => $"{Display}   —   {Path}";
}

/// <summary>
/// Поиск установленных Java: JAVA_HOME, PATH, реестр, стандартные папки и runtime,
/// который скачал сам лаунчер. Плюс подбор подходящей версии под версию Minecraft.
/// </summary>
public static class JavaFinder
{
    private static List<JavaInfo>? _cache;

    /// <summary>Все найденные Java (кэшируется до перезапуска лаунчера).</summary>
    public static List<JavaInfo> FindAll(bool refresh = false)
    {
        if (_cache != null && !refresh) return _cache;

        var candidates = new List<(string Path, string Source)>();

        void Add(string? path, string source)
        {
            if (string.IsNullOrWhiteSpace(path)) return;

            var full = path.Trim().Trim('"');

            if (File.Exists(full))
            {
                candidates.Add((full, source));
                return;
            }

            // Папка установки: внутри должен быть bin\java.exe. Папку с именем java.exe
            // (сломанная установка в PATH) за Java не принимаем.
            if (Directory.Exists(full) && !full.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                var exe = System.IO.Path.Combine(full, "bin", "java.exe");
                if (File.Exists(exe)) candidates.Add((exe, source));
            }
        }

        Add(Environment.GetEnvironmentVariable("JAVA_HOME"), "JAVA_HOME");

        foreach (var dir in SafeSplit(Environment.GetEnvironmentVariable("PATH")))
            Add(System.IO.Path.Combine(dir, "java.exe"), "PATH");

        foreach (var (hive, subPath, source) in RegistryRoots())
        {
            foreach (var sub in SafeSubKeys(hive, subPath))
                Add(ReadRegistryJavaHome(hive, subPath + "\\" + sub), source);
        }

        var roots = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        }
        .Where(r => !string.IsNullOrWhiteSpace(r) && Directory.Exists(r))
        .Distinct(StringComparer.OrdinalIgnoreCase);

        string[] vendors =
        {
            "Java", "Eclipse Adoptium", "Eclipse Foundation", "Microsoft", "Zulu",
            "BellSoft", "Amazon Corretto", "Semeru", "JetBrains", "Programs",
        };

        foreach (var root in roots)
        {
            foreach (var vendor in vendors)
            {
                var dir = System.IO.Path.Combine(root, vendor);
                if (!Directory.Exists(dir)) continue;

                foreach (var exe in FindJavaExes(dir, depth: 3))
                    candidates.Add((exe, vendor.Contains("Programs") ? "Пользовательская" : vendor));
            }
        }

        // Runtime, скачанный лаунчером (shared\runtime\...\bin\java.exe)
        if (Directory.Exists(Paths.SharedRuntime))
        {
            foreach (var exe in FindJavaExes(Paths.SharedRuntime, depth: 5))
                candidates.Add((exe, "runtime лаунчера"));
        }

        var result = new List<JavaInfo>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var (path, source) in candidates)
        {
            string full;
            try { full = System.IO.Path.GetFullPath(path); } catch { continue; }
            if (!seen.Add(full)) continue;

            var info = Probe(full, source);
            if (info is { Major: > 0 }) result.Add(info);
            else if (info != null) Log.Info($"[Java] Пропускаю {full}: версию определить не удалось");
        }

        _cache = result
            .OrderByDescending(j => j.Major)
            .ThenBy(j => j.Path, StringComparer.OrdinalIgnoreCase)
            .ToList();

        Log.Info($"[Java] Найдено установок: {_cache.Count}" +
                 (_cache.Count == 0 ? "" : " — " + string.Join(", ", _cache.Select(j => $"Java {j.Major}"))));

        return _cache;
    }

    /// <summary>Читает версию из вывода java -XshowSettings:properties -version.</summary>
    public static JavaInfo? Probe(string javaExe, string source = "")
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = javaExe,
                Arguments = "-XshowSettings:properties -version",
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };

            using var process = Process.Start(psi);
            if (process == null) return null;

            var errRead = process.StandardError.ReadToEndAsync();
            var outRead = process.StandardOutput.ReadToEndAsync();
            if (!process.WaitForExit(4000))
            {
                try { process.Kill(true); } catch { }
                return null;
            }

            if (process.ExitCode != 0) return null;

            var text = errRead.GetAwaiter().GetResult() + outRead.GetAwaiter().GetResult();
            var match = Regex.Match(text, @"java\.version\s*=\s*(?<v>[^\r\n]+)");
            string version = match.Success ? match.Groups["v"].Value.Trim() : "";

            if (version.Length == 0)
            {
                var shortMatch = Regex.Match(text, @"(?:java|openjdk) version ""(?<v>[^""]+)""");
                if (shortMatch.Success) version = shortMatch.Groups["v"].Value.Trim();
            }

            return new JavaInfo
            {
                Path = javaExe,
                Version = version,
                Major = MajorOf(version),
                Source = source,
            };
        }
        catch (Exception ex)
        {
            Log.Info($"[Java] {javaExe}: {ex.Message}");
            return null;
        }
    }

    /// <summary>8 для "1.8.0_392", 21 для "21.0.1", 25 для "25-ea".</summary>
    public static int MajorOf(string? version)
    {
        if (string.IsNullOrWhiteSpace(version)) return 0;

        // Сначала ведущие цифры: "25-ea" → "25", "17" → "17".
        var match = Regex.Match(version, @"^(?<major>\d+)(?:\.(?<minor>\d+))?");
        if (!match.Success) return 0;

        int major = int.Parse(match.Groups["major"].Value);

        // Старая схема: 1.8.0_392 — значимая часть вторая.
        if (major == 1 && match.Groups["minor"].Success && int.TryParse(match.Groups["minor"].Value, out int legacy))
            return legacy;

        return major;
    }

    /// <summary>Какая Java нужна этой версии Minecraft (без учёта модов).</summary>
    public static int RequiredMajor(string? mcVersion)
    {
        var v = ParseMc(mcVersion);
        if (v == null) return 17;

        // Minecraft 26.x (новая нумерация) требует Java 25.
        if (v.Major >= 26) return 25;

        // 1.20.5+ (и весь 1.21) — Java 21; 1.17–1.20.4 — Java 17; ниже — Java 8.
        if (v >= new Version(1, 20, 5)) return 21;
        if (v >= new Version(1, 17)) return 17;
        return 8;
    }

    /// <summary>Подходящая Java: точное совпадение, иначе ближайшая старшая; null — подходящей нет.</summary>
    public static JavaInfo? Best(IEnumerable<JavaInfo> list, string? mcVersion) =>
        Best(list, RequiredMajor(mcVersion));

    public static JavaInfo? Best(IEnumerable<JavaInfo> list, int required)
    {
        var all = list.ToList();
        if (all.Count == 0) return null;

        return all.FirstOrDefault(j => j.Major == required)
               ?? all.Where(j => j.Major > required).OrderBy(j => j.Major).FirstOrDefault();
    }

    /// <summary>
    /// Итоговый путь Java для запуска: настройка инстанса → настройка лаунчера → автоподбор.
    /// required — какой major просит сама версия игры (из её json), а не наша таблица.
    /// Если подходящей версии нет, берём самую новую — игра может ругнуться,
    /// но лучше попробовать, чем не запуститься совсем.
    /// </summary>
    public static string? Resolve(Instance instance, Config cfg, int required, out bool mismatch)
    {
        mismatch = false;

        if (!string.IsNullOrWhiteSpace(instance.JavaPath) && File.Exists(instance.JavaPath))
            return instance.JavaPath;

        if (!string.IsNullOrWhiteSpace(cfg.JavaPath) && File.Exists(cfg.JavaPath))
        {
            int picked = Probe(cfg.JavaPath)?.Major ?? 0;
            mismatch = picked > 0 && picked < required;
            return cfg.JavaPath;
        }

        var found = FindAll();
        var best = Best(found, required);
        if (best != null) return best.Path;

        var newest = found.OrderByDescending(j => j.Major).FirstOrDefault();
        if (newest == null) return null;

        mismatch = true;
        return newest.Path;
    }

    /// <summary>Перегрузка для мест, где требуется только «под версию Minecraft».</summary>
    public static string? Resolve(Instance instance, Config cfg, out bool mismatch) =>
        Resolve(instance, cfg, RequiredMajor(instance.McVersion), out mismatch);

    private static Version? ParseMc(string? mcVersion)
    {
        var match = Regex.Match(mcVersion ?? "", @"^(?<major>\d+)\.(?<minor>\d+)(?:\.(?<patch>\d+))?");
        if (!match.Success) return null;

        int major = int.Parse(match.Groups["major"].Value);
        int minor = int.Parse(match.Groups["minor"].Value);
        int patch = match.Groups["patch"].Success ? int.Parse(match.Groups["patch"].Value) : 0;
        return new Version(major, minor, patch);
    }

    private static IEnumerable<string> FindJavaExes(string root, int depth)
    {
        var results = new List<string>();
        var queue = new Queue<(string Dir, int Level)>();
        queue.Enqueue((root, 0));

        while (queue.Count > 0)
        {
            var (dir, level) = queue.Dequeue();
            if (level > depth) continue;

            try
            {
                var exe = System.IO.Path.Combine(dir, "bin", "java.exe");
                if (File.Exists(exe)) results.Add(exe);

                foreach (var sub in Directory.EnumerateDirectories(dir))
                {
                    // Пропускаем тяжёлые служебные папки.
                    var name = System.IO.Path.GetFileName(sub);
                    if (name.Equals("saves", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("bin", StringComparison.OrdinalIgnoreCase)) continue;

                    queue.Enqueue((sub, level + 1));
                }
            }
            catch { }
        }

        return results;
    }

    private static IEnumerable<(RegistryKey Hive, string SubPath, string Source)> RegistryRoots()
    {
        yield return (Registry.LocalMachine, @"SOFTWARE\JavaSoft\Java Runtime Environment", "реестр (JRE)");
        yield return (Registry.LocalMachine, @"SOFTWARE\JavaSoft\JDK", "реестр (JDK)");
        yield return (Registry.LocalMachine, @"SOFTWARE\JavaSoft\JRE", "реестр (JRE)");
        yield return (Registry.CurrentUser, @"SOFTWARE\JavaSoft\Java Runtime Environment", "реестр (JRE)");
        yield return (Registry.CurrentUser, @"SOFTWARE\JavaSoft\JDK", "реестр (JDK)");
    }

    private static List<string> SafeSubKeys(RegistryKey root, string subPath)
    {
        try
        {
            using var key = root.OpenSubKey(subPath);
            return key?.GetSubKeyNames().ToList() ?? new List<string>();
        }
        catch
        {
            return new List<string>();
        }
    }

    private static string? ReadRegistryJavaHome(RegistryKey root, string subPath)
    {
        try
        {
            using var key = root.OpenSubKey(subPath);
            return key?.GetValue("JavaHome") as string;
        }
        catch
        {
            return null;
        }
    }

    private static List<string> SafeSplit(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? new List<string>()
            : value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
}
