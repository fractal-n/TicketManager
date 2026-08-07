using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using TicketManager.Infrastructure.Persistence;

namespace TicketManager.Infrastructure.Health;

internal sealed class MigrationsHealthCheck(AppDbContext db) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            var pending = (await db.Database.GetPendingMigrationsAsync(cancellationToken)).ToList();

            if (pending.Count > 0)
            {
                return HealthCheckResult.Unhealthy($"Pending: {string.Join(", ", pending)}");
            }

            var applied = await db.Database.GetAppliedMigrationsAsync(cancellationToken);

            return HealthCheckResult.Healthy($"Current: {applied.LastOrDefault() ?? "(none)"}");
        }
        catch (DbException exception)
        {
            // Same reason as DatabaseHealthCheck: all three checks must swallow a down database
            // identically, or an outage floods the log through whichever one forgot to.
            return HealthCheckResult.Unhealthy(exception.Message, exception);
        }
    }
}
