using System.Text.Json;
namespace NingLauncher.Services;
public static class ConfigBackupService
{
    private static readonly object Sync = new();
    private static Task _pending = Task.CompletedTask;
    private static string? _last;
    public static string Root => Path.Combine(Paths.AppDir, "backups", "config");
    public static string[] List() => Directory.Exists(Root) ? Directory.GetFiles(Root, "*.json").OrderByDescending(Path.GetFileName).ToArray() : Array.Empty<string>();
    public static void Queue(string json, int keep)
    {
        lock (Sync)
        {
            if (_last == json) return;
            _last = json;
            _pending = _pending.ContinueWith(_ =>
            {
                try
                {
                    using var check = JsonDocument.Parse(json);
                    SafeFiles.RejectLinks(Root); Directory.CreateDirectory(Root);
                    string file = Path.Combine(Root, DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fffffff") + ".json");
                    File.WriteAllText(file + ".tmp", json); File.Move(file + ".tmp", file);
                    foreach (var old in List().Skip(Math.Clamp(keep, 2, 100))) File.Delete(old);
                }
                catch (Exception ex) { Log.Info("[Backup] Конфигурация: " + ex.Message); }
            }, TaskScheduler.Default);
        }
    }
    public static Task WaitForIdleAsync() { lock (Sync) return _pending; }
    public static async Task RestoreAsync(string file, Config target)
    {
        Task pending; lock (Sync) pending = _pending; await pending;
        if (!List().Contains(file, StringComparer.OrdinalIgnoreCase)) throw new IOException("Неизвестная копия");
        SafeFiles.RejectLinks(file);
        var restored = JsonSerializer.Deserialize<Config>(await File.ReadAllTextAsync(file), new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? throw new IOException("Пустой config.json");
        // Never roll back credentials or instance lists while their live UI references are in use.
        foreach (var property in typeof(Config).GetProperties().Where(p => p.CanWrite && p.Name is not
            ("Accounts" or "Session" or "ActiveAccount" or "Instances" or "ActiveInstance" or "Profiles" or "ActiveProfile" or "ClientId")))
            property.SetValue(target, property.GetValue(restored));
        target.Save();
    }
}
