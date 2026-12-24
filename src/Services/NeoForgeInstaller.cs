using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;

namespace NingLauncher.Services;

/// <summary>
/// Установка клиента NeoForge. Версия подбирается по maven-metadata.xml, затем скачивается
/// официальный установщик и запускается в headless-режиме в общий каталог лаунчера.
/// Установщик создаёт versions\&lt;id&gt;\&lt;id&gt;.json и libraries\..., которые затем использует CmlLib.
/// </summary>
public static class NeoForgeInstaller
{
    public const string MavenRoot = "https://maven.neoforged.net/releases/net/neoforged/neoforge";

    // Отладка/зеркало: NINGLAUNCHER_NEOFORGE_MAVEN подменяет адрес Maven-репозитория.
    private static readonly string BaseUrl = ResolveBaseUrl();

    private static readonly HttpClient Http = CreateHttp();

    private static string ResolveBaseUrl()
    {
        var custom = Environment.GetEnvironmentVariable("NINGLAUNCHER_NEOFORGE_MAVEN");
        return string.IsNullOrWhiteSpace(custom) ? MavenRoot : custom.TrimEnd('/');
    }

    private static HttpClient CreateHttp()
    {
        var handler = new HttpClientHandler
        {
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
        };
        var client = new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(10) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("NingLauncher/3.4");
        return client;
    }

    /// <summary>Префикс версий NeoForge для версии Minecraft: 1.21.1 → 21.1.; 1.21 → 21.0.; 26.1 → 26.1.0.</summary>
    public static string VersionPrefix(string? mcVersion)
    {
        var v = (mcVersion ?? "").Trim();
        if (v.Length == 0) return "";

        var parts = v.Split('.');
        for (int i = 0; i < Math.Min(parts.Length, 3); i++)
            if (!IsDigits(parts[i])) return "";

        // До 26.x: 1.<minor>.<patch>, NeoForge нумеруется <minor>.<patch>.<build>.
        if (parts[0] == "1")
        {
            if (parts.Length < 2) return "";
            return $"{parts[1]}.{(parts.Length > 2 ? parts[2] : "0")}.";
        }

        // CalVer: <year>.<release>[.<patch>], NeoForge нумеруется <year>.<release>.<patch>.<build>.
        if (parts.Length < 2) return "";
        return $"{parts[0]}.{parts[1]}.{(parts.Length > 2 ? parts[2] : "0")}.";
    }

    /// <summary>Последняя версия NeoForge для указанной версии Minecraft. Стабильные важнее бета-версий.</summary>
    public static string? PickVersion(IEnumerable<string> versions, string? mcVersion)
    {
        var prefix = VersionPrefix(mcVersion);
        if (prefix.Length == 0) return null;

        var candidates = versions
            .Where(v => !string.IsNullOrWhiteSpace(v) && v.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (candidates.Count == 0) return null;

        var stable = candidates.Where(v => v.IndexOf('-') < 0 && v.IndexOf('+') < 0).ToList();
        return (stable.Count > 0 ? stable : candidates)
            .OrderByDescending(v => BuildNumber(v, prefix))
            .ThenByDescending(v => v, StringComparer.OrdinalIgnoreCase)
            .First();
    }

    public static async Task<string?> FindVersionAsync(string? mcVersion, CancellationToken ct = default)
    {
        string xml;
        try
        {
            xml = await Http.GetStringAsync(BaseUrl + "/maven-metadata.xml", ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new InvalidOperationException("Не удалось получить список версий NeoForge: " + ex.Message, ex);
        }

        var doc = XDocument.Parse(xml);
        var versions = doc.Descendants("version").Select(e => e.Value.Trim()).Where(v => v.Length > 0);
        return PickVersion(versions, mcVersion);
    }

    public static string InstallerUrl(string version) =>
        $"{BaseUrl}/{Uri.EscapeDataString(version)}/neoforge-{Uri.EscapeDataString(version)}-installer.jar";

    /// <summary>
    /// Устанавливает последний подходящий NeoForge для mcVersion в sharedDir и возвращает id версии
    /// (например, neoforge-21.1.268), которую после этого можно передать в GameService.InstallAsync.
    /// </summary>
    public static async Task<string> InstallAsync(
        string mcVersion,
        string sharedDir,
        string javaExe,
        Action<string, double>? onProgress = null,
        CancellationToken ct = default, string? loaderVersion = null)
    {
        if (string.IsNullOrWhiteSpace(mcVersion)) throw new ArgumentException("Не указана версия Minecraft", nameof(mcVersion));
        if (string.IsNullOrWhiteSpace(sharedDir)) throw new ArgumentException("Не указан каталог установки", nameof(sharedDir));
        if (!File.Exists(javaExe)) throw new FileNotFoundException("Java для установщика NeoForge не найдена", javaExe);

        onProgress?.Invoke($"NeoForge: ищу версию для Minecraft {mcVersion}…", 0.01);
        if (!string.IsNullOrWhiteSpace(loaderVersion) && PickVersion(new[] { loaderVersion }, mcVersion) != loaderVersion)
            throw new InvalidOperationException("Указанная версия NeoForge не соответствует Minecraft.");
        var version = !string.IsNullOrWhiteSpace(loaderVersion) ? loaderVersion : await FindVersionAsync(mcVersion, ct)
            ?? throw new InvalidOperationException($"NeoForge пока не поддерживает Minecraft {mcVersion}");

        var cacheDir = Path.Combine(sharedDir, "neoforge");
        Directory.CreateDirectory(cacheDir);
        var installer = Path.Combine(cacheDir, $"neoforge-{version}-installer.jar");

        string? profileId = null;
        if (File.Exists(installer))
        {
            try { profileId = ReadProfileId(installer); }
            catch
            {
                // Битый/недокачанный установщик заменяем.
                try { File.Delete(installer); } catch { }
            }
        }

        if (!File.Exists(installer))
        {
            onProgress?.Invoke($"NeoForge: скачиваю установщик {version}…", 0.03);
            var tmp = installer + ".tmp";
            try
            {
                await DownloadManager.Shared.DownloadAsync(InstallerUrl(version), tmp, "NeoForge", ct);
                File.Move(tmp, installer, true);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                try { File.Delete(tmp); } catch { }
                throw new InvalidOperationException($"Не удалось скачать установщик NeoForge {version}: {ex.Message}", ex);
            }
        }

        profileId ??= ReadProfileId(installer);
        if (string.IsNullOrWhiteSpace(profileId))
            throw new InvalidOperationException($"В установщике NeoForge {version} не найден профиль установки");

        Directory.CreateDirectory(sharedDir);
        Directory.CreateDirectory(Path.Combine(sharedDir, "versions"));
        Directory.CreateDirectory(Path.Combine(sharedDir, "libraries"));

        // Официальный установщик отказывается работать без профилей лаунчера.
        var launcherProfiles = Path.Combine(sharedDir, "launcher_profiles.json");
        if (!File.Exists(launcherProfiles))
            await File.WriteAllTextAsync(launcherProfiles, "{\n  \"profiles\": {}\n}\n", ct);

        onProgress?.Invoke($"NeoForge: установка {version}…", 0.05);
        await RunInstallerAsync(javaExe, installer, sharedDir, onProgress, ct);

        var profileJson = Path.Combine(sharedDir, "versions", profileId, profileId + ".json");
        if (!File.Exists(profileJson))
            throw new InvalidOperationException($"Установщик NeoForge завершился, но профиль {profileId} не появился");

        return profileId;
    }

    /// <summary>Читает id версии из install_profile.json внутри установщика NeoForge.</summary>
    public static string? ReadProfileId(string installerPath)
    {
        using var zip = ZipFile.OpenRead(installerPath);
        var entry = zip.Entries.FirstOrDefault(e =>
            string.Equals(e.FullName, "install_profile.json", StringComparison.OrdinalIgnoreCase));
        if (entry == null) return null;

        using var stream = entry.Open();
        using var doc = JsonDocument.Parse(stream);
        if (doc.RootElement.TryGetProperty("version", out var version) && version.ValueKind == JsonValueKind.String)
            return version.GetString();
        return null;
    }

    private static async Task RunInstallerAsync(
        string javaExe,
        string installer,
        string targetDir,
        Action<string, double>? onProgress,
        CancellationToken ct)
    {
        var psi = new ProcessStartInfo
        {
            FileName = javaExe,
            WorkingDirectory = targetDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        psi.ArgumentList.Add("-jar");
        psi.ArgumentList.Add(installer);
        psi.ArgumentList.Add("--installClient");
        psi.ArgumentList.Add(targetDir);

        var tail = new Queue<string>();
        var sync = new object();

        void AddLine(string line)
        {
            line = line.Trim();
            if (line.Length == 0) return;
            lock (sync)
            {
                tail.Enqueue(line);
                while (tail.Count > 30) tail.Dequeue();
            }
        }

        void Stage(string line)
        {
            var low = line.ToLowerInvariant();
            if (low.Contains("extracting json"))
                onProgress?.Invoke("NeoForge: распаковка профиля…", 0.08);
            else if (low.Contains("considering minecraft client jar"))
                onProgress?.Invoke("NeoForge: проверка клиента Minecraft…", 0.10);
            else if (low.Contains("downloading libraries"))
                onProgress?.Invoke("NeoForge: загрузка библиотек…", 0.12);
            else if (low.Contains("building processor") || low.Contains("processor:"))
                onProgress?.Invoke("NeoForge: подготовка патчей…", 0.20);
            else if (low.Contains("injecting profile"))
                onProgress?.Invoke("NeoForge: сохранение профиля…", 0.40);
        }

        using var process = new Process { StartInfo = psi };
        process.OutputDataReceived += (_, e) =>
        {
            if (e.Data == null) return;
            AddLine(e.Data);
            Stage(e.Data);
        };
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data == null) return;
            AddLine(e.Data);
            Stage(e.Data);
        };

        try
        {
            if (!process.Start()) throw new InvalidOperationException("Не удалось запустить установщик NeoForge");
        }
        catch (Exception ex) when (ex is not InvalidOperationException)
        {
            throw new InvalidOperationException($"Не удалось запустить Java для установщика NeoForge: {ex.Message}", ex);
        }

        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        using (ct.Register(() =>
        {
            try { if (!process.HasExited) process.Kill(true); } catch { }
        }))
        {
            await process.WaitForExitAsync(ct);
        }

        // Дожидаемся обработчиков вывода, чтобы хвост лога был полным.
        process.WaitForExit();

        if (process.ExitCode != 0)
        {
            string last;
            lock (sync) last = string.Join("\n", tail);
            throw new InvalidOperationException(
                $"Установщик NeoForge завершился с кодом {process.ExitCode}." +
                (last.Length > 0 ? "\n" + last : ""));
        }
    }

    private static int BuildNumber(string version, string prefix)
    {
        var rest = version.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            ? version[prefix.Length..]
            : version;
        int length = 0;
        while (length < rest.Length && char.IsDigit(rest[length])) length++;
        return length > 0 && int.TryParse(rest[..length], out var number) ? number : -1;
    }

    private static bool IsDigits(string? value)
    {
        if (string.IsNullOrEmpty(value)) return false;
        foreach (var ch in value)
            if (ch < '0' || ch > '9') return false;
        return true;
    }
}
