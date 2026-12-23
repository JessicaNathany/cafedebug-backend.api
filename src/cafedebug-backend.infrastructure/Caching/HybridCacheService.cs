using cafedebug.backend.application.Common.Interfaces;
using Microsoft.Extensions.Caching.Hybrid;

namespace cafedebug_backend.infrastructure.Caching;

/// <summary>
/// HybridCache implementation of <see cref="ICacheService"/> supporting multi-level caching, stampede protection, and tag invalidation.
/// </summary>
public class HybridCacheService(HybridCache hybridCache) : ICacheService
{
    private static readonly TimeSpan DefaultExpiration = TimeSpan.FromMinutes(10);

    public async Task<T?> GetOrCreateAsync<T>(
        string key,
        Func<CancellationToken, Task<T>> factory,
        TimeSpan? expiration = null,
        IReadOnlyCollection<string>? tags = null,
        CancellationToken cancellationToken = default)
    {
        var options = new HybridCacheEntryOptions
        {
            Expiration = expiration ?? DefaultExpiration
        };

        return await hybridCache.GetOrCreateAsync(
            key,
            async ct => await factory(ct).ConfigureAwait(false),
            options,
            tags,
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<T?> GetOrCreateIfFoundAsync<T>(
        string key,
        Func<CancellationToken, Task<T?>> factory,
        TimeSpan? expiration = null,
        IReadOnlyCollection<string>? tags = null,
        CancellationToken cancellationToken = default,
        Func<T, TimeSpan>? lifetime = null) where T : class
    {
        // Share the lookup while caching only values that exist.
        var options = new HybridCacheEntryOptions
        {
            Flags = HybridCacheEntryFlags.DisableLocalCacheWrite | HybridCacheEntryFlags.DisableDistributedCacheWrite
        };

        return await hybridCache.GetOrCreateAsync<T?>(
            key,
            async ct =>
            {
                var value = await factory(ct).ConfigureAwait(false);
                if (value is not null)
                {
                    var duration = lifetime?.Invoke(value) ?? expiration ?? DefaultExpiration;
                    if (duration > TimeSpan.Zero)
                        await SetAsync(key, value, duration, tags, ct).ConfigureAwait(false);
                }

                return value;
            },
            options,
            tags,
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<T?> GetAsync<T>(string key, CancellationToken cancellationToken = default)
    {
        var options = new HybridCacheEntryOptions
        {
            Flags = HybridCacheEntryFlags.DisableUnderlyingData
        };

        return await hybridCache.GetOrCreateAsync<T?>(
            key,
            _ => ValueTask.FromResult<T?>(default),
            options,
            cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    public async Task SetAsync<T>(
        string key,
        T value,
        TimeSpan? expiration = null,
        IReadOnlyCollection<string>? tags = null,
        CancellationToken cancellationToken = default)
    {
        var options = new HybridCacheEntryOptions
        {
            Expiration = expiration ?? DefaultExpiration
        };

        await hybridCache.SetAsync(
            key,
            value,
            options,
            tags,
            cancellationToken).ConfigureAwait(false);
    }

    public async Task RemoveAsync(string key, CancellationToken cancellationToken = default)
    {
        await hybridCache.RemoveAsync(key, cancellationToken).ConfigureAwait(false);
    }

    public async Task RemoveByTagAsync(string tag, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(tag))
            return;

        await hybridCache.RemoveByTagAsync(tag, cancellationToken).ConfigureAwait(false);
    }
}
