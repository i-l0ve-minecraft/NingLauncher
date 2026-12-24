using CmlLib.Core;
using CmlLib.Core.Auth;
using CmlLib.Core.Auth.Microsoft;
using CmlLib.Core.ProcessBuilder;
using System.Diagnostics;
using System.Linq;
using System.Text.RegularExpressions;

namespace NingLauncher.Services; // ВАЖНО: Пространство имен Services

public static class GameService
{
    /// <summary>
    /// Раскладка путей для инстанса: игра запускается в versions\&lt;id&gt;, а библиотеки,
    /// ассеты, версии и runtime берутся из общего кэша shared\.
    /// Для подключённой внешней .minecraft всё остаётся внутри неё.
    /// </summary>
    public static MinecraftPath BuildPath(Instance instance)
    {
        if (instance.IsExternal)
            return new MinecraftPath(instance.Dir);

        return new MinecraftPath
        {
            BasePath = instance.Dir,
            Library = Paths.SharedLibraries,
            Versions = Paths.SharedVersions,
            Assets = Paths.SharedAssets,
            Runtime = Paths.SharedRuntime,
            Resource = Paths.SharedResources,
        };
    }

    private static MinecraftLauncher CreateLauncher(Instance instance, Action<string, double>? onProgress)
    {
        var parameters = MinecraftLauncherParameters.CreateDefault(BuildPath(instance));
        parameters.GameInstaller = new ManagedGameInstaller();
        var launcher = new MinecraftLauncher(parameters);

        if (onProgress != null)
            launcher.FileProgressChanged += (_, e) => onProgress(e.Name ?? "", e.TotalTasks > 0 ? (double)e.ProgressedTasks / e.TotalTasks : 0);
        return launcher;
    }

    /// <summary>Докачивает/проверяет файлы версии. Пишет в общий кэш, если инстанс управляемый.</summary>
    public static async Task InstallAsync(Instance instance, string versionId, Action<string, double>? onProgress = null)
    {
        Directory.CreateDirectory(instance.Dir);
        var launcher = CreateLauncher(instance, onProgress);
        await launcher.InstallAsync(versionId);
    }

    public static async Task<Process> LaunchAsync(Instance instance, string username, string uuid,
        string accessToken, int ramMb, string? javaPath, string? jvmArgs, bool showConsole = false, bool captureLogs = true)
    {
        Directory.CreateDirectory(instance.Dir);

        var launcher = CreateLauncher(instance, null);
        var option = new MLaunchOption
        {
            Session = new MSession(username, accessToken, uuid),
            MaximumRamMb = ramMb,
        };

        // Установка пути к Java
        if (!string.IsNullOrWhiteSpace(javaPath))
            option.JavaPath = javaPath;

        // Аргументы JVM
        if (!string.IsNullOrWhiteSpace(jvmArgs))
        {
            option.ExtraJvmArguments = jvmArgs.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Select(arg => new MArgument(arg))
                .ToList();
        }

        var process = await launcher.BuildProcessAsync(instance.VersionId, option);

        // Новая игра просит JVM-флаги, которых нет в старых Java (например,
        // --sun-misc-unsafe-memory-access=allow требует Java 24+). Если выбрана старая
        // Java, такой флаг роняет запуск с «Unrecognized option» — убираем его.
        int javaMajor = JavaFinder.Probe(javaPath ?? process.StartInfo.FileName)?.Major ?? 0;
        int removedFlags = JvmArguments.Sanitize(process.StartInfo, javaMajor);

        Log.Info($"[Launch] «{instance.Name}»: java {process.StartInfo.FileName} (major {javaMajor}), " +
                 $"версия {instance.VersionId}, убрано неподдерживаемых флагов: {removedFlags}");

        if (removedFlags > 0)
            Log.Info("[Launch] JVM-аргументы после чистки: " + process.StartInfo.Arguments);

        // Отладка: NINGLAUNCHER_LAUNCH_DUMP=<файл> — сохранить итоговую командную строку и не запускать игру.
        var dumpPath = Environment.GetEnvironmentVariable("NINGLAUNCHER_LAUNCH_DUMP");
        if (!string.IsNullOrWhiteSpace(dumpPath))
        {
            try
            {
                File.WriteAllText(dumpPath,
                    $"java: {process.StartInfo.FileName}\nmajor: {javaMajor}\nremoved: {removedFlags}\n\n{process.StartInfo.Arguments}");
            }
            catch (Exception ex) { Log.Error(ex); }

            throw new InvalidOperationException("NINGLAUNCHER_LAUNCH_DUMP: запуск остановлен для проверки аргументов");
        }

        // --- ХУКИ ---
        string workDir = instance.Dir;
        string instId = instance.VersionId;

        var vars = new Dictionary<string, string>
        {
            { "$INST_NAME", instance.Name },
            { "$INST_ID", instId },
            { "$INST_DIR", workDir },
            { "$INST_MC_DIR", workDir },
            { "$INST_JAVA", process.StartInfo.FileName },
            { "$INST_JAVA_ARGS", process.StartInfo.Arguments }
        };

        // Pre-launch может быть долгим (git pull, синк модов) — не вешаем окно.
        if (!string.IsNullOrWhiteSpace(instance.PreLaunch))
        {
            string cmd = ReplaceVars(instance.PreLaunch, vars);
            await Task.Run(() => RunCommand(workDir, cmd, wait: true));
        }

        if (!string.IsNullOrWhiteSpace(instance.Wrapper))
        {
            string wrapperCmd = ReplaceVars(instance.Wrapper, vars).Trim();

            // Раньше вся строка целиком уходила в FileName: путь с аргументами ломал запуск.
            var (wrapperExe, wrapperArgs) = SplitCommand(wrapperCmd);
            if (!string.IsNullOrEmpty(wrapperExe))
            {
                string originalExe = process.StartInfo.FileName;
                string originalArgs = process.StartInfo.Arguments;

                process.StartInfo.FileName = wrapperExe;
                process.StartInfo.Arguments = string.IsNullOrWhiteSpace(wrapperArgs)
                    ? $"\"{originalExe}\" {originalArgs}"
                    : $"{wrapperArgs} \"{originalExe}\" {originalArgs}";
            }
        }

        string logsDir = Path.Combine(workDir, "logs");
        Directory.CreateDirectory(logsDir);
        string logFile = Path.Combine(logsDir, $"launcher-{DateTime.Now:yyyyMMdd-HHmmss}.log");
        instance.LastLogPath = logFile;
        instance.LastPlayedAt = DateTime.UtcNow;

        // Native Java console owns stdout/stderr when requested; Minecraft still writes logs/latest.log.
        captureLogs = captureLogs && !showConsole;
        process.StartInfo.CreateNoWindow = !showConsole;
        if (showConsole && Path.GetFileName(process.StartInfo.FileName).Equals("javaw.exe", StringComparison.OrdinalIgnoreCase))
            process.StartInfo.FileName = Path.Combine(Path.GetDirectoryName(process.StartInfo.FileName)!, "java.exe");
        process.StartInfo.RedirectStandardOutput = captureLogs;
        process.StartInfo.RedirectStandardError = captureLogs;
        process.StartInfo.UseShellExecute = false;

        var sink = new LogSink(logFile);
        process.OutputDataReceived += (_, e) => { if (e.Data != null) sink.WriteLine(e.Data); };
        process.ErrorDataReceived += (_, e) => { if (e.Data != null) sink.WriteLine("[ERROR] " + e.Data); };

        // Лог закрываем всегда, когда игра завершилась, а не только при заданном PostExit.
        string? postCmd = string.IsNullOrWhiteSpace(instance.PostExit)
            ? null
            : ReplaceVars(instance.PostExit, vars);

        process.EnableRaisingEvents = true;
        process.Exited += (_, _) =>
        {
            sink.Close();
            if (postCmd != null) RunCommand(workDir, postCmd, wait: false);
        };

        try
        {
            process.Start();
            if (captureLogs) { process.BeginOutputReadLine(); process.BeginErrorReadLine(); }
        }
        catch { sink.Close(); throw; }

        return process;
    }

    /// <summary>Потокобезопасная запись вывода игры в файл; закрывается по завершении процесса.</summary>
    private sealed class LogSink
    {
        private readonly object _sync = new();
        private StreamWriter? _writer;

        public LogSink(string path)
        {
            try { _writer = new StreamWriter(path) { AutoFlush = true }; }
            catch (Exception ex) { Log.Error(ex); }
        }

        public void WriteLine(string line)
        {
            lock (_sync)
            {
                if (_writer == null) return;
                try { _writer.WriteLine(line); } catch { }
            }
        }

        public void Close()
        {
            lock (_sync)
            {
                try { _writer?.Dispose(); } catch { }
                _writer = null;
            }
        }
    }

    /// <summary>Разбирает «путь [аргументы]» с учётом кавычек.</summary>
    private static (string Exe, string Args) SplitCommand(string command)
    {
        command = command.Trim();
        if (command.Length == 0) return ("", "");

        if (command[0] == '"')
        {
            int end = command.IndexOf('"', 1);
            if (end > 0)
                return (command.Substring(1, end - 1), command.Substring(end + 1).Trim());
        }

        // Без кавычек: если такого файла нет — считаем, что первое слово это exe.
        if (!File.Exists(command))
        {
            int space = command.IndexOf(' ');
            if (space > 0)
                return (command.Substring(0, space), command.Substring(space + 1).Trim());
        }

        return (command, "");
    }

    private static string ReplaceVars(string input, Dictionary<string, string> vars)
    {
        foreach (var kvp in vars) input = input.Replace(kvp.Key, kvp.Value);
        return input;
    }

    private static void RunCommand(string workDir, string command, bool wait)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = "/c " + command,
                WorkingDirectory = workDir,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            var p = Process.Start(psi);
            if (wait) p?.WaitForExit();
        }
        catch (Exception ex) { Log.Error(ex); }
    }

    public static async Task<MSession> MicrosoftLoginAsync(bool interactive)
    {
        var handler = JELoginHandlerBuilder.BuildDefault();
        return interactive ? await handler.AuthenticateInteractively() : await handler.Authenticate();
    }
}
