using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace NingLauncher.Services;

/// <summary>
/// Телеметрия клиента для админ-статистики: первый запуск (сколько скачало),
/// запуски лаунчера, время в игре и отчёты об ошибках с ником и местом сбоя.
/// Всё необязательное: если сервер не отвечает или эндпоинт не реализован,
/// события копятся в очереди и клиент работает как обычно.
/// </summary>
public static class Telemetry
{
    private const int MaxQueue = 80;

    private static ApiClient? _api;
    private static Func<(string Nick, string Uuid)> _identity = () => ("", "");
    private static string _clientId = "";
    private static bool _enabled = true;
    private static bool _endpointsMissing;

    private static readonly object Sync = new();
    private static readonly HashSet<string> RecentErrors = new();
    private static DateTime _recentErrorsAt = DateTime.UtcNow;

    public static string Version { get; private set; } = "0.0.0";

    private static string QueuePath => Path.Combine(Paths.AppDir, "telemetry-queue.jsonl");

    public static void Configure(ApiClient api, Func<(string Nick, string Uuid)> identity, string clientId,
        bool enabled, string version)
    {
        _api = api;
        _identity = identity;
        _clientId = string.IsNullOrWhiteSpace(clientId) ? "unknown" : clientId;
        _enabled = enabled;
        Version = version;

        if (enabled) Log.ErrorReported += OnErrorReported;
    }

    /// <summary>Пользователь может выключить отправку отчётов в настройках.</summary>
    public static void SetEnabled(bool enabled)
    {
        if (_enabled == enabled) return;

        _enabled = enabled;

        if (enabled) Log.ErrorReported += OnErrorReported;
        else Log.ErrorReported -= OnErrorReported;
    }

    /// <summary>Первый запуск на этой машине: админ видит, сколько игроков реально скачало лаунчер.</summary>
    public static async Task<bool> ReportLauncherStartAsync(bool firstRun)
    {
        return await SendAsync("telemetry/launcher", new
        {
            clientId = _clientId,
            version = Version,
            firstRun,
            os = OsName(),
            at = DateTime.UtcNow.ToString("O"),
            nick, uuid,
        });
    }

    public static async Task<bool> ReportGameSessionAsync(string instance, string mcVersion, DateTime startedAt,
        TimeSpan duration, bool ok)
    {
        return await SendAsync("telemetry/game", new
        {
            clientId = _clientId,
            version = Version,
            instance,
            mcVersion,
            seconds = (int)Math.Max(0, duration.TotalSeconds),
            startedAt = startedAt.ToUniversalTime().ToString("O"),
            ok,
            os = OsName(),
            nick, uuid,
        });
    }

    public static async Task<bool> ReportErrorAsync(string where, Exception? ex, string? details = null)
    {
        string message = ex?.Message ?? details ?? "неизвестная ошибка";
        string type = ex?.GetType().Name ?? "Error";
        string stack = Truncate(ex?.ToString() ?? details ?? "", 4000);

        // Одинаковые ошибки не спамим: один отчёт в 10 минут.
        string key = where + "|" + type + "|" + message;

        lock (Sync)
        {
            if (_recentErrorsAt.AddMinutes(10) < DateTime.UtcNow)
            {
                RecentErrors.Clear();
                _recentErrorsAt = DateTime.UtcNow;
            }

            if (!RecentErrors.Add(key)) return false;
        }

        return await SendAsync("telemetry/error", new
        {
            clientId = _clientId,
            version = Version,
            where,
            type,
            message = Truncate(message, 500),
            stack,
            details = details == null ? null : Truncate(details, 1000),
            os = OsName(),
            machine = Environment.MachineName,
            at = DateTime.UtcNow.ToString("O"),
            nick, uuid,
        });
    }

    private static string nick => _identity().Nick;
    private static string uuid => _identity().Uuid;

    private static void OnErrorReported(Exception ex, string where)
    {
        // Из лога ошибка пришла уже с контекстом — отправляем в фоне, не мешая интерфейсу.
        _ = Task.Run(async () =>
        {
            try
            {
                if (!_enabled) return;
                await ReportErrorAsync(where, ex);
            }
            catch { }
        });
    }

    private static async Task<bool> SendAsync(string path, object body)
    {
        if (!_enabled || _endpointsMissing || _api == null) return false;

        try
        {
            await _api.PostAsync(path, body);

            // Отправка прошла — пробуем доотправить накопленное.
            _ = FlushQueueAsync();
            return true;
        }
        catch (ApiException ex) when (ex.StatusCode is 404 or 405 or 501)
        {
            // Сервер ещё не знает про телеметрию: молчим и больше не дёргаем.
            _endpointsMissing = true;
            Log.Info($"[Telemetry] {path}: эндпоинт не реализован ({ex.StatusCode}), отправка отключена до перезапуска");
            return false;
        }
        catch (Exception ex)
        {
            Log.Info($"[Telemetry] {path}: {ex.Message}");
            Enqueue(path, body);
            return false;
        }
    }

    private static void Enqueue(string path, object body)
    {
        try
        {
            lock (Sync)
            {
                Directory.CreateDirectory(Paths.AppDir);

                var lines = File.Exists(QueuePath)
                    ? File.ReadAllLines(QueuePath).Where(l => !string.IsNullOrWhiteSpace(l)).ToList()
                    : new List<string>();

                lines.Add(JsonSerializer.Serialize(new { path, body }));

                if (lines.Count > MaxQueue) lines = lines.Skip(lines.Count - MaxQueue).ToList();

                File.WriteAllLines(QueuePath, lines);
            }
        }
        catch (Exception ex)
        {
            Log.Info("[Telemetry] Очередь: " + ex.Message);
        }
    }

    /// <summary>Отправляет накопленные события после восстановления связи.</summary>
    private static async Task FlushQueueAsync()
    {
        try
        {
            List<string> pending;

            lock (Sync)
            {
                if (!File.Exists(QueuePath)) return;
                pending = File.ReadAllLines(QueuePath).Where(l => !string.IsNullOrWhiteSpace(l)).Take(20).ToList();
            }

            if (pending.Count == 0) return;

            var sent = new List<string>();

            foreach (var line in pending)
            {
                try
                {
                    using var doc = JsonDocument.Parse(line);
                    string path = doc.RootElement.GetProperty("path").GetString() ?? "";
                    var body = doc.RootElement.GetProperty("body");
                    if (path.Length == 0 || _api == null) continue;

                    await _api.PostAsync(path, JsonSerializer.Deserialize<object>(body.GetRawText()));
                    sent.Add(line);
                }
                catch (ApiException ex) when (ex.StatusCode is 404 or 405 or 501)
                {
                    _endpointsMissing = true;
                    break;
                }
                catch { break; }
            }

            if (sent.Count == 0) return;

            lock (Sync)
            {
                var rest = File.Exists(QueuePath)
                    ? File.ReadAllLines(QueuePath).Where(l => !sent.Contains(l)).ToList()
                    : new List<string>();

                if (rest.Count == 0) File.Delete(QueuePath);
                else File.WriteAllLines(QueuePath, rest);
            }
        }
        catch { }
    }

    private static string OsName()
    {
        try
        {
            return $"Windows {Environment.OSVersion.Version} ({RuntimeInformation.OSArchitecture})";
        }
        catch
        {
            return "Windows";
        }
    }

    private static string Truncate(string text, int max) =>
        string.IsNullOrEmpty(text) ? "" : text.Length <= max ? text : text[..max] + "…";
}
