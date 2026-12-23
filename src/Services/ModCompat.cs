namespace NingLauncher.Services;

/// <summary>
/// Совместимость мода из каталога с конкретным инстансом: версия игры и загрузчик.
/// Если сервер не отдаёт эти поля, мод считается совместимым (мы не знаем обратного).
/// </summary>
public static class ModCompat
{
    public static void EvaluateAll(IEnumerable<Models.ModInfo> mods, Instance instance)
    {
        foreach (var mod in mods) Evaluate(mod, instance);
    }

    public static void Evaluate(Models.ModInfo mod, Instance instance)
    {
        var notes = new List<string>();

        if (mod.GameVersions.Count > 0 && !string.IsNullOrWhiteSpace(instance.McVersion) &&
            !mod.GameVersions.Any(v => Matches(v, instance.McVersion)))
        {
            notes.Add("игра " + string.Join(", ", mod.GameVersions));
        }

        string loader = string.IsNullOrWhiteSpace(instance.Loader) ? "vanilla" : instance.Loader;
        if (mod.Loaders.Count > 0 && !mod.Loaders.Any(l => string.Equals(l, loader, StringComparison.OrdinalIgnoreCase)))
        {
            notes.Add("загрузчик " + string.Join("/", mod.Loaders));
        }

        mod.IsCompatible = notes.Count == 0;
        mod.CompatNote = notes.Count == 0 ? "" : "Не совместим: " + string.Join(" · ", notes);
    }

    /// <summary>Приводит строку загрузчика к короткому id: fabric | quilt | forge | neoforge | vanilla.</summary>
    public static string NormalizeLoader(string? raw)
    {
        var low = (raw ?? "").Trim().ToLowerInvariant();
        if (low.Length == 0) return "";
        if (low.Contains("neoforge")) return "neoforge";
        if (low.Contains("quilt")) return "quilt";
        if (low.Contains("fabric")) return "fabric";
        if (low.Contains("forge")) return "forge";
        if (low is "vanilla" or "none" or "release") return "vanilla";
        return low;
    }

    /// <summary>
    /// Поддерживает: "1.21.1", "1.21" (как префикс), "1.21.x", "1.20-1.21", "&gt;=1.21", "&lt;1.21", "1.20+".
    /// </summary>
    public static bool Matches(string? pattern, string? mcVersion)
    {
        var p = (pattern ?? "").Trim().ToLowerInvariant();
        var v = (mcVersion ?? "").Trim().ToLowerInvariant();

        if (p.Length == 0 || v.Length == 0) return true;
        if (p is "*" or "any") return true;

        if (p.StartsWith(">=")) return Compare(v, p[2..]) >= 0;
        if (p.StartsWith("<=")) return Compare(v, p[2..]) <= 0;
        if (p.StartsWith('>')) return Compare(v, p[1..]) > 0;
        if (p.StartsWith('<')) return Compare(v, p[1..]) < 0;
        if (p.EndsWith('+')) return Compare(v, p[..^1]) >= 0;

        int dash = p.IndexOf('-', 1);
        if (dash > 0) return Compare(v, p[..dash]) >= 0 && Compare(v, p[(dash + 1)..]) <= 0;

        var bare = p.Replace(".x", "").Replace(".*", "");
        var target = v.Replace(".x", "").Replace(".*", "");
        return target == bare || target.StartsWith(bare + ".", StringComparison.Ordinal);
    }

    private static int Compare(string a, string b)
    {
        var pa = Parts(a);
        var pb = Parts(b);
        for (int i = 0; i < Math.Max(pa.Count, pb.Count); i++)
        {
            int x = i < pa.Count ? pa[i] : 0;
            int y = i < pb.Count ? pb[i] : 0;
            if (x != y) return x.CompareTo(y);
        }

        return 0;
    }

    private static List<int> Parts(string version) => version
        .Split(new[] { '.', '-', '_', ' ' }, StringSplitOptions.RemoveEmptyEntries)
        .Select(p => int.TryParse(p, out var n) ? n : -1)
        .ToList();
}
