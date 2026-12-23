using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NingLauncher.Services;

/// <summary>Декодирование текстур скинов и превью головы для списков.</summary>
public static class SkinPreview
{
    public static BitmapImage? Decode(byte[] png)
    {
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.StreamSource = new MemoryStream(png);
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Превью головы: базовый слой (8,8) + слой шапки (40,8) для скинов 64x64.
    /// Возвращает BitmapSource 64x64, который можно масштабировать с NearestNeighbor.
    /// </summary>
    public static ImageSource? CreateHead(byte[] png)
    {
        var source = Decode(png);
        if (source == null || source.PixelWidth != 64) return null;

        var group = new DrawingGroup();
        using (var ctx = group.Open())
        {
            // Вырезаем голову и растягиваем её на весь холст, иначе в 64x64 она занимает 1/8.
            var head = new CroppedBitmap(source, new Int32Rect(8, 8, 8, 8));
            ctx.DrawImage(head, new Rect(0, 0, 64, 64));

            if (source.PixelHeight >= 64)
            {
                var hat = new CroppedBitmap(source, new Int32Rect(40, 8, 8, 8));
                ctx.DrawImage(hat, new Rect(0, 0, 64, 64));
            }
        }

        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen()) dc.DrawDrawing(group);

        var bitmap = new RenderTargetBitmap(64, 64, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    /// <summary>Полная текстура для карточки (если хочется показать развёртку).</summary>
    public static ImageSource? CreateTexture(byte[] png) => Decode(png);
}
