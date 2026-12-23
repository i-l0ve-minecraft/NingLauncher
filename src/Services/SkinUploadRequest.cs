using System.Net.Http.Headers;
using System.Buffers.Binary;

namespace NingLauncher.Services;

/// <summary>Official Minecraft skin upload: POST multipart, raw PNG, never a data URL.</summary>
internal static class SkinUploadRequest
{
    public static HttpRequestMessage Create(string token, byte[] png, bool slim)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        ArgumentNullException.ThrowIfNull(png);
        if (!HasSkinPngHeader(png)) throw new ArgumentException("Нужен PNG-скин размером 64×64 или 64×32.", nameof(png));
        var multipart = new MultipartFormDataContent();
        multipart.Add(new StringContent(slim ? "slim" : "classic"), "variant");
        var file = new ByteArrayContent(png);
        file.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        multipart.Add(file, "file", "skin.png");
        var request = new HttpRequestMessage(HttpMethod.Post, "https://api.minecraftservices.com/minecraft/profile/skins") { Content = multipart };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return request; // Disposing the request also disposes both multipart fields.
    }
    public static bool HasSkinPngHeader(byte[] png) => png.Length is >= 33 and <= 1048576 &&
        png.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }) &&
        BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(8, 4)) == 13 &&
        png.AsSpan(12, 4).SequenceEqual("IHDR"u8) &&
        BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(16, 4)) == 64 &&
        BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(20, 4)) is 32 or 64;

    public static string ErrorMessage(int status) => status switch
    {
        400 => "Microsoft отклонил PNG или модель скина (400). Проверьте файл и вариант Classic/Slim.",
        401 => "Сессия Microsoft истекла (401). Войдите в аккаунт заново.",
        403 => "Microsoft запретил изменение скина (403). Проверьте доступ к Minecraft Java Edition.",
        405 => "Сервис Microsoft не принял загрузку скина (405). Проверьте прокси и повторите позже.",
        429 => "Слишком много запросов к Microsoft (429). Подождите и повторите загрузку.",
        >= 500 => $"Сервис скинов Microsoft временно недоступен ({status}). Повторите позже.",
        _ => $"Microsoft отклонил скин ({status}). Повторите позже."
    };
}
