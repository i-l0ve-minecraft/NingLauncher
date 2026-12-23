using System.Text.Json;
using System.Text.Json.Serialization;

namespace NingLauncher.Services;

public sealed class ModStateEntry
{
    public string Version { get; set; } = "";
    public string FileName { get; set; } = "";
    public string Sha256 { get; set; } = "";
    public bool Enabled { get; set; } = true;

    /// <summary>catalog — с сайта, local — вручную положенный jar, modrinth — с Modrinth.</summary>
    public string Source { get; set; } = "catalog";

    public DateTime InstalledAt { get; set; } = DateTime.UtcNow;
}

/// <summary>Состояние модов инстанса: mods.json рядом с инстансом.</summary>
public sealed class ModState
{
    public int Schema { get; set; } = 1;

    public Dictionary<string, ModStateEntry> Mods { get; set; } = new();

    public List<string> ActivePresets { get; set; } = new();

    [JsonIgnore] public int CatalogRevision { get; set; }

    public ModStateEntry? Get(string id)
    {
        if (Mods.TryGetValue(id, out var entry)) return entry;

        foreach (var pair in Mods)
            if (string.Equals(pair.Key, id, StringComparison.OrdinalIgnoreCase))
                return pair.Value;

        return null;
    }

    public void Set(string id, ModStateEntry entry)
    {
        foreach (var key in Mods.Keys)
        {
            if (!string.Equals(key, id, StringComparison.OrdinalIgnoreCase)) continue;
            Mods[key] = entry;
            return;
        }

        Mods[id] = entry;
    }

    public void Remove(string id)
    {
        var key = Mods.Keys.FirstOrDefault(k => string.Equals(k, id, StringComparison.OrdinalIgnoreCase));
        if (key != null) Mods.Remove(key);
    }
}

public static class ModStateStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    public static string FileFor(Instance instance) => Path.Combine(instance.Dir, "mods.json");

    public static ModState Load(Instance instance)
    {
        try
        {
            var file = FileFor(instance);
            if (!File.Exists(file)) return new ModState();

            return JsonSerializer.Deserialize<ModState>(File.ReadAllText(file), Options) ?? new ModState();
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            return new ModState();
        }
    }

    public static void Save(Instance instance, ModState state)
    {
        try
        {
            Directory.CreateDirectory(instance.Dir);
            var file = FileFor(instance);
            var tmp = file + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(state, Options));
            File.Move(tmp, file, true);
        }
        catch (Exception ex)
        {
            Log.Error(ex);
        }
    }
}
