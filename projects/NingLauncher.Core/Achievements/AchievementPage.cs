namespace NingLauncher.Core.Achievements;

public sealed class AchievementEntry
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public string Frame { get; set; } = "";
    public long? CompletedAt { get; set; }
    public long ObservedAt { get; set; }
    public string Origin { get; set; } = "";
    public string Kind => Frame switch { "CHALLENGE" => "Испытание", "GOAL" => "Цель", _ => "Достижение" };
    public string DateLabel => CompletedAt.HasValue
        ? "Получено " + DateTimeOffset.FromUnixTimeMilliseconds(CompletedAt.Value).ToLocalTime().ToString("dd.MM.yyyy HH:mm")
        : "Подтверждено сервером · дата получения неизвестна";
}

public sealed class AchievementPage
{
    public int SchemaVersion { get; set; }
    public string PlayerUuid { get; set; } = "";
    public long TrackingSince { get; set; }
    public long SnapshotAt { get; set; }
    public long SnapshotRevision { get; set; }
    public bool HistoryPartial { get; set; }
    public long? CurrentWorldImportedAt { get; set; }
    public int Total { get; set; }
    public List<AchievementEntry> Entries { get; set; } = new();
    public string? NextCursor { get; set; }

    public void Validate(string? expectedUuid, AchievementPage? previous = null)
    {
        const long maxDate = 253402300799999;
        if (SchemaVersion != 1 || !Guid.TryParse(PlayerUuid, out var owner)
            || (Guid.TryParse(expectedUuid, out var expected) && owner != expected)
            || TrackingSince <= 0 || TrackingSince > maxDate || SnapshotAt <= 0 || SnapshotAt > maxDate
            || SnapshotRevision < 0 || Total < 0 || Total > SnapshotRevision
            || (CurrentWorldImportedAt.HasValue && (CurrentWorldImportedAt <= 0 || CurrentWorldImportedAt > maxDate)) || Entries == null || Entries.Count > 100 || Entries.Count > Total
            || Entries.Any(e => e == null || string.IsNullOrEmpty(e.Id) || e.Id.Length > 512 || !System.Text.RegularExpressions.Regex.IsMatch(e.Id, "^[a-z0-9_.-]+:[a-z0-9_./-]+$")
                || e.Title == null || e.Title.Length > 2048 || e.Description == null || e.Description.Length > 8192
                || e.ObservedAt <= 0 || e.ObservedAt > SnapshotAt
                || (e.CompletedAt.HasValue && (e.CompletedAt <= 0 || e.CompletedAt > e.ObservedAt))
                || (e.Frame != "TASK" && e.Frame != "GOAL" && e.Frame != "CHALLENGE")
                || (e.Origin != "event" && e.Origin != "current_world"))
            || Entries.Select(e => e.Id).Distinct(StringComparer.Ordinal).Count() != Entries.Count
            || !Entries.Select(e => e.Id).SequenceEqual(Entries.Select(e => e.Id).OrderBy(id => id, StringComparer.Ordinal))
            || (NextCursor != null && (Entries.Count == 0 || NextCursor != Entries[^1].Id || Total <= Entries.Count))
            || (previous != null && (SnapshotAt != previous.SnapshotAt || SnapshotRevision != previous.SnapshotRevision || Total != previous.Total
                || !string.Equals(PlayerUuid, previous.PlayerUuid, StringComparison.OrdinalIgnoreCase)
                || Entries.Any(e => string.CompareOrdinal(e.Id, previous.NextCursor) <= 0))))
            throw new InvalidDataException("Сервер вернул несовместимую историю достижений.");
    }
}
