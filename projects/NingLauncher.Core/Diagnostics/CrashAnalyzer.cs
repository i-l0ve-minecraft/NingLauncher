using System.Text.RegularExpressions;
namespace NingLauncher.Services;
public sealed record CrashFinding(string Message, string[] Suspects);
public static class CrashAnalyzer
{
    public static CrashFinding Analyze(string text, IEnumerable<string> modNames)
    {
        string low = text.ToLowerInvariant();
        string message = low.Contains("outofmemoryerror") || low.Contains("could not reserve enough space")
            ? "Java не хватило памяти. Проверьте лимит RAM и свободную память; отключение модов не всегда помогает."
            : low.Contains("unsupportedclassversionerror")
            ? "Мод или загрузчик требует другую версию Java. Сверьте его требования с версией Minecraft и выбранной Java."
            : low.Contains("incompatible mod") || low.Contains("mod resolution") || low.Contains("requires version") || low.Contains("missing mandatory dependencies")
            ? "Моды или зависимости не соответствуют версии игры/загрузчика. Проверьте версии и обязательные зависимости."
            : low.Contains("mixin") || low.Contains("duplicate mod") || low.Contains("nosuchmethoderror")
            ? "Возможен конфликт модов. Указанные файлы — кандидаты из строк ошибок, не доказанная причина."
            : "Причина не распознана. Откройте лог и crash-report; упоминание jar в ошибке само по себе не доказывает конфликт.";
        var errorLines = text.Split('\n').Where(l => Regex.IsMatch(l, "error|exception|caused by|incompatible|requires|suspected|duplicate", RegexOptions.IgnoreCase)).ToArray();
        var suspects = modNames.Where(n => n.EndsWith(".jar", StringComparison.OrdinalIgnoreCase) && Path.GetFileName(n) == n &&
            errorLines.Any(line => line.Contains(n, StringComparison.OrdinalIgnoreCase))).Distinct().ToArray();
        return new(message, suspects);
    }
    public static string ReadTail(string file, int maxBytes = 512 * 1024)
    {
        if (!File.Exists(file)) return "";
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        stream.Seek(Math.Max(0, stream.Length - maxBytes), SeekOrigin.Begin);
        using var reader = new StreamReader(stream); return reader.ReadToEnd();
    }
}
