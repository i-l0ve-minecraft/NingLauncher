using System.Text.Json;
using NingLauncher.Models;

namespace NingLauncher.Services;

/// <summary>
/// Р›РѕРєР°Р»СЊРЅР°СЏ Р±РёР±Р»РёРѕС‚РµРєР° СЃРєРёРЅРѕРІ: PNG-С„Р°Р№Р»С‹ РІ .ninglauncher\skins Рё index.json.
/// РћРґРёРЅР°РєРѕРІРѕ РїРѕРґС…РѕРґРёС‚ Рё РґР»СЏ РѕС„РёС†РёР°Р»СЊРЅС‹С… СЃРєРёРЅРѕРІ, Рё РґР»СЏ Р±СѓРґСѓС‰РёС… СЃРєРёРЅРѕРІ СЃР°Р№С‚Р° (NSkins).
/// </summary>
public static class SkinLibrary
{
    public static string Folder => Path.Combine(Paths.AppDir, "skins");

    private static string IndexFile => Path.Combine(Folder, "index.json");

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    public static List<SkinEntry> Load()
    {
        try
        {
            Directory.CreateDirectory(Folder);
            if (!File.Exists(IndexFile)) return new List<SkinEntry>();

            var entries = JsonSerializer.Deserialize<List<SkinEntry>>(File.ReadAllText(IndexFile), JsonOpts)
                          ?? new List<SkinEntry>();

            // Р¤Р°Р№Р» РјРѕРіР»Рё СѓРґР°Р»РёС‚СЊ СЂСѓРєР°РјРё вЂ” С‚Р°РєРёРµ Р·Р°РїРёСЃРё РІС‹РєРёРґС‹РІР°РµРј.
            entries.RemoveAll(e => !File.Exists(Path.Combine(Folder, e.FileName)));
            return entries.OrderByDescending(e => e.AddedAt).ToList();
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            return new List<SkinEntry>();
        }
    }

    public static void SaveIndex(IEnumerable<SkinEntry> entries)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllText(IndexFile, JsonSerializer.Serialize(entries.ToList(), JsonOpts));
        }
        catch (Exception ex)
        {
            Log.Error(ex);
        }
    }

    /// <summary>РџСЂРѕРІРµСЂСЏРµС‚, С‡С‚Рѕ СЌС‚Рѕ PNG-С‚РµРєСЃС‚СѓСЂР° СЃРєРёРЅР° 64x64 РёР»Рё 64x32.</summary>
    public static bool IsValidSkin(byte[] png)
    {
        var image = SkinPreview.Decode(png);
        return image is { PixelWidth: 64 } &&
               (image.PixelHeight == 64 || image.PixelHeight == 32);
    }

    public static SkinEntry Add(byte[] png, string name, bool slim, string source = "local")
    {
        Directory.CreateDirectory(Folder);

        string id = Guid.NewGuid().ToString("N")[..12];
        string fileName = id + ".png";
        File.WriteAllBytes(Path.Combine(Folder, fileName), png);

        return new SkinEntry
        {
            Id = id,
            Name = string.IsNullOrWhiteSpace(name) ? "Р‘РµР· РЅР°Р·РІР°РЅРёСЏ" : name.Trim(),
            FileName = fileName,
            Slim = slim,
            Source = source,
            AddedAt = DateTime.UtcNow,
            Bytes = png,
            Preview = SkinPreview.CreateHead(png),
        };
    }

    public static void Delete(SkinEntry entry)
    {
        try
        {
            var file = Path.Combine(Folder, entry.FileName);
            if (File.Exists(file)) File.Delete(file);
        }
        catch (Exception ex)
        {
            Log.Error(ex);
        }
    }

    public static byte[]? ReadBytes(SkinEntry entry)
    {
        try
        {
            var file = Path.Combine(Folder, entry.FileName);
            return File.Exists(file) ? File.ReadAllBytes(file) : null;
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            return null;
        }
    }
}

