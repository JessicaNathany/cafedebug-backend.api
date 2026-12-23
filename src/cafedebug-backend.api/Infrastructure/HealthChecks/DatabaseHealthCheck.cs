using cafedebug_backend.infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace cafedebug_backend.api.Infrastructure.HealthChecks;

public class DatabaseHealthCheck(CafedebugContext context, ILogger<DatabaseHealthCheck> logger)
    : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext healthContext,
        CancellationToken cancellationToken = default)
    {
        try
        {
            // Probe the mapped columns even on an empty catalog, without materializing rows.
            await context.Episodes.AsNoTracking().Take(0).ToListAsync(cancellationToken);
            await context.Categories.AsNoTracking().Take(0).ToListAsync(cancellationToken);
            await context.Guests.AsNoTracking().Take(0).ToListAsync(cancellationToken);
            await context.EpisodeGuests.AsNoTracking().Take(0).ToListAsync(cancellationToken);

            var cutoverComplete = await context.Database.SqlQueryRaw<int>(
                """
                SELECT (
                    NOT EXISTS (
                        SELECT 1 FROM information_schema.COLUMNS
                        WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'Episode'
                          AND COLUMN_NAME IN ('GuestName', 'GuestAvatarUrl')
                    )
                    AND NOT EXISTS (
                        SELECT 1 FROM information_schema.TABLES
                        WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'GuestImport'
                    )
                    AND EXISTS (
                        SELECT 1 FROM information_schema.STATISTICS
                        WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'Episode' AND INDEX_TYPE = 'FULLTEXT'
                        GROUP BY INDEX_NAME
                        HAVING GROUP_CONCAT(COLUMN_NAME ORDER BY SEQ_IN_INDEX) = 'Title,Description'
                    )
                ) AS `Value`
                """).SingleAsync(cancellationToken);
            if (cutoverComplete != 1)
            {
                logger.LogWarning("Database readiness failed because guest cutover or the episode search index is incomplete");
                return HealthCheckResult.Unhealthy("Catalog schema is not ready");
            }

            return HealthCheckResult.Healthy("Catalog schema is ready");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Database health check failed");

            return HealthCheckResult.Unhealthy("Database readiness check failed");
        }
    }
}
