using System.Diagnostics.Metrics;
using cafedebug.backend.application.Common.Interfaces;
using Microsoft.Extensions.Logging;

namespace cafedebug.backend.application.Podcasts.Services;

internal static class EpisodeCache
{
    internal const string Tag = "episodes";
    private static readonly Meter Meter = new("CafeDebug.Podcasts");
    private static readonly Counter<long> Failures = Meter.CreateCounter<long>("episodes.cache.eviction.failures");

    internal static async Task InvalidateAfterCommitAsync(ICacheService cache, ILogger logger)
    {
        const int maxAttempts = 2;
        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(1));
                await cache.RemoveByTagAsync(Tag, timeout.Token).WaitAsync(timeout.Token);
                return;
            }
            catch (Exception ex)
            {
                Failures.Add(1);
                if (attempt == maxAttempts)
                    logger.LogError(ex, "Episode cache eviction failed after commit. Entries may remain stale until expiry.");
                else
                    logger.LogWarning(ex, "Retrying episode cache eviction after commit.");
            }
        }
    }
}
