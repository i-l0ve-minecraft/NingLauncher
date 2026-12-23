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
    private static readonly AsyncResourceCache<(string Url, int Width), ImageSource> Cache = new(256);

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("NingLauncher/3.0");
        return c;
    }

    public static Task<ImageSource?> GetAsync(string? url, int decodeWidth = 256)
    {
        if (string.IsNullOrWhiteSpace(url)) return Task.FromResult<ImageSource?>(null);

        return Cache.GetAsync((url, decodeWidth), () => LoadAsync(url, decodeWidth));
    }

    private static async Task<ImageSource?> LoadAsync(string url, int decodeWidth)
    {
        try
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return null;

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            using var resp = await Http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return null;

            var bytes = await resp.Content.ReadAsByteArrayAsync(timeout.Token).ConfigureAwait(false);
            return await Task.Run(() => Decode(bytes, decodeWidth)).ConfigureAwait(false);
        }
        catch
        {
            // Неудачную загрузку не кэшируем: следующий вход попробует снова.
            return null;
        }
    }

    public static ImageSource? Decode(byte[] bytes, int decodeWidth = 256)
    {
        try
        {
            using var stream = new MemoryStream(bytes, writable: false);
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.StreamSource = stream;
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
