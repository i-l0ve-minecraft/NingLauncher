using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace NingLauncher.Services;

public sealed class ApiException : Exception
{
    public int StatusCode { get; }
    public string? ErrorCode { get; }

    public ApiException(int status, string? code, string message) : base(message)
    {
        StatusCode = status;
        ErrorCode = code;
    }
}

public sealed class ApiClient
{
    /// <summary>
    /// Базовый адрес API. NINGLAUNCHER_API_BASE подменяет его для отладки/тестов
    /// (например, локальный мок-сервер авторизации).
    /// </summary>
    public static string BaseUrl =>
        Environment.GetEnvironmentVariable("NINGLAUNCHER_API_BASE") is { Length: > 0 } custom
            ? custom.EndsWith('/') ? custom : custom + "/"
            : "http://d2.linterna.cloud:4148/api/v1/";
    public const string WsUrl = "ws://d2.linterna.cloud:4148/ws";
    public const string MediaBaseUrl = "http://d2.linterna.cloud:4148/media/";
    public const string UpdatesUrl = "http://d2.linterna.cloud:4148/updates/";

    private readonly HttpClient _http;
    private string? _token;

    /// <summary>Вызывается, когда запрос с токеном получил 401 (сессия истекла).</summary>
    public event Action? Unauthorized;

    /// <summary>
    /// Пробует молча продлить сессию (пароль сохранён). Если вернёт true, запрос повторяется
    /// автоматически — игроку не нужно выходить и вводить пароль заново.
    /// </summary>
    public Func<Task<bool>>? ReauthorizeAsync { get; set; }

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    public ApiClient()
    {
        _http = new HttpClient
        {
            BaseAddress = new Uri(BaseUrl),
            Timeout = TimeSpan.FromSeconds(30),
        };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("NingLauncher/3.0");
    }

    public void SetToken(string? token) => _token = string.IsNullOrWhiteSpace(token) ? null : token;
    public void ClearToken() => _token = null;
    public bool HasToken => _token != null;
    public string? Token => _token;

    public Task<T> GetAsync<T>(string path, CancellationToken ct = default) =>
        WithReauthAsync(async () =>
        {
            using var req = Build(HttpMethod.Get, path, null);
            return await SendAsync<T>(req, ct);
        });

    /// <summary>Сырой текст ответа (например, каталог модов, который парсится вручную).</summary>
    public Task<string> GetRawAsync(string path, CancellationToken ct = default) =>
        WithReauthAsync(async () =>
        {
            using var req = Build(HttpMethod.Get, path, null);
            using var resp = await _http.SendAsync(req, ct);
            var text = await resp.Content.ReadAsStringAsync(ct);

            Log.Info($"[HTTP] Response {(int)resp.StatusCode}: {Redact(text)}");

            if (!resp.IsSuccessStatusCode)
            {
                if (resp.StatusCode == HttpStatusCode.Unauthorized && req.Headers.Authorization != null)
                    RaiseUnauthorized();
                throw new ApiException((int)resp.StatusCode, null, $"HTTP {(int)resp.StatusCode}");
            }

            return text;
        });

    public Task<T> PostAsync<T>(string path, object? body, CancellationToken ct = default) =>
        WithReauthAsync(async () =>
        {
            using var req = Build(HttpMethod.Post, path, body);
            return await SendAsync<T>(req, ct);
        });

    public Task PostAsync(string path, object? body, CancellationToken ct = default) =>
        WithReauthAsync<object?>(async () =>
        {
            using var req = Build(HttpMethod.Post, path, body);
            return await SendAsync<object?>(req, ct, allowEmpty: true);
        });

    public Task DeleteAsync(string path, CancellationToken ct = default) =>
        WithReauthAsync<object?>(async () =>
        {
            using var req = Build(HttpMethod.Delete, path, null);
            return await SendAsync<object?>(req, ct, allowEmpty: true);
        });

    public Task PutAsync(string path, object? body, CancellationToken ct = default) =>
        WithReauthAsync<object?>(async () =>
        {
            using var req = Build(HttpMethod.Put, path, body);
            return await SendAsync<object?>(req, ct, allowEmpty: true);
        });

    /// <summary>
    /// Выполняет запрос; на 401 один раз пробует продлить сессию и повторяет.
    /// Так «сессия истекла» не выкидывает игрока из аккаунта.
    /// </summary>
    private async Task<T> WithReauthAsync<T>(Func<Task<T>> action)
    {
        try
        {
            return await action();
        }
        catch (ApiException ex) when (ex.StatusCode == 401 && _token != null && ReauthorizeAsync != null)
        {
            Log.Info("[HTTP] 401 — пробую продлить сессию автоматически");

            if (!await ReauthorizeAsync())
            {
                Unauthorized?.Invoke();
                throw;
            }

            return await action();
        }
    }

    /// <summary>Сообщает об истёкшей сессии (только если продлить не удалось).</summary>
    private void RaiseUnauthorized()
    {
        if (ReauthorizeAsync == null) Unauthorized?.Invoke();
    }

    private HttpRequestMessage Build(HttpMethod method, string path, object? body)
    {
        var req = new HttpRequestMessage(method, path);
        if (_token != null)
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
        if (body != null)
        {
            var json = JsonSerializer.Serialize(body, JsonOpts);
            req.Content = new StringContent(json, Encoding.UTF8, "application/json");
        }
        return req;
    }

    private async Task<T> SendAsync<T>(HttpRequestMessage req, CancellationToken ct, bool allowEmpty = false)
    {
        bool authenticated = req.Headers.Authorization != null;
        Log.Info($"[HTTP] {req.Method} {req.RequestUri}");

        try
        {
            using var resp = await _http.SendAsync(req, ct);
            var text = await resp.Content.ReadAsStringAsync(ct);
            Log.Info($"[HTTP] Response {(int)resp.StatusCode}: {Redact(text)}");

            if (!resp.IsSuccessStatusCode)
            {
                string? code = null;
                string? message = null;
                try
                {
                    using var doc = JsonDocument.Parse(text);
                    if (doc.RootElement.TryGetProperty("error", out var e)) code = e.GetString();
                    if (doc.RootElement.TryGetProperty("message", out var m)) message = m.GetString();
                }
                catch { }

                // 401 на запросе без токена (например, неверный пароль при входе) — это не истёкшая сессия.
                // Если настроено авто-продление, событие поднимает WithReauthAsync после неудачи.
                if (resp.StatusCode == HttpStatusCode.Unauthorized && authenticated)
                    RaiseUnauthorized();

                throw new ApiException((int)resp.StatusCode, code, message ?? $"HTTP {(int)resp.StatusCode}");
            }

            if (string.IsNullOrWhiteSpace(text))
            {
                if (allowEmpty) return default!;
                throw new ApiException(200, "empty_response", "Сервер вернул пустой ответ");
            }

            return JsonSerializer.Deserialize<T>(text, JsonOpts)!;
        }
        catch (Exception ex) when (ex is not ApiException)
        {
            Log.Error(ex);
            throw;
        }
    }

    // --- Маскирование чувствительных данных в логе ---

    private static readonly Regex SensitiveJson = new(
        "\"(token|accessToken|refreshToken|password|apiToken|secret)\"\\s*:\\s*\"[^\"]*\"",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex BearerToken = new(
        "(Bearer\\s+)[A-Za-z0-9._\\-]+",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>Не даём токенам и паролям попадать в error.log; длинные ответы обрезаем.</summary>
    internal static string Redact(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var result = SensitiveJson.Replace(text, m => $"\"{m.Groups[1].Value}\":\"***\"");
        result = BearerToken.Replace(result, "$1***");
        return result.Length <= 1000 ? result : result.Substring(0, 1000) + "…";
    }

    public static string MediaUrl(string? filename) =>
        string.IsNullOrEmpty(filename) ? "" : MediaBaseUrl + filename.TrimStart('/');
}
