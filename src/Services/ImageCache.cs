using System.Collections.Concurrent;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NingLauncher.Services;

/// <summary>
/// Общий кэш картинок (аватары, обложки новостей). Один HttpClient на всё приложение
/// и одна загрузка на URL — раньше каждая карточка игрока качала файл заново.
/// </summary>
public static class ImageCache
{
    private static readonly HttpClient Http = CreateClient();
    private static readonly ConcurrentDictionary<string, Task<ImageSource?>> Cache = new();

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("NingLauncher/3.0");
        return c;
    }

    public static Task<ImageSource?> GetAsync(string? url, int decodeWidth = 256)
    {
        if (string.IsNullOrWhiteSpace(url)) return Task.FromResult<ImageSource?>(null);

        string key = decodeWidth + "|" + url;
        return Cache.GetOrAdd(key, _ => LoadAsync(url, decodeWidth, key));
    }

    private static async Task<ImageSource?> LoadAsync(string url, int decodeWidth, string key)
    {
        try
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return null;

            using var resp = await Http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead);
            if (!resp.IsSuccessStatusCode) return null;

            var bytes = await resp.Content.ReadAsByteArrayAsync();
            var image = Decode(bytes, decodeWidth);
            if (image == null) Cache.TryRemove(key, out _);
            return image;
        }
        catch
        {
            // Неудачную загрузку не кэшируем: следующий вход попробует снова.
            Cache.TryRemove(key, out _);
            return null;
        }
    }

    public static ImageSource? Decode(byte[] bytes, int decodeWidth = 256)
    {
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.StreamSource = new MemoryStream(bytes);
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            if (decodeWidth > 0) bmp.DecodePixelWidth = decodeWidth;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch
        {
            return null;
        }
    }
}
