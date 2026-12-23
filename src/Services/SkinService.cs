using System.Text;
using System.Text.Json;

namespace NingLauncher.Services;

/// <summary>Скин игрока: PNG-развёртка (64x64 или 64x32) + признак slim-модели (3px руки) + плащ.</summary>
public sealed record SkinTexture(byte[] Png, bool Slim, byte[]? CapePng);

/// <summary>
/// Загружает скин с официальных серверов Minecraft:
/// ник -> UUID (api.mojang.com) -> профиль (sessionserver.mojang.com) ->
/// подписанный URL текстуры (textures.minecraft.net) -> PNG-развёртка.
/// Для ников без лицензии — резервный вариант с mc-heads.net.
/// </summary>
public static class SkinService
{
    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("NingLauncher/3.0");
        return c;
    }

    public static async Task<SkinTexture?> GetSkinAsync(string? uuid, string nick, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(nick)) return null;

        string? realId = null;
        string? normalized = NormalizeUuid(uuid);
        if (normalized != null && !IsOfflineUuid(normalized, nick))
            realId = normalized;

        // Официальные варианты проверяем параллельно: по сохранённому UUID и по нику.
        var official = new List<Task<SkinTexture?>>();
        if (realId != null) official.Add(FetchOfficialAsync(realId, ct));
        official.Add(FetchOfficialByNickAsync(nick, ct));

        while (official.Count > 0)
        {
            var done = await Task.WhenAny(official);
            official.Remove(done);
            var result = await done;
            if (result != null) return result;
        }

        // Неофициальный ник (или Mojang недоступен) — сырой скин с mc-heads.
        var fallback = await DownloadAsync($"https://mc-heads.net/skin/{Uri.EscapeDataString(nick)}", ct);
        return fallback == null ? null : new SkinTexture(fallback, false, null);
    }

    private static async Task<SkinTexture?> FetchOfficialByNickAsync(string nick, CancellationToken ct)
    {
        var id = await ResolveUuidByNickAsync(nick, ct);
        return id == null ? null : await FetchOfficialAsync(id, ct);
    }

    private static async Task<SkinTexture?> FetchOfficialAsync(string uuid, CancellationToken ct)
    {
        try
        {
            // sessionserver принимает UUID без дефисов.
            var id = uuid.Replace("-", "");
            var json = await Http.GetStringAsync(
                $"https://sessionserver.mojang.com/session/minecraft/profile/{id}", ct);
            if (string.IsNullOrWhiteSpace(json)) return null;

            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("properties", out var props)) return null;

            foreach (var prop in props.EnumerateArray())
            {
                if (!prop.TryGetProperty("name", out var nameProp) ||
                    !string.Equals(nameProp.GetString(), "textures", StringComparison.Ordinal))
                    continue;

                var b64 = prop.TryGetProperty("value", out var valueProp) ? valueProp.GetString() : null;
                if (string.IsNullOrEmpty(b64)) continue;

                var decoded = Convert.FromBase64String(b64);
                using var texturesDoc = JsonDocument.Parse(decoded);
                if (!texturesDoc.RootElement.TryGetProperty("textures", out var textures)) continue;
                if (!textures.TryGetProperty("SKIN", out var skin)) continue;

                var url = skin.TryGetProperty("url", out var urlProp) ? urlProp.GetString() : null;
                if (string.IsNullOrEmpty(url)) continue;

                bool slim = skin.TryGetProperty("metadata", out var meta) &&
                            meta.TryGetProperty("model", out var model) &&
                            string.Equals(model.GetString(), "slim", StringComparison.OrdinalIgnoreCase);

                var png = await DownloadAsync(ToHttps(url), ct);
                if (png == null) continue;

                // Плащ (если есть) — отдельная текстура 64x32.
                byte[]? capePng = null;
                if (textures.TryGetProperty("CAPE", out var cape) &&
                    cape.TryGetProperty("url", out var capeUrlProp))
                {
                    var capeUrl = capeUrlProp.GetString();
                    if (!string.IsNullOrEmpty(capeUrl))
                        capePng = await DownloadAsync(ToHttps(capeUrl), ct);
                }

                return new SkinTexture(png, slim, capePng);
            }
        }
        catch (Exception ex)
        {
            Log.Info($"[Skin] Официальный профиль {uuid} недоступен: {ex.Message}");
        }
        return null;
    }

    private static async Task<string?> ResolveUuidByNickAsync(string nick, CancellationToken ct)
    {
        var encoded = Uri.EscapeDataString(nick);

        // 1. Классический эндпоинт Mojang.
        var id = await TryLookupAsync($"https://api.mojang.com/users/profiles/minecraft/{encoded}", nick, ct);
        if (id != null) return id;

        // 2. Новый публичный lookup (api.mojang.com иногда отдаёт 429/403).
        return await TryLookupAsync($"https://api.minecraftservices.com/minecraft/profile/lookup/name/{encoded}", nick, ct);
    }

    private static async Task<string?> TryLookupAsync(string url, string nick, CancellationToken ct)
    {
        try
        {
            var json = await Http.GetStringAsync(url, ct);
            if (string.IsNullOrWhiteSpace(json)) return null;

            using var doc = JsonDocument.Parse(json);
            var id = doc.RootElement.TryGetProperty("id", out var idProp) ? idProp.GetString() : null;
            return string.IsNullOrWhiteSpace(id) ? null : id;
        }
        catch (Exception ex)
        {
            Log.Info($"[Skin] Не удалось получить UUID для {nick} ({url}): {ex.Message}");
            return null;
        }
    }

    private static async Task<byte[]?> DownloadAsync(string url, CancellationToken ct)
    {
        try
        {
            using var resp = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!resp.IsSuccessStatusCode) return null;
            return await resp.Content.ReadAsByteArrayAsync(ct);
        }
        catch (Exception ex)
        {
            Log.Info($"[Skin] Не удалось скачать {url}: {ex.Message}");
            return null;
        }
    }

    private static string ToHttps(string url) =>
        url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            ? "https://" + url.Substring("http://".Length)
            : url;

    private static string? NormalizeUuid(string? uuid)
    {
        if (string.IsNullOrWhiteSpace(uuid)) return null;
        var hex = new StringBuilder(32);
        foreach (var ch in uuid)
        {
            if (Uri.IsHexDigit(ch)) hex.Append(char.ToLowerInvariant(ch));
        }
        if (hex.Length != 32) return null;
        var s = hex.ToString();
        return $"{s.Substring(0, 8)}-{s.Substring(8, 4)}-{s.Substring(12, 4)}-{s.Substring(16, 4)}-{s.Substring(20)}";
    }

    private static bool IsOfflineUuid(string normalizedUuid, string nick) =>
        string.Equals(normalizedUuid, Account.OfflineUuid(nick), StringComparison.OrdinalIgnoreCase);
}
