using System.Text.Json;
using System.Runtime.InteropServices;
namespace NingLauncher.Services;
public static class JavaRuntimeManager
{
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(45) };
    public static async Task<string> EnsureAsync(Instance instance, Config cfg, CancellationToken ct = default)
    {
        int major = VersionJava.RequiredMajor(instance) ?? JavaFinder.RequiredMajor(instance.McVersion);
        string? found = await Task.Run(() => JavaFinder.Resolve(instance, cfg, major, out _), ct);
        if (!string.IsNullOrWhiteSpace(found) && (await Task.Run(() => JavaFinder.Probe(found), ct))?.Major == major)
        { instance.JavaPath = found; InstanceStore.SaveManifest(instance); cfg.Save(); return found; }
        await Gate.WaitAsync(ct);
        try
        {
            string arch = RuntimeInformation.OSArchitecture == Architecture.Arm64 ? "aarch64" : "x64";
            string cache = Path.Combine(Paths.SharedRuntime, $"temurin-{major}-{arch}");
            string? existing = FindJava(cache);
            if (existing != null && (await Task.Run(() => JavaFinder.Probe(existing), ct))?.Major == major) return Save(existing);
            string url = $"https://api.adoptium.net/v3/assets/latest/{major}/hotspot?architecture={arch}&image_type=jre&os=windows&vendor=eclipse";
            using var response = await Http.GetAsync(url, ct); response.EnsureSuccessStatusCode();
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            if (json.RootElement.GetArrayLength() == 0) throw new IOException($"Temurin Java {major} для Windows {arch} не найдена. Укажите Java вручную.");
            var package = json.RootElement[0].GetProperty("binary").GetProperty("package");
            string download = package.GetProperty("link").GetString()!;
            if (!download.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) throw new IOException("Небезопасный URL Java");
            string stage = cache + ".stage-" + Guid.NewGuid().ToString("N");
            string zip = stage + ".zip";
            try
            {
                await DownloadManager.Shared.DownloadAsync(download, zip, "Java Temurin", ct, package.GetProperty("checksum").GetString());
                await Task.Run(() => SafeFiles.ExtractZip(zip, stage, ct: ct), ct);
                string exe = FindJava(stage) ?? throw new IOException("В архиве отсутствует java.exe");
                if (await Task.Run(() => JavaFinder.Probe(exe), ct) is not { } probe || probe.Major != major)
                    throw new IOException("Проверка установленной Java не пройдена");
                string relative = Path.GetRelativePath(stage, exe);
                SafeFiles.RejectLinks(cache);
                if (Directory.Exists(cache)) Directory.Move(cache, cache + ".old-" + Guid.NewGuid().ToString("N"));
                Directory.Move(stage, cache);
                return Save(Path.Combine(cache, relative));
            }
            finally { if (File.Exists(zip)) File.Delete(zip); if (Directory.Exists(stage)) Directory.Delete(stage, true); }
        }
        finally { Gate.Release(); }
        string Save(string path) { instance.JavaPath = path; InstanceStore.SaveManifest(instance); cfg.Save(); return path; }
    }
    private static string? FindJava(string root) => SafeFiles.Files(root).FirstOrDefault(f => Path.GetFileName(f).Equals("java.exe", StringComparison.OrdinalIgnoreCase));
}
