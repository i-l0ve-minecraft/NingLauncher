namespace NingLauncher.Core.Notifications;

public sealed class ServerPack
{
    public string Id { get; set; } = "ningmine-6";
    public string Name { get; set; } = "NingMine 6";
    public string McVersion { get; set; } = "1.21.1";
    public string Loader { get; set; } = "neoforge";
    public string LoaderVersion { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public string InstallationKey() => $"{Id}|{McVersion}|{Loader}|{LoaderVersion}";
    public void Validate()
    {
        if (!Enabled) throw new InvalidOperationException("Создание серверной сборки отключено администратором.");
        if (string.IsNullOrWhiteSpace(Id) || string.IsNullOrWhiteSpace(Name) || string.IsNullOrWhiteSpace(McVersion)
            || Loader is not ("fabric" or "neoforge" or "vanilla"))
            throw new InvalidOperationException("Администратор ещё не настроил серверную сборку.");
    }
}
public sealed class LauncherNotice
{
    public string Id { get; set; } = "";
    public int Revision { get; set; } = 1;
    public string Title { get; set; } = "Новое уведомление";
    public string Frequency { get; set; } = "once";
    public bool Enabled { get; set; } = true;
    public bool AllowDismiss { get; set; }
    public int Order { get; set; }
    public List<string> Users { get; set; } = new();
    public List<NoticePage> Pages { get; set; } = new();
    public override string ToString() => (Enabled ? "" : "[Выключено] ") + Title;
}
public sealed class NoticePage
{
    public string Title { get; set; } = "";
    public string Text { get; set; } = "";
    public List<NoticeAction> Actions { get; set; } = new();
}
public sealed class NoticeAction
{
    public string Label { get; set; } = "Открыть правила";
    public string Type { get; set; } = "rules";
    public string Value { get; set; } = "";
    public bool IsSafeLink() => Type == "link" && Uri.TryCreate(Value, UriKind.Absolute, out var u)
        && u.Scheme == "https" && !string.IsNullOrWhiteSpace(u.Host) && string.IsNullOrEmpty(u.UserInfo);
}
public sealed class NoticeCatalog
{
    public int Revision { get; set; }
    public ServerPack Pack { get; set; } = new();
    public List<LauncherNotice> Notices { get; set; } = new();
}
public sealed class NoticeFeed
{
    public ServerPack Pack { get; set; } = new();
    public List<LauncherNotice> Notices { get; set; } = new();
}
/// <summary>One ordered snapshot per login; no FirstRunDone dependency, no overlapping modals.</summary>
public sealed class NoticeQueue
{
    private readonly Queue<LauncherNotice> _pending = new();
    public int Count => _pending.Count;
    public LauncherNotice? Current => _pending.TryPeek(out var n) ? n : null;
    public void Replace(IEnumerable<LauncherNotice> notices)
    {
        _pending.Clear();
        foreach (var n in notices.Where(n => n.Enabled && n.Pages is { Count: > 0 })
            .OrderBy(n => n.Order).ThenBy(n => n.Id, StringComparer.Ordinal).DistinctBy(n => n.Id))
            _pending.Enqueue(n);
    }
    public void Advance() { if (_pending.Count > 0) _pending.Dequeue(); }
    public void Clear() => _pending.Clear();
}
