using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using TicketManager.Infrastructure.Persistence;

namespace TicketManager.Infrastructure.Health;

// No description on the healthy path: HealthResponseWriter omits `detail` when a check has nothing
// to say, which is the shape docs/ops-runbook.md publishes.
internal sealed class DatabaseHealthCheck(AppDbContext db) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            return await db.Database.CanConnectAsync(cancellationToken)
                ? HealthCheckResult.Healthy()
                : HealthCheckResult.Unhealthy("No connection.");
        }
        catch (DbException exception)
        {
            // Returned rather than logged. A failing check is reported through /health, and logging
            // it here would write the same line every five seconds for as long as Postgres is down.
            return HealthCheckResult.Unhealthy(exception.Message, exception);
        }
    }
}
