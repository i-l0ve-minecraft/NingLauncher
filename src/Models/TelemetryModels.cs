using System.Text.Json.Serialization;

namespace NingLauncher.Models;

/// <summary>Сводка админ-статистики по клиентам (отдаёт сервер).</summary>
public sealed class TelemetrySummary
{
    /// <summary>Сколько раз скачали установщик (считает сайт).</summary>
    public int Installs { get; set; }

    /// <summary>Сколько установок первый раз запустили лаунчер (события firstRun).</summary>
    public int FirstRuns { get; set; }

    /// <summary>Уникальные установки лаунчера (по clientId).</summary>
    public int Clients { get; set; }

    /// <summary>Уникальные игроки (по нику).</summary>
    public int Players { get; set; }

    public int LauncherStarts { get; set; }
    public int GameSessions { get; set; }

    /// <summary>Суммарное время в игре, секунды.</summary>
    public long PlaytimeSeconds { get; set; }

    public int Errors { get; set; }
    public string LastLaunchAt { get; set; } = "";

    public string InstallsText => Installs.ToString();
    public string FirstRunsText => FirstRuns.ToString();
    public string ClientsText => Clients.ToString();
    public string PlayersText => Players.ToString();
    public string LauncherStartsText => LauncherStarts.ToString();
    public string GameSessionsText => GameSessions.ToString();
    public string PlaytimeText => TelemetryFormat.Duration(PlaytimeSeconds);
    public string ErrorsText => Errors.ToString();
    public string LastLaunchText => TelemetryFormat.When(LastLaunchAt);
}

/// <summary>Строка статистики по конкретному игроку.</summary>
public sealed class TelemetryPlayer
{
    public string Nick { get; set; } = "";
    public string Uuid { get; set; } = "";
    public string Version { get; set; } = "";
    public int LauncherStarts { get; set; }
    public int GameSessions { get; set; }
    public long PlaytimeSeconds { get; set; }
    public string LastSeenAt { get; set; } = "";
    public string FirstSeenAt { get; set; } = "";
    public string ClientId { get; set; } = "";

    public string PlaytimeText => TelemetryFormat.Duration(PlaytimeSeconds);
    public string LastSeenText => TelemetryFormat.When(LastSeenAt);
    public string FirstSeenText => TelemetryFormat.When(FirstSeenAt);
    public string RunsText => $"лаунчер {LauncherStarts} · игра {GameSessions}";
    public string VersionText => string.IsNullOrWhiteSpace(Version) ? "версия неизвестна" : "v" + Version;
    public string Initial => string.IsNullOrWhiteSpace(Nick) ? "?" : Nick[..1].ToUpperInvariant();
}

/// <summary>Отчёт клиента об ошибке.</summary>
public sealed class TelemetryError
{
    public string Nick { get; set; } = "";
    public string Where { get; set; } = "";
    public string Type { get; set; } = "";
    public string Message { get; set; } = "";
    public string Version { get; set; } = "";
    public string At { get; set; } = "";
    public string Os { get; set; } = "";

    public string WhenText => TelemetryFormat.When(At);
    public string Title => $"{Where}  ·  {Type}";
    public string Subtitle => $"{Nick}  ·  v{Version}  ·  {WhenText}";
}

internal static class TelemetryFormat
{
    public static string Duration(long seconds)
    {
        if (seconds <= 0) return "0 мин";

        var span = TimeSpan.FromSeconds(seconds);

        if (span.TotalHours < 1) return $"{(int)span.TotalMinutes} мин";
        if (span.TotalDays < 1) return $"{(int)span.TotalHours} ч {span.Minutes} мин";
        return $"{(int)span.TotalDays} д {span.Hours} ч";
    }

    public static string When(string? iso)
    {
        if (string.IsNullOrWhiteSpace(iso)) return "—";

        if (DateTime.TryParse(iso, null, System.Globalization.DateTimeStyles.RoundtripKind, out var when))
        {
            var local = when.Kind == DateTimeKind.Utc ? when.ToLocalTime() : when;
            var delta = DateTime.Now - local;

            if (delta.TotalMinutes < 2) return "только что";
            if (delta.TotalHours < 1) return $"{(int)delta.TotalMinutes} мин назад";
            if (delta.TotalDays < 1) return $"{(int)delta.TotalHours} ч назад";
            if (delta.TotalDays < 7) return $"{(int)delta.TotalDays} дн назад";

            return local.ToString("dd.MM.yyyy HH:mm");
        }

        return iso;
    }
}
