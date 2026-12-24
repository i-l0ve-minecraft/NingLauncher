using System.Text.Json;

namespace NingLauncher.Core.Notifications;

/// <summary>Fail closed when an official-pack catalog cannot be interpreted without dropping entries.</summary>
public static class RequiredCatalog
{
    public static void Validate(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        JsonElement mods;
        if (root.ValueKind == JsonValueKind.Array) mods = root;
        else if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("mods", out mods) && mods.ValueKind == JsonValueKind.Array) { }
        else throw new InvalidOperationException("Сервер вернул некорректный каталог модов.");
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var mod in mods.EnumerateArray())
        {
            if (mod.ValueKind != JsonValueKind.Object || !mod.TryGetProperty("id", out var id) ||
                id.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(id.GetString()) || !ids.Add(id.GetString()!))
                throw new InvalidOperationException("В каталоге есть некорректный или повторяющийся ID мода.");
            if (mod.TryGetProperty("required", out var flag) && flag.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                throw new InvalidOperationException("В каталоге неверно указан обязательный мод.");
        }
        if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("required", out var required))
        {
            if (required.ValueKind != JsonValueKind.Array) throw new InvalidOperationException("Некорректный список обязательных модов.");
            foreach (var id in required.EnumerateArray())
                if (id.ValueKind != JsonValueKind.String || !ids.Contains(id.GetString()!))
                    throw new InvalidOperationException("В каталоге отсутствует обязательный мод.");
        }
    }
}
