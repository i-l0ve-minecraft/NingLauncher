using System.Text;
using System.Text.Json;

namespace NingLauncher.Services;

/// <summary>Создание, раскладка и удаление папок инстансов в versions\.</summary>
public static class InstanceStore
{
    /// <summary>Стандартные подпапки внутри versions\&lt;id&gt;.</summary>
    public static readonly string[] StandardDirs =
    {
        "mods",
        "saves",
        "resourcepacks",
        "shaderpacks",
        "config",
        "logs",
        "crash-reports",
    };

    /// <summary>Уникальный id (он же имя папки): слаг от названия + суффикс при совпадении.</summary>
    public static string NewId(string? name, IEnumerable<string>? taken = null)
    {
        var used = new HashSet<string>(taken ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);

        string baseSlug = Slugify(name);
        string id = baseSlug;
        int n = 2;

        // Внешние инстансы не создают папку в versions\, поэтому проверяем и занятые id.
        while (used.Contains(id) ||
               Directory.Exists(Path.Combine(Paths.InstancesDir, id)) ||
               File.Exists(Path.Combine(Paths.InstancesDir, id)))
        {
            id = $"{baseSlug}-{n++}";
        }

        return id;
    }

    /// <summary>Приводит название к безопасному имени папки (латиница, цифры, дефис).</summary>
    public static string Slugify(string? name)
    {
        var sb = new StringBuilder();
        var translit = Translit;

        foreach (var raw in (name ?? "").Trim().ToLowerInvariant())
        {
            char ch = raw;

            if ((ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9'))
            {
                sb.Append(ch);
            }
            else if (translit.TryGetValue(ch, out var latin))
            {
                sb.Append(latin);
            }
            else if (ch == ' ' || ch == '-' || ch == '_' || ch == '.')
            {
                if (sb.Length > 0 && sb[^1] != '-') sb.Append('-');
            }
            // остальное (эмодзи, скобки, слэши) просто выбрасываем
        }

        var slug = sb.ToString().Trim('-');
        if (slug.Length > 40) slug = slug[..40].Trim('-');
        return string.IsNullOrEmpty(slug) ? "instance" : slug;
    }

    /// <summary>Создаёт папку инстанса и стандартные подпапки, если их нет.</summary>
    public static void EnsureLayout(Instance instance)
    {
        try
        {
            Directory.CreateDirectory(instance.Dir);

            // У подключённой внешней .minecraft ничего не создаём: это чужая папка.
            if (instance.IsExternal) return;

            foreach (var dir in StandardDirs)
                Directory.CreateDirectory(Path.Combine(instance.Dir, dir));

            // Манифест рядом с данными: если config.json потеряется или его перезапишет
            // старая сборка, инстанс можно восстановить по папке.
            SaveManifest(instance);
        }
        catch (Exception ex)
        {
            Log.Error(ex);
        }
    }

    private static readonly JsonSerializerOptions ManifestOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    public static string ManifestPath(string instanceDir) => Path.Combine(instanceDir, "instance.json");

    public static void SaveManifest(Instance instance, bool throwOnError = false)
    {
        if (instance.IsExternal) return;

        try
        {
            Directory.CreateDirectory(instance.Dir);
            var target = ManifestPath(instance.Dir);
            var temp = target + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(instance, ManifestOptions));
            File.Move(temp, target, true);
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            if (throwOnError) throw;
        }
    }

    /// <summary>Читает instance.json из папки инстанса. Id всегда совпадает с именем папки.</summary>
    public static Instance? LoadManifest(string instanceDir)
    {
        try
        {
            var file = ManifestPath(instanceDir);
            if (!File.Exists(file)) return null;

            var instance = JsonSerializer.Deserialize<Instance>(File.ReadAllText(file), ManifestOptions);
            if (instance == null) return null;

            instance.Id = Path.GetFileName(instanceDir.TrimEnd(Path.DirectorySeparatorChar));
            instance.RootDir = null;
            return instance;
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            return null;
        }
    }

    public static bool FolderExists(Instance instance) => Directory.Exists(instance.Dir);

    /// <summary>
    /// Переносит папку инстанса в корзину лаунчера (.ninglauncher\trash).
    /// Безвозвратное удаление больше не используется: случайное нажатие можно отменить.
    /// </summary>
    public static string? MoveToTrash(Instance instance)
    {
        if (instance.IsExternal) return null;

        try
        {
            Directory.CreateDirectory(Paths.TrashDir);

            string target = Path.Combine(Paths.TrashDir, $"{instance.Id}-{DateTime.Now:yyyyMMdd-HHmmss}");
            Directory.Move(instance.Dir, target);
            Log.Info($"[Instance] «{instance.Name}» перемещён в корзину: {target}");
            return target;
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            return null;
        }
    }

    /// <summary>Удаляет папку управляемого инстанса. Внешние не трогаем никогда.</summary>
    public static bool DeleteFiles(Instance instance)
    {
        if (instance.IsExternal) return false;

        try
        {
            if (Directory.Exists(instance.Dir)) Directory.Delete(instance.Dir, true);
            return true;
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            return false;
        }
    }

    /// <summary>Размер папки инстанса для отображения в списке.</summary>
    public static long GetSizeBytes(Instance instance)
    {
        try
        {
            if (!Directory.Exists(instance.Dir)) return 0;
            return Directory.EnumerateFiles(instance.Dir, "*", SearchOption.AllDirectories)
                .Sum(f => new FileInfo(f).Length);
        }
        catch
        {
            return 0;
        }
    }

    private static readonly Dictionary<char, string> Translit = new()
    {
        ['а'] = "a", ['б'] = "b", ['в'] = "v", ['г'] = "g", ['д'] = "d", ['е'] = "e", ['ё'] = "e",
        ['ж'] = "zh", ['з'] = "z", ['и'] = "i", ['й'] = "y", ['к'] = "k", ['л'] = "l", ['м'] = "m",
        ['н'] = "n", ['о'] = "o", ['п'] = "p", ['р'] = "r", ['с'] = "s", ['т'] = "t", ['у'] = "u",
        ['ф'] = "f", ['х'] = "h", ['ц'] = "ts", ['ч'] = "ch", ['ш'] = "sh", ['щ'] = "sch",
        ['ъ'] = "", ['ы'] = "y", ['ь'] = "", ['э'] = "e", ['ю'] = "yu", ['я'] = "ya",
    };
}
