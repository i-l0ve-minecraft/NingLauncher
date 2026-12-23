using System.Text.Json;

namespace NingLauncher.Services;

/// <summary>
/// Что версия требует от Java: в json версии Minecraft есть javaVersion.majorVersion
/// (например, 25 для 26.x). У Fabric-профиля поле пустое — идём по inheritsFrom к базовой версии.
/// </summary>
public static class VersionJava
{
    public static int? RequiredMajor(Instance instance)
    {
        var id = instance.VersionId;
        var root = instance.IsExternal ? instance.Dir : Paths.InstancesDir;

        for (int depth = 0; depth < 5 && !string.IsNullOrWhiteSpace(id); depth++)
        {
            // Управляемый инстанс: json лежат в общем кэше, но на всякий случай смотрим и рядом.
            string? jsonPath = FindJson(instance, id);
            if (jsonPath == null) return null;

            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(jsonPath));
                var json = doc.RootElement;

                if (json.TryGetProperty("javaVersion", out var java) &&
                    java.ValueKind == JsonValueKind.Object &&
                    java.TryGetProperty("majorVersion", out var major) &&
                    major.TryGetInt32(out int value) && value > 0)
                {
                    return value;
                }

                id = json.TryGetProperty("inheritsFrom", out var parent) && parent.ValueKind == JsonValueKind.String
                    ? parent.GetString() ?? ""
                    : "";
            }
            catch (Exception ex)
            {
                Log.Info($"[Java] Не удалось прочитать {jsonPath}: {ex.Message}");
                return null;
            }
        }

        return null;
    }

    /// <summary>Ищет json версии: сначала в общем кэше, потом в папке инстанса.</summary>
    private static string? FindJson(Instance instance, string versionId)
    {
        var candidates = new List<string>();

        if (instance.IsExternal)
        {
            candidates.Add(Path.Combine(instance.Dir, "versions", versionId, versionId + ".json"));
        }
        else
        {
            candidates.Add(Path.Combine(Paths.SharedVersions, versionId, versionId + ".json"));
            candidates.Add(Path.Combine(instance.Dir, "versions", versionId, versionId + ".json"));
        }

        return candidates.FirstOrDefault(File.Exists);
    }
}
