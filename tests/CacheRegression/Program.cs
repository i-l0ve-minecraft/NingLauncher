using NingLauncher.Services;

// No packages, WPF, network requests or application startup.
static void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}
static Task<string?> Value(string? value) => Task.FromResult(value);
var tests = new (string Name, Func<Task> Run)[]
{
    ("Reject invalid capacity", () =>
    {
        try { _ = new AsyncResourceCache<string, string>(0); }
        catch (ArgumentOutOfRangeException) { return Task.CompletedTask; }
        throw new Exception("Zero capacity accepted");
    }),
    ("Reuse successful result", async () =>
    {
        var cache = new AsyncResourceCache<string, string>(2);
        int calls = 0;
        Task<string?> Load() { calls++; return Value("image"); }
        Check(await cache.GetAsync("url", Load) == "image", "First result");
        Check(await cache.GetAsync("url", Load) == "image", "Cached result");
        Check(calls == 1, "Repeated load");
    }),
    ("Share 128 concurrent callers", async () =>
    {
        for (int round = 0; round < 20; round++)
        {
            var cache = new AsyncResourceCache<string, string>(2);
            var release = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
            int calls = 0;
            Task<string?> Load() { Interlocked.Increment(ref calls); return release.Task; }
            var results = new Task<string?>[128];
            await Task.WhenAll(Enumerable.Range(0, results.Length).Select(i => Task.Run(() =>
            {
                results[i] = cache.GetAsync("url", Load);
            })));
            Check(calls == 1, "Duplicate in-flight load");
            Check(results.All(task => ReferenceEquals(task, results[0])), "Different in-flight tasks");
            release.SetResult("image");
            Check((await Task.WhenAll(results)).All(value => value == "image"), "Concurrent results");
        }
    }),
    ("Retry null including synchronous failure", async () =>
    {
        var cache = new AsyncResourceCache<string, string>(2);
        int calls = 0;
        Task<string?> Load() => Value(++calls == 1 ? null : "recovered");
        Check(await cache.GetAsync("url", Load) == null, "First failure");
        Check(await cache.GetAsync("url", Load) == "recovered", "Failure retained");
        Check(calls == 2, "Wrong retry count");
    }),
    ("Retry synchronous exception", async () =>
    {
        var cache = new AsyncResourceCache<string, string>(2);
        Check(await cache.GetAsync("url", () => throw new IOException("decode")) == null, "Exception escaped");
        Check(await cache.GetAsync("url", () => Value("valid")) == "valid", "Exception retained");
    }),
    ("Retry asynchronous exception and cancellation", async () =>
    {
        var cache = new AsyncResourceCache<string, string>(2);
        Check(await cache.GetAsync("url", () => Task.FromException<string?>(new IOException())) == null, "Async exception");
        Check(await cache.GetAsync("url", () => Task.FromCanceled<string?>(new CancellationToken(true))) == null, "Cancellation");
        Check(await cache.GetAsync("url", () => Value("valid")) == "valid", "Retry after cancellation");
    }),
    ("Retry shared asynchronous failure", async () =>
    {
        var cache = new AsyncResourceCache<string, string>(2);
        var release = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = cache.GetAsync("url", () => release.Task);
        var second = cache.GetAsync("url", () => throw new Exception("Duplicate loader"));
        Check(ReferenceEquals(first, second), "Failure not shared");
        release.SetResult(null);
        Check(await first == null && await second == null, "Failure result");
        Check(await cache.GetAsync("url", () => Value("retry")) == "retry", "Shared failure retained");
    }),
    ("Evict least recently used success", async () =>
    {
        var cache = new AsyncResourceCache<string, string>(2);
        await cache.GetAsync("a", () => Value("a"));
        await cache.GetAsync("b", () => Value("b"));
        await cache.GetAsync("a", () => Value("wrong"));
        await cache.GetAsync("c", () => Value("c"));
        Check(await cache.GetAsync("a", () => Value("wrong")) == "a", "Recent result evicted");
        Check(await cache.GetAsync("b", () => Value("reloaded")) == "reloaded", "Old result retained");
    }),
    ("Failures do not evict successes", async () =>
    {
        var cache = new AsyncResourceCache<string, string>(1);
        await cache.GetAsync("good", () => Value("kept"));
        await cache.GetAsync("bad", () => Value(null));
        Check(await cache.GetAsync("good", () => Value("wrong")) == "kept", "Failure evicted a success");
    }),
    ("Do not evict in-flight loads under pressure", async () =>
    {
        var cache = new AsyncResourceCache<string, string>(1);
        var release = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = cache.GetAsync("slow", () => release.Task);
        for (int i = 0; i < 300; i++) await cache.GetAsync(i.ToString(), () => Value("other"));
        var shared = cache.GetAsync("slow", () => throw new Exception("In-flight evicted"));
        Check(ReferenceEquals(pending, shared), "In-flight task changed");
        release.SetResult("done");
        Check(await pending == "done" && await shared == "done", "Completion lost");
    }),
    ("Keep decode widths separate", async () =>
    {
        var cache = new AsyncResourceCache<(string, int), string>(2);
        await cache.GetAsync(("url", 64), () => Value("small"));
        Check(await cache.GetAsync(("url", 256), () => Value("large")) == "large", "Width collision");
        Check(await cache.GetAsync(("url", 64), () => Value("wrong")) == "small", "Small image lost");
    })
};

foreach (var (name, run) in tests)
{
    await run().WaitAsync(TimeSpan.FromSeconds(15));
    Console.WriteLine($"PASS {name}");
}
Console.WriteLine($"{tests.Length}/{tests.Length} cache regressions passed.");
