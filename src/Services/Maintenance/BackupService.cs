namespace NingLauncher.Services;
public static class BackupService
{
    private sealed class BatchState { public HashSet<string> Saved { get; } = new(StringComparer.OrdinalIgnoreCase); }
    private static readonly AsyncLocal<BatchState?> Current = new();
    private sealed class BatchScope(BatchState? previous) : IDisposable { public void Dispose() => Current.Value = previous; }
    public static IDisposable BeginBatch()
    {
        var previous = Current.Value; Current.Value ??= new BatchState(); return new BatchScope(previous);
    }
    public static Config? Settings { get; set; }
    public static Func<bool>? GameRunning { get; set; }
    public static string Root(Instance instance) => SafeFiles.Under(Path.Combine(Paths.AppDir, "backups", "instances"), instance.Id);
    public static async Task<string> CreateAsync(Instance instance, CancellationToken ct = default)
    {
        if (GameRunning?.Invoke() == true) throw new InvalidOperationException("Закройте игру перед созданием снимка.");
        string snapshot = await SnapshotStore.CreateAsync(instance.Dir, Root(instance), Settings?.BackupRetention ?? 5, ct);
        Current.Value?.Saved.Add(instance.Dir);
        return snapshot;
    }
    public static async Task BeforeModChangeAsync(Instance instance, CancellationToken ct)
    {
        if (GameRunning?.Invoke() == true) throw new InvalidOperationException("Закройте игру перед изменением модов.");
        if (Settings?.BackupBeforeModUpdate != false && Current.Value?.Saved.Contains(instance.Dir) != true) await CreateAsync(instance, ct);
    }
}
