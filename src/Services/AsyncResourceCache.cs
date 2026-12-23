namespace NingLauncher.Services;

/// <summary>Shares in-flight loads; retains only successful results in a bounded LRU.</summary>
internal sealed class AsyncResourceCache<TKey, TValue> where TKey : notnull where TValue : class
{
    private readonly object _gate = new();
    private readonly int _capacity;
    private readonly Dictionary<TKey, Task<TValue?>> _pending = new();
    private readonly Dictionary<TKey, LinkedListNode<(TKey Key, TValue Value)>> _completed = new();
    private readonly LinkedList<(TKey Key, TValue Value)> _lru = new();

    public AsyncResourceCache(int capacity)
    {
        if (capacity < 1) throw new ArgumentOutOfRangeException(nameof(capacity));
        _capacity = capacity;
    }

    public Task<TValue?> GetAsync(TKey key, Func<Task<TValue?>> load)
    {
        TaskCompletionSource<TValue?> completion;
        lock (_gate)
        {
            if (_completed.TryGetValue(key, out var node))
            {
                _lru.Remove(node);
                _lru.AddLast(node);
                return Task.FromResult<TValue?>(node.Value.Value);
            }
            if (_pending.TryGetValue(key, out var pending)) return pending;
            completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _pending.Add(key, completion.Task);
        }
        // Publish before invoking the loader: even synchronous failures are retryable.
        _ = LoadAsync(key, load, completion);
        return completion.Task;
    }

    private async Task LoadAsync(TKey key, Func<Task<TValue?>> load, TaskCompletionSource<TValue?> completion)
    {
        TValue? value = null;
        try { value = await load().ConfigureAwait(false); }
        catch { /* Optional resources must not prevent a page from opening. */ }

        lock (_gate)
        {
            _pending.Remove(key);
            if (value != null)
            {
                var node = _lru.AddLast((key, value));
                _completed.Add(key, node);
                if (_completed.Count > _capacity)
                {
                    _completed.Remove(_lru.First!.Value.Key);
                    _lru.RemoveFirst();
                }
            }
            completion.SetResult(value);
        }
    }
}
