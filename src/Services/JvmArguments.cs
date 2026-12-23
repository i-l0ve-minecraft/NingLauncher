using System.Diagnostics;
using System.Text.RegularExpressions;

namespace NingLauncher.Services;

/// <summary>
/// Чистка JVM-аргументов под фактическую версию Java: новые версии игры просят флаги,
/// которых нет в старых JVM, и запуск падает с «Unrecognized option» ещё до окна игры.
/// </summary>
public static class JvmArguments
{
    /// <summary>Флаги, которые понимает только новая Java: префикс → минимальный major.</summary>
    private static readonly (string Prefix, int MinMajor)[] Gated =
    {
        ("--sun-misc-", 24),                    // --sun-misc-unsafe-memory-access=allow
        ("-XX:+UseCompactObjectHeaders", 24),   // появился в Java 24
    };

    /// <summary>Убирает из командной строки флаги, которых нет в этой версии Java. Возвращает сколько убрано.</summary>
    public static int Sanitize(ProcessStartInfo info, int javaMajor) =>
        SanitizeArguments(info, javaMajor).Removed;

    /// <summary>То же, но возвращает и саму строку — удобно для логов и тестов.</summary>
    public static (string Arguments, int Removed) SanitizeArguments(ProcessStartInfo info, int javaMajor)
    {
        string args = info.Arguments ?? "";
        if (javaMajor <= 0 || args.Length == 0) return (args, 0);

        int removed = 0;

        foreach (var (prefix, minMajor) in Gated)
        {
            if (javaMajor >= minMajor) continue;

            // Флаг может быть отдельным токеном или в кавычках.
            var pattern = $@"\s+(?:""{Regex.Escape(prefix)}[^""]*""|{Regex.Escape(prefix)}\S*)";
            args = Regex.Replace(args, pattern, _ =>
            {
                removed++;
                return "";
            });
        }

        if (removed > 0)
        {
            info.Arguments = args;
            Log.Info($"[Java] Убраны неподдерживаемые JVM-флаги (Java {javaMajor}): {removed}");
        }

        return (args, removed);
    }
}
