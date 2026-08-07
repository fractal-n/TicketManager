using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using TicketManager.Infrastructure.Persistence;

namespace TicketManager.Infrastructure.Health;

// No description on the healthy path: HealthResponseWriter omits `detail` (docs/ops-runbook.md).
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
            // Returned, not logged: /health reports this, and logging would repeat every 5s while down.
            return HealthCheckResult.Unhealthy(exception.Message, exception);
        }
    }
}
