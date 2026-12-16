using System.Collections.Concurrent;

namespace Aibou.Content;

internal sealed class ContentLoadCoordinator
{
    internal async Task<AssetHandle<T>> JoinAsync<T>(
        string uri,
        ConcurrentDictionary<string, Lazy<Task<AssetHandle<T>>>> flights,
        ConcurrentDictionary<string, AssetHandle<T>> cache,
        ConcurrentDictionary<uint, AssetSlot<T>> slots,
        Func<string, Task<AssetHandle<T>>> load,
        Action cacheHit,
        Action shared,
        Action cancelled,
        CancellationToken cancellationToken)
    {
        async Task<AssetHandle<T>> LoadOnceAsync()
        {
            try
            {
                if (cache.TryGetValue(uri, out var handle) && slots.ContainsKey(handle.Id))
                {
                    cacheHit();
                    return handle;
                }
                return await load(uri).ConfigureAwait(false);
            }
            finally { flights.TryRemove(uri, out _); }
        }

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var candidate = new Lazy<Task<AssetHandle<T>>>(LoadOnceAsync);
            var flight = flights.GetOrAdd(uri, candidate);
            if (!ReferenceEquals(flight, candidate))
            {
                shared();
            }

            return await flight.Value.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            cancelled();
            throw;
        }
    }
}
