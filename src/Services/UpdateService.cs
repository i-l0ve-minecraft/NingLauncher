using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Diagnostics;

namespace NingLauncher.Services;

/// <summary>Что сервер рассказал про новую версию (updates/version.json).</summary>
public class UpdateInfo
{
    public string Version { get; set; } = "";

    /// <summary>Прямая ссылка на архив. Можно относительную — тогда считается от /updates/.</summary>
    public string Url { get; set; } = "";

    /// <summary>Запасные ссылки (зеркала) — пробуются по очереди, если основная не отвечает.</summary>
    public List<string> Mirrors { get; set; } = new();

    public string Notes { get; set; } = "";
    public bool Mandatory { get; set; }

    /// <summary>SHA-256 архива (hex). Если указан — файл проверяется перед распаковкой.</summary>
    public string Sha256 { get; set; } = "";

    /// <summary>Размер архива в байтах: проверяем, что скачали целиком.</summary>
    public long Size { get; set; }

    /// <summary>Версия, ниже которой обновление обязательно (старые клиенты не пускаем).</summary>
    public string MinVersion { get; set; } = "";
}

public sealed class UpdateProgress
{
    public string Message { get; init; } = "";
    public double Fraction { get; init; }
}

public sealed class UpdateResult
{
    public bool Ok { get; init; }
    public string? Error { get; init; }
    public string? PreparedDir { get; init; }
    public bool Restarting { get; init; }

    /// <summary>Версия, на которую обновляемся (для маркера и уведомлений).</summary>
    public string Version { get; init; } = "";

    public static UpdateResult Fail(string error) => new() { Ok = false, Error = error };
}

/// <summary>
/// Автообновление лаунчера: version.json с сайта → архив → проверка sha256/размера →
/// распаковка → скрипт, который дождётся закрытия окна, заменит файлы и запустит новую версию.
/// </summary>
public static class UpdateService
{
    private const long MaxArchiveBytes = 300L * 1024 * 1024;
    private const string ManifestName = "version.json";
    private const string ExeName = "NingLauncher.exe";

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(10) };

    /// <summary>Адреса манифеста: основной и запасные (если сервер переедет).</summary>
    private static IEnumerable<string> ManifestUrls()
    {
        // Отладка/тесты: свой манифест вместо сайта.
        var custom = Environment.GetEnvironmentVariable("NINGLAUNCHER_UPDATE_MANIFEST");
        if (!string.IsNullOrWhiteSpace(custom))
        {
            yield return custom;
            yield break;
        }

        yield return ApiClient.UpdatesUrl + ManifestName;
        yield return ApiClient.UpdatesUrl + "stable.json";
    }

    public static async Task<UpdateInfo?> CheckAsync()
    {
        foreach (var url in ManifestUrls())
        {
            var info = await CheckAsync(url);
            if (info != null) return info;
        }

        return null;
    }

    public static async Task<UpdateInfo?> CheckAsync(string manifestUrl)
    {
        try
        {
            string json;

            // Отладка: манифест можно взять прямо из файла (самотест обновления).
            if (Environment.GetEnvironmentVariable("NINGLAUNCHER_UPDATE_ALLOW_LOCAL") == "1" && File.Exists(manifestUrl))
                json = await File.ReadAllTextAsync(manifestUrl);
            else
                json = await Http.GetStringAsync(manifestUrl);

            var info = JsonSerializer.Deserialize<UpdateInfo>(json,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

            if (info == null || string.IsNullOrWhiteSpace(info.Version))
            {
                Log.Info($"[Update] Манифест без версии: {manifestUrl}");
                return null;
            }

            // Относительные ссылки решаем от папки манифеста, а не всегда от сайта.
            if (!string.IsNullOrWhiteSpace(info.Url) && !Uri.TryCreate(info.Url.Trim(), UriKind.Absolute, out _))
                info.Url = CombineManifest(manifestUrl, info.Url);

            if (info.Mirrors.Count > 0)
            {
                info.Mirrors = info.Mirrors
                    .Select(m => Uri.TryCreate(m.Trim(), UriKind.Absolute, out _) ? m : CombineManifest(manifestUrl, m))
                    .ToList();
            }

            return info;
        }
        catch (Exception ex)
        {
            Log.Info($"[Update] Манифест недоступен ({manifestUrl}): {ex.Message}");
            return null;
        }
    }

    /// <summary>Склеивает относительную ссылку с папкой манифеста.</summary>
    private static string CombineManifest(string manifestUrl, string relative)
    {
        try
        {
            if (Uri.TryCreate(manifestUrl, UriKind.Absolute, out var baseUri))
            {
                var dir = new Uri(baseUri, ".");
                return new Uri(dir, relative.TrimStart('/')).ToString();
            }
        }
        catch (Exception ex)
        {
            Log.Info($"[Update] Относительная ссылка {relative}: {ex.Message}");
        }

        // Локальный путь манифеста (отладка).
        var folder = Path.GetDirectoryName(manifestUrl);
        return string.IsNullOrEmpty(folder) ? relative : Path.Combine(folder, relative);
    }

    /// <summary>Сравнивает версии, не падая на «3.1» или мусоре в version.json.</summary>
    public static bool IsNewer(string? remote, Version current)
    {
        if (string.IsNullOrWhiteSpace(remote)) return false;
        if (!Version.TryParse(remote.Trim(), out var parsed)) return false;
        return parsed > current;
    }

    /// <summary>Обязательно ли обновление: mandatory или текущая версия ниже minVersion.</summary>
    public static bool IsRequired(UpdateInfo info, Version current) =>
        info.Mandatory ||
        (Version.TryParse(info.MinVersion, out var min) && current < min);

    // --- Маркер незавершённого обновления ---

    private static string MarkerPath => Path.Combine(AppContext.BaseDirectory, "update-in-progress.json");

    private static void WriteMarker(string appDir, string version)
    {
        try
        {
            File.WriteAllText(Path.Combine(appDir, "update-in-progress.json"),
                JsonSerializer.Serialize(new { version, started = DateTime.UtcNow.ToString("O") }));
        }
        catch (Exception ex)
        {
            Log.Info("[Update] Не удалось записать маркер: " + ex.Message);
        }
    }

    /// <summary>
    /// Что делать при старте после попытки обновления:
    /// обновились (маркер убираем), идёт замена (не мешаем), или попытка провалилась (можно пробовать снова).
    /// </summary>
    public static (bool Skip, bool Updated, string Version) CheckMarker(Version current)
    {
        try
        {
            if (!File.Exists(MarkerPath)) return (false, false, "");

            using var doc = JsonDocument.Parse(File.ReadAllText(MarkerPath));
            var root = doc.RootElement;

            string version = root.TryGetProperty("version", out var v) ? v.GetString() ?? "" : "";
            DateTime started = root.TryGetProperty("started", out var s) &&
                               DateTime.TryParse(s.GetString(), null,
                                   System.Globalization.DateTimeStyles.RoundtripKind, out var parsed)
                ? parsed.ToUniversalTime()
                : DateTime.UtcNow.AddHours(-1);

            if (Version.TryParse(version, out var target) && current >= target)
            {
                File.Delete(MarkerPath);
                Log.Info($"[Update] Обновление до {version} применено");
                return (false, true, version);
            }

            if ((DateTime.UtcNow - started).TotalMinutes < 3)
            {
                Log.Info("[Update] Замена файлов ещё идёт — проверку пропускаю");
                return (true, false, version);
            }

            // Прошло больше 3 минут и версия не изменилась: копирование не удалось.
            File.Delete(MarkerPath);
            Log.Info($"[Update] Прошлая попытка обновления до {version} не удалась — можно повторить");
            return (false, false, version);
        }
        catch (Exception ex)
        {
            Log.Info("[Update] Маркер: " + ex.Message);
            try { File.Delete(MarkerPath); } catch { }
            return (false, false, "");
        }
    }

    /// <summary>Скачивает, проверяет и готовит замену. Возвращает папку с новой версией.</summary>
    public static async Task<UpdateResult> PrepareAsync(UpdateInfo info, IProgress<UpdateProgress>? progress)
    {
        // Свой подкаталог на каждую попытку: скрипт предыдущего обновления не должен
        // лишиться файлов, если новый запуск начнётся раньше.
        string workDir = Path.Combine(TempDir, "run-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff"));
        CleanupOldRuns();

        string? url = await DownloadToTempAsync(info, workDir, progress);
        if (url == null) return UpdateResult.Fail("Не удалось скачать архив обновления");

        string zipPath = Path.Combine(workDir, "update.zip");
        try
        {
            // Размер: сервер мог прислать обрезанный файл.
            if (info.Size > 0 && new FileInfo(zipPath).Length != info.Size)
                return UpdateResult.Fail($"Размер архива не совпал: {new FileInfo(zipPath).Length} вместо {info.Size}");

            if (!string.IsNullOrWhiteSpace(info.Sha256))
            {
                progress?.Report(new UpdateProgress { Message = "Проверка контрольной суммы…", Fraction = 1 });
                string actual = await Sha256Async(zipPath);

                if (!string.Equals(actual, info.Sha256.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    Log.Info($"[Update] Не совпал SHA-256: ожидался {info.Sha256}, получен {actual}");
                    return UpdateResult.Fail("Контрольная сумма архива не совпала");
                }
            }

            progress?.Report(new UpdateProgress { Message = "Распаковка…", Fraction = 1 });

            string extractDir = Path.Combine(workDir, "extracted");
            if (Directory.Exists(extractDir)) Directory.Delete(extractDir, true);
            ZipFile.ExtractToDirectory(zipPath, extractDir);

            // Страховка: не затираем папку программы случайным архивом.
            if (!File.Exists(Path.Combine(extractDir, ExeName)))
            {
                Log.Info("[Update] В архиве нет NingLauncher.exe — обновление отменено");
                return UpdateResult.Fail("В архиве обновления нет NingLauncher.exe");
            }

            return new UpdateResult { Ok = true, PreparedDir = extractDir, Version = info.Version };
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            return UpdateResult.Fail(ex.Message);
        }
    }

    /// <summary>Запускает скрипт замены. Приложение должно сразу закрыться.</summary>
    public static UpdateResult Apply(UpdateResult prepared)
    {
        if (!prepared.Ok || prepared.PreparedDir == null) return prepared;

        try
        {
            string appDir = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
            string workDir = Path.GetDirectoryName(prepared.PreparedDir) ?? TempDir;
            string scriptPath = Path.Combine(workDir, "apply-update.ps1");

            File.WriteAllText(scriptPath, BuildScript(prepared.PreparedDir, appDir));

            WriteMarker(appDir, prepared.Version);

            // PowerShell лучше cmd переживает кавычки и кодировки; 5.1 есть в любой Windows.
            // Весь вывод (включая ошибки) складываем рядом — иначе сбой скрипта не видно.
            string outputLog = Path.Combine(workDir, "script-output.log");

            Process.Start(new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden " +
                            $"-Command \"& '{scriptPath}' *> '{outputLog}'\"",
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden,
                UseShellExecute = false,
                WorkingDirectory = workDir,
            });

            Log.Info($"[Update] Запущен скрипт замены: {scriptPath} → {appDir}");
            return new UpdateResult { Ok = true, Restarting = true, PreparedDir = prepared.PreparedDir };
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            return UpdateResult.Fail(ex.Message);
        }
    }

    /// <summary>Полный цикл: скачать, проверить, распаковать и подменить файлы.</summary>
    public static async Task<UpdateResult> DownloadAndApplyAsync(UpdateInfo info, IProgress<UpdateProgress>? progress)
    {
        var prepared = await PrepareAsync(info, progress);
        return prepared.Ok ? Apply(prepared) : prepared;
    }

    /// <summary>Удаляет папки прошлых попыток старше двух часов, чтобы %TEMP% не рос.</summary>
    private static void CleanupOldRuns()
    {
        try
        {
            if (!Directory.Exists(TempDir)) return;

            foreach (var dir in Directory.GetDirectories(TempDir, "run-*"))
            {
                if (DateTime.UtcNow - Directory.GetLastWriteTimeUtc(dir) < TimeSpan.FromHours(2)) continue;
                try { Directory.Delete(dir, true); } catch { }
            }
        }
        catch { }
    }

    /// <summary>Каталог для скачивания и распаковки (NINGLAUNCHER_UPDATE_TEMP — для тестов).</summary>
    private static string TempDir
    {
        get
        {
            var custom = Environment.GetEnvironmentVariable("NINGLAUNCHER_UPDATE_TEMP");
            return string.IsNullOrWhiteSpace(custom)
                ? Path.Combine(Path.GetTempPath(), "NingLauncherUpdate")
                : custom;
        }
    }

    /// <summary>
    /// Скачивает архив: основная ссылка, затем зеркала. Возвращает null, если ни одна не сработала.
    /// Локальные пути/ file:// принимаются только в отладочном режиме (тесты).
    /// </summary>
    private static async Task<string?> DownloadToTempAsync(UpdateInfo info, string workDir, IProgress<UpdateProgress>? progress)
    {
        Directory.CreateDirectory(workDir);
        string zipPath = Path.Combine(workDir, "update.zip");

        foreach (var candidate in Candidates(info))
        {
            if (await TryDownloadAsync(candidate, zipPath, progress))
            {
                Log.Info($"[Update] Архив получен: {candidate}");
                return zipPath;
            }
        }

        return null;
    }

    private static IEnumerable<string> Candidates(UpdateInfo info)
    {
        if (!string.IsNullOrWhiteSpace(info.Url)) yield return ResolveUrl(info.Url);

        foreach (var mirror in info.Mirrors.Where(m => !string.IsNullOrWhiteSpace(m)))
            yield return ResolveUrl(mirror);

        // Ничего не указано — пробуем стандартное имя рядом с манифестом.
        if (string.IsNullOrWhiteSpace(info.Url) && info.Mirrors.Count == 0)
            yield return ApiClient.UpdatesUrl + $"NingLauncher-{info.Version}.zip";
    }

    private static string ResolveUrl(string url)
    {
        var trimmed = url.Trim();

        if (Uri.TryCreate(trimmed, UriKind.Absolute, out var absolute)) return absolute.ToString();

        // Относительная ссылка — от папки /updates/.
        return ApiClient.UpdatesUrl + trimmed.TrimStart('/');
    }

    private static async Task<bool> TryDownloadAsync(string url, string zipPath, IProgress<UpdateProgress>? progress)
    {
        try
        {
            // Отладка: локальный файл вместо HTTP (используется самотестом обновлений).
            if (Environment.GetEnvironmentVariable("NINGLAUNCHER_UPDATE_ALLOW_LOCAL") == "1" &&
                (url.StartsWith("file:", StringComparison.OrdinalIgnoreCase) || File.Exists(url)))
            {
                var local = url.StartsWith("file:", StringComparison.OrdinalIgnoreCase)
                    ? new Uri(url).LocalPath
                    : url;

                File.Copy(local, zipPath, true);
                progress?.Report(new UpdateProgress { Message = "Локальный архив скопирован", Fraction = 1 });
                return true;
            }

            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
                (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            {
                Log.Info($"[Update] Некорректная ссылка: {url}");
                return false;
            }

            using var response = await Http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead);
            response.EnsureSuccessStatusCode();

            long total = response.Content.Headers.ContentLength ?? -1;
            if (total > MaxArchiveBytes)
            {
                Log.Info($"[Update] Архив слишком большой: {total} байт");
                return false;
            }

            await using (var content = await response.Content.ReadAsStreamAsync())
            await using (var file = new FileStream(zipPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true))
            {
                var buffer = new byte[81920];
                long read = 0;
                int n;

                while ((n = await content.ReadAsync(buffer)) > 0)
                {
                    await file.WriteAsync(buffer.AsMemory(0, n));
                    read += n;

                    if (read > MaxArchiveBytes) return false;

                    if (total > 0)
                    {
                        progress?.Report(new UpdateProgress
                        {
                            Message = "Скачивание обновления…",
                            Fraction = (double)read / total,
                        });
                    }
                }
            }

            return new FileInfo(zipPath).Length > 0;
        }
        catch (Exception ex)
        {
            Log.Info($"[Update] Не удалось скачать {url}: {ex.Message}");
            return false;
        }
    }

    private static async Task<string> Sha256Async(string path)
    {
        await using var stream = File.OpenRead(path);
        return Convert.ToHexString(await SHA256.HashDataAsync(stream));
    }

    /// <summary>
    /// PowerShell-скрипт замены: ждёт, пока закроются все копии лаунчера, откладывает текущую
    /// версию в app.prev, копирует новую (robocopy), запускает её и чистит временные файлы.
    /// Лог: update.log рядом со скачанным архивом.
    /// </summary>
    private static string BuildScript(string sourceDir, string appDir)
    {
        string backupDir = appDir + ".prev";

        // Лог кладём рядом с распакованным архивом: %TEMP% бывает недоступен на запись.
        string logPath = Path.Combine(Path.GetDirectoryName(sourceDir) ?? Path.GetTempPath(), "update.log");

        static string Q(string value) => "'" + value.Replace("'", "''") + "'";

        return $@"
$ErrorActionPreference = 'Continue'
$src = {Q(sourceDir)}
$dst = {Q(appDir)}
$bak = {Q(backupDir)}
$log = {Q(logPath)}

function Write-Log([string]$text) {{
    try {{ Add-Content -LiteralPath $log -Value ('[' + (Get-Date).ToString('yyyy-MM-dd HH:mm:ss') + '] ' + $text) -Encoding UTF8 }} catch {{ }}
}}

Write-Log ""update start, old app: $bak""

# Ждём закрытия всех копий лаунчера: иначе exe занят и копирование упадёт.
$deadline = (Get-Date).AddSeconds(120)
while ((Get-Date) -lt $deadline) {{
    $busy = Get-Process -Name 'NingLauncher' -ErrorAction SilentlyContinue
    if (-not $busy) {{ break }}
    Start-Sleep -Seconds 1
}}
Write-Log 'launcher closed'

if (Test-Path -LiteralPath $bak) {{ Remove-Item -LiteralPath $bak -Recurse -Force -ErrorAction SilentlyContinue }}
if (Test-Path -LiteralPath $dst) {{ Copy-Item -LiteralPath $dst -Destination $bak -Recurse -Force -ErrorAction SilentlyContinue }}

robocopy $src $dst /E /R:10 /W:2 /NFL /NDL /NJH /NJS /NP | Out-String | ForEach-Object {{ Write-Log $_.Trim() }}

if ($LASTEXITCODE -ge 8) {{
    Write-Log 'copy failed, restoring backup'
    if (Test-Path -LiteralPath $bak) {{ robocopy $bak $dst /E /R:3 /W:1 /NFL /NDL /NJH /NJS /NP | Out-Null }}
}} else {{
    Write-Log 'copy ok'
}}

$exe = Join-Path $dst 'NingLauncher.exe'
if (Test-Path -LiteralPath $exe) {{
    Start-Process -FilePath $exe -WorkingDirectory $dst
    Write-Log 'new version started'
}} else {{
    Write-Log 'ERROR: no NingLauncher.exe after copy'
}}

Start-Sleep -Seconds 3
Remove-Item -LiteralPath $src -Recurse -Force -ErrorAction SilentlyContinue
Remove-Item -LiteralPath $PSCommandPath -Force -ErrorAction SilentlyContinue
";
    }
}
