using System.Text.Json;

namespace NingLauncher.Services;

/// <summary>Установленный с Modrinth файл: мод, ресурспак, шейдер или датапак.</summary>
public sealed class ModrinthInstalledItem
{
    public string ProjectId { get; set; } = "";
    public string Slug { get; set; } = "";

    /// <summary>mod | resourcepack | shader | datapack.</summary>
    public string ProjectType { get; set; } = "mod";

    public string Title { get; set; } = "";
    public string Version { get; set; } = "";
    public string FileName { get; set; } = "";
    public string IconUrl { get; set; } = "";
    public DateTime InstalledAt { get; set; } = DateTime.UtcNow;

    public string Folder => ProjectType switch
    {
        "resourcepack" => "resourcepacks",
        "shader" => "shaderpacks",
        "datapack" => "datapacks",
        _ => "mods",
    };
}

/// <summary>
/// Что уже скачано с Modrinth в инстанс: modrinth.json рядом с mods.json.
/// Нужен, чтобы окно «Установить контент» показывало «Установлено», а список модов —
/// название и иконку мода, которого нет в каталоге сайта.
/// </summary>
public static class ModrinthStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    private sealed class FileModel
    {
        public int Schema { get; set; } = 1;
        public List<ModrinthInstalledItem> Items { get; set; } = new();
    }

    public static string FileFor(Instance instance) => Path.Combine(instance.Dir, "modrinth.json");

    public static List<ModrinthInstalledItem> List(Instance instance)
    {
        try
        {
            var file = FileFor(instance);
            if (!File.Exists(file)) return new List<ModrinthInstalledItem>();

            return JsonSerializer.Deserialize<FileModel>(File.ReadAllText(file), Options)?.Items
                   ?? new List<ModrinthInstalledItem>();
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            return new List<ModrinthInstalledItem>();
        }
    }

    public static void AddOrUpdate(Instance instance, ModrinthInstalledItem item)
    {
        try
        {
            var items = List(instance);
            items.RemoveAll(i => string.Equals(i.ProjectId, item.ProjectId, StringComparison.OrdinalIgnoreCase));
            items.Add(item);
            Save(instance, items);
        }
        catch (Exception ex)
        {
            Log.Error(ex);
        }
    }

    public static void Remove(Instance instance, string projectId)
    {
        try
        {
            var items = List(instance);
            if (items.RemoveAll(i => string.Equals(i.ProjectId, projectId, StringComparison.OrdinalIgnoreCase)) == 0) return;
            Save(instance, items);
        }
        catch (Exception ex)
        {
            Log.Error(ex);
        }
    }

    private static void Save(Instance instance, List<ModrinthInstalledItem> items)
    {
        Directory.CreateDirectory(instance.Dir);
        var file = FileFor(instance);
        var tmp = file + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(new FileModel { Items = items }, Options));
        File.Move(tmp, file, true);
    }

    /// <summary>Файл лежит в инстансе (включённый или отключённый).</summary>
    public static bool FileExists(Instance instance, ModrinthInstalledItem item)
    {
        string path = Path.Combine(instance.Dir, item.Folder, item.FileName);
        return File.Exists(path) || File.Exists(path + ".disabled");
    }
}
