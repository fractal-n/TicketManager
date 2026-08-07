using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using TicketManager.Infrastructure.Persistence;

namespace TicketManager.Infrastructure.Health;

internal sealed class SeedHealthCheck(AppDbContext db) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            // Counted live, not cached from boot, so a wiped table shows up here rather than the
            // check reporting what was true an hour ago.
            var users = await db.Users.CountAsync(cancellationToken);
            var issues = await db.Issues.CountAsync(cancellationToken);

            var detail = $"{users} users, {issues} issues";

            return users == 0
                ? HealthCheckResult.Unhealthy(detail)
                : HealthCheckResult.Healthy(detail);
        }
        catch (DbException exception)
        {
            // See DatabaseHealthCheck: a down database must degrade the same way in all three checks.
            return HealthCheckResult.Unhealthy(exception.Message, exception);
        }
    }
}
