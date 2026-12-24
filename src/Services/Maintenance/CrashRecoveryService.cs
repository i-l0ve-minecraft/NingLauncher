using System.Diagnostics;
using System.Text.Json;
namespace NingLauncher.Services;
public static class CrashRecoveryService
{
    private sealed class Trial
    {
        public string[] Files { get; set; } = Array.Empty<string>();
        public int ProcessId { get; set; }
        public long ProcessStart { get; set; }
    }
    private static string Journal(Instance i) => Path.Combine(i.Dir, ".ning-trial.json");
    public static bool HasTrial(Instance i) => File.Exists(Journal(i));
    public static CrashFinding Analyze(Instance instance)
    {
        var logs = SafeFiles.Files(Path.Combine(instance.Dir, "crash-reports"))
            .Where(p => Path.GetExtension(p).Equals(".txt", StringComparison.OrdinalIgnoreCase))
            .Where(p => File.GetLastWriteTimeUtc(p) >= (instance.LastPlayedAt ?? DateTime.UtcNow.AddDays(-7)))
            .OrderByDescending(File.GetLastWriteTimeUtc).Take(1).ToList();
        string latest = SafeFiles.Under(instance.Dir, "logs/latest.log");
        if (File.Exists(latest)) logs.Add(latest);
        if (!string.IsNullOrEmpty(instance.LastLogPath) && File.Exists(instance.LastLogPath) && Path.GetFullPath(instance.LastLogPath).StartsWith(Path.GetFullPath(instance.Dir) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            logs.Add(instance.LastLogPath);
        return CrashAnalyzer.Analyze(string.Join("\n", logs.Select(p => CrashAnalyzer.ReadTail(p))),
            SafeFiles.Files(instance.ModsDir).Select(Path.GetFileName).OfType<string>());
    }
    public static void Begin(Instance instance, string[] files)
    {
        if (HasTrial(instance)) throw new IOException("Есть незавершённый пробный запуск. Закройте игру и перезапустите лаунчер для возврата модов.");
        foreach (var file in files)
        {
            if (Path.GetFileName(file) != file || !file.EndsWith(".jar", StringComparison.OrdinalIgnoreCase)) throw new IOException("Недопустимый мод");
            string path = SafeFiles.Under(instance.ModsDir, file);
            if (!File.Exists(path) || File.Exists(path + ".disabled")) throw new IOException("Не удаётся временно отключить " + file);
        }
        var trial = new Trial { Files = files };
        File.WriteAllText(Journal(instance), JsonSerializer.Serialize(trial));
        try { foreach (var file in files) { string path = SafeFiles.Under(instance.ModsDir, file); File.Move(path, path + ".disabled"); } }
        catch { Restore(instance); throw; }
    }
    public static void Attach(Instance instance, Process process)
    {
        if (!HasTrial(instance)) return;
        var trial = JsonSerializer.Deserialize<Trial>(File.ReadAllText(Journal(instance)))!;
        trial.ProcessId = process.Id; trial.ProcessStart = process.StartTime.ToUniversalTime().Ticks;
        File.WriteAllText(Journal(instance) + ".tmp", JsonSerializer.Serialize(trial)); File.Move(Journal(instance) + ".tmp", Journal(instance), true);
    }
    public static void Restore(Instance instance)
    {
        if (!HasTrial(instance)) return;
        var trial = JsonSerializer.Deserialize<Trial>(File.ReadAllText(Journal(instance))) ?? throw new IOException("Не читается журнал пробного запуска");
        if (trial.ProcessId > 0)
        {
            try
            {
                using var process = Process.GetProcessById(trial.ProcessId);
                if (!process.HasExited && process.StartTime.ToUniversalTime().Ticks == trial.ProcessStart) return;
            }
            catch (ArgumentException) { }
        }
        foreach (var file in trial.Files)
        {
            if (Path.GetFileName(file) != file || !file.EndsWith(".jar", StringComparison.OrdinalIgnoreCase)) throw new IOException("Некорректный журнал пробного запуска");
            string path = SafeFiles.Under(instance.ModsDir, file);
            if (File.Exists(path + ".disabled"))
            {
                if (File.Exists(path)) throw new IOException("Конфликт возврата мода " + file + ": сохранены оба файла.");
                File.Move(path + ".disabled", path);
            }
        }
        File.Delete(Journal(instance));
    }
}
