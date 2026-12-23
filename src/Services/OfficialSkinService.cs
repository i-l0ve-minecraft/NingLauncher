using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using CmlLib.Core.Auth;

namespace NingLauncher.Services;

public sealed record OfficialSkin(byte[] Png, bool Slim);

/// <summary>
/// Провайдер скинов. Сейчас реализован официальный (api.minecraftservices.com),
/// позже сюда добавляется NSkins — загрузка скинов на сайт NingMine вместо Microsoft.
/// </summary>
public interface ISkinProvider
{
    string Id { get; }
    string Title { get; }
    bool CanApply(Account account);
    Task<OfficialSkin?> GetCurrentAsync(Account account, CancellationToken ct = default);
    Task ApplyAsync(Account account, byte[] png, bool slim, CancellationToken ct = default);
}

/// <summary>Официальные скины Microsoft/Mojang.</summary>
public sealed class OfficialSkinProvider : ISkinProvider
{
    private const string ProfileUrl = "https://api.minecraftservices.com/minecraft/profile";
    private const string SkinsUrl = "https://api.minecraftservices.com/minecraft/profile/skins";

    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("NingLauncher/3.0");
        return client;
    }

    public string Id => "mojang";
    public string Title => "Microsoft / Mojang";

    public bool CanApply(Account account) => account.Type == "microsoft";

    /// <summary>Тихое обновление сессии Microsoft. Если не вышло — просим войти заново.</summary>
    public static async Task<MSession> RequireSessionAsync(CancellationToken ct = default)
    {
        try
        {
            return await GameService.MicrosoftLoginAsync(interactive: false);
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            throw new InvalidOperationException(
                "Не удалось обновить сессию Microsoft. Войдите в аккаунт Microsoft заново на вкладке «Аккаунт».");
        }
    }

    public async Task<OfficialSkin?> GetCurrentAsync(Account account, CancellationToken ct = default)
    {
        if (!CanApply(account)) return null;

        var session = await RequireSessionAsync(ct);

        using var request = new HttpRequestMessage(HttpMethod.Get, ProfileUrl);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", session.AccessToken);

        using var response = await Http.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode) return null;

        var json = await response.Content.ReadAsStringAsync(ct);
        using var doc = JsonDocument.Parse(json);

        if (!doc.RootElement.TryGetProperty("skins", out var skins) || skins.GetArrayLength() == 0)
            return null;

        var skin = skins[0];
        if (!skin.TryGetProperty("url", out var urlProp)) return null;

        var url = urlProp.GetString();
        if (string.IsNullOrEmpty(url)) return null;

        bool slim = skin.TryGetProperty("variant", out var variant) &&
                    string.Equals(variant.GetString(), "slim", StringComparison.OrdinalIgnoreCase);

        var png = await Http.GetByteArrayAsync(url, ct);
        return new OfficialSkin(png, slim);
    }

    public async Task ApplyAsync(Account account, byte[] png, bool slim, CancellationToken ct = default)
    {
        if (!CanApply(account))
            throw new InvalidOperationException("Скин можно применить только к аккаунту Microsoft.");

        var session = await RequireSessionAsync(ct);

        var payload = JsonSerializer.Serialize(new
        {
            variant = slim ? "slim" : "classic",
            url = "data:image/png;base64," + Convert.ToBase64String(png),
        });

        using var request = new HttpRequestMessage(HttpMethod.Put, SkinsUrl)
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json"),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", session.AccessToken);

        using var response = await Http.SendAsync(request, ct);
        var text = await response.Content.ReadAsStringAsync(ct);

        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException(
                $"Microsoft отклонил скин ({(int)response.StatusCode}). {ExtractError(text)}");

        Log.Info($"[Skin] Скин применён к аккаунту {account.Name} ({(slim ? "slim" : "classic")})");
    }

    private static string ExtractError(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("errorMessage", out var message))
                return message.GetString() ?? "";
        }
        catch { }

        return body.Length > 200 ? body[..200] : body;
    }
}

/// <summary>
/// Заготовка под собственный мод NSkins: скины будут храниться на сайте NingMine,
/// а не в Microsoft. Пока не реализовано — кнопка применения будет недоступна.
/// </summary>
public sealed class SiteSkinProvider : ISkinProvider
{
    public string Id => "site";
    public string Title => "NingSite (NSkins)";

    public bool CanApply(Account account) => false;

    public Task<OfficialSkin?> GetCurrentAsync(Account account, CancellationToken ct = default) =>
        Task.FromResult<OfficialSkin?>(null);

    public Task ApplyAsync(Account account, byte[] png, bool slim, CancellationToken ct = default) =>
        throw new NotSupportedException("NSkins ещё не реализован. Пока используйте скины Microsoft.");
}
