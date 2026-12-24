using System.Diagnostics;
using System.Net.Http;
using System.Security.Cryptography;

namespace NingLauncher.Services;

public enum DownloadState { Queued, Downloading, Paused, Completed, Cancelled, Failed }
public sealed class DownloadJob
{
    public Guid Id { get; } = Guid.NewGuid();
    public string Name { get; init; } = "";
    public string Category { get; init; } = "";
    public DownloadState State { get; internal set; } = DownloadState.Queued;
    public long Received { get; internal set; }
    public long? Total { get; internal set; }
    public double BytesPerSecond { get; internal set; }
    public string Error { get; internal set; } = "";
    public double Percent => Total > 0 ? Math.Min(100, 100.0 * Received / Total.Value) : 0;
    public string Summary => $"{Category} · {State switch { DownloadState.Queued => "В очереди", DownloadState.Downloading => "Загрузка", DownloadState.Paused => "Пауза", DownloadState.Completed => "Готово", DownloadState.Cancelled => "Отменено", _ => "Ошибка: " + Error }} · {Received / 1048576.0:0.0} МБ · {BytesPerSecond / 1024:0} КБ/с";
    internal readonly CancellationTokenSource Cancellation = new();
    internal volatile bool Paused;
    public bool CanControl => State is DownloadState.Queued or DownloadState.Downloading or DownloadState.Paused;
    public void Pause() { if (CanControl) { Paused = true; State = DownloadState.Paused; BytesPerSecond = 0; } }
    public void Resume() { if (CanControl) { Paused = false; State = DownloadState.Queued; } }
    public void Cancel() { if (CanControl) Cancellation.Cancel(); }
}

/// <summary>One serial worker for all binary downloads. Pause retains the open response;
/// an interrupted connection fails safely and can be retried by the original operation.</summary>
public sealed class DownloadManager
{
    public static DownloadManager Shared { get; } = new();
    private readonly HttpClient _http;
    private readonly SemaphoreSlim _worker = new(1, 1);
    private readonly object _sync = new();
    private readonly List<DownloadJob> _jobs = new();
    private long _limit;
    public long BytesPerSecondLimit { get => Interlocked.Read(ref _limit); set => Interlocked.Exchange(ref _limit, Math.Max(0, value)); }
    public bool IsBusy => Snapshot().Any(j => j.CanControl);
    public DownloadManager(HttpClient? http = null)
    {
        _http = http ?? new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        if (!_http.DefaultRequestHeaders.UserAgent.Any()) _http.DefaultRequestHeaders.UserAgent.ParseAdd("NingLauncher/3.7.0");
    }
    public DownloadJob[] Snapshot() { lock (_sync) return _jobs.ToArray(); }
    public async Task DownloadAsync(string url, string destination, string category, CancellationToken ct = default,
        string? hash = null, string algorithm = "SHA256", long maxBytes = 2L * 1024 * 1024 * 1024,
        IProgress<double>? progress = null)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != "https" && uri.Scheme != "http")
            throw new ArgumentException("Нужна HTTP(S) ссылка");
        var job = new DownloadJob { Name = Path.GetFileName(destination), Category = category };
        lock (_sync) { _jobs.RemoveAll(j => !j.CanControl && _jobs.Count > 200); _jobs.Add(job); }
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, job.Cancellation.Token);
        var token = linked.Token;
        string tmp = destination + "." + job.Id.ToString("N") + ".part";
        bool held = false;
        try
        {
            await _worker.WaitAsync(token).ConfigureAwait(false); held = true;
            await WaitPause(job, token).ConfigureAwait(false);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(60));
            using var response = await _http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
            timeout.CancelAfter(Timeout.InfiniteTimeSpan); // Header timeout must not cancel a long transfer or pause.
            response.EnsureSuccessStatusCode();
            job.Total = response.Content.Headers.ContentLength;
            if (job.Total > maxBytes) throw new IOException("Файл превышает допустимый размер");
            SafeFiles.RejectLinks(destination);
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(destination))!);
            await using (var input = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false))
            await using (var output = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, true))
            {
                var buffer = new byte[65536];
                var clock = Stopwatch.StartNew(); long windowBytes = 0;
                while (true)
                {
                    await WaitPause(job, token).ConfigureAwait(false);
                    using var readTimeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                    readTimeout.CancelAfter(TimeSpan.FromSeconds(60));
                    int n = await input.ReadAsync(buffer, readTimeout.Token).ConfigureAwait(false);
                    if (n == 0) break;
                    if (job.Received + n > maxBytes) throw new IOException("Файл превышает допустимый размер");
                    await output.WriteAsync(buffer.AsMemory(0, n), token).ConfigureAwait(false);
                    job.Received += n; windowBytes += n;
                    long limit = BytesPerSecondLimit;
                    if (limit > 0)
                    {
                        double delay = windowBytes * 1000.0 / limit - clock.Elapsed.TotalMilliseconds;
                        while (delay > 0)
                        {
                            await Task.Delay((int)Math.Min(delay, 200), token).ConfigureAwait(false);
                            if (BytesPerSecondLimit != limit) break;
                            delay = windowBytes * 1000.0 / limit - clock.Elapsed.TotalMilliseconds;
                        }
                    }
                    job.BytesPerSecond = windowBytes / Math.Max(.001, clock.Elapsed.TotalSeconds);
                    progress?.Report(job.Percent / 100);
                    if (clock.Elapsed.TotalSeconds >= 1) { clock.Restart(); windowBytes = 0; }
                }
            }
            token.ThrowIfCancellationRequested();
            if (job.Total.HasValue && job.Total != job.Received) throw new IOException("Неполная загрузка");
            if (!string.IsNullOrWhiteSpace(hash) && !await FileHashes.MatchesAsync(tmp, hash, algorithm, token).ConfigureAwait(false))
                throw new IOException("Контрольная сумма не совпала");
            SafeFiles.RejectLinks(destination);
            File.Move(tmp, destination, true);
            job.State = DownloadState.Completed;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { job.State = DownloadState.Cancelled; throw; }
        catch (Exception ex) { job.Error = ex.Message; job.State = DownloadState.Failed; throw; }
        finally
        {
            job.BytesPerSecond = 0;
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
            if (held) _worker.Release();
        }
    }
    private static async Task WaitPause(DownloadJob job, CancellationToken ct)
    {
        while (job.Paused) { job.State = DownloadState.Paused; await Task.Delay(100, ct).ConfigureAwait(false); }
        ct.ThrowIfCancellationRequested(); job.State = DownloadState.Downloading;
    }
    public async Task<byte[]> GetBytesAsync(string url, string category, CancellationToken ct = default)
    {
        string temp = Path.Combine(Path.GetTempPath(), "ning-" + Guid.NewGuid().ToString("N"));
        try { await DownloadAsync(url, temp, category, ct).ConfigureAwait(false); return await File.ReadAllBytesAsync(temp, ct).ConfigureAwait(false); }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}

public static class FileHashes
{
    public static async Task<bool> MatchesAsync(string file, string expected, string algorithm, CancellationToken ct = default)
    {
        if (!File.Exists(file)) return false;
        await using var stream = File.OpenRead(file);
        byte[] bytes = algorithm.ToUpperInvariant() switch
        {
            "SHA1" => await SHA1.HashDataAsync(stream, ct),
            "SHA256" => await SHA256.HashDataAsync(stream, ct),
            "SHA512" => await SHA512.HashDataAsync(stream, ct),
            _ => throw new ArgumentException("Неизвестный алгоритм хеша")
        };
        return string.Equals(Convert.ToHexString(bytes), expected, StringComparison.OrdinalIgnoreCase);
    }
}
