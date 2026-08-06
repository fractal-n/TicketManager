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
            // Counted live rather than cached from boot, so a wiped table shows up here instead of
            // the check reporting what was true an hour ago. The compose healthcheck runs this every
            // five seconds; two COUNTs against a POC-sized schema is not worth engineering away.
            var users = await db.Users.CountAsync(cancellationToken);
            var issues = await db.Issues.CountAsync(cancellationToken);

            var detail = $"{users} users, {issues} issues";

            return users == 0
                ? HealthCheckResult.Unhealthy(detail)
                : HealthCheckResult.Healthy(detail);
        }
        catch (DbException exception)
        {
            // See DatabaseHealthCheck: a down database must degrade the same way in all three checks,
            // or an outage floods the log through whichever one lets the exception reach the
            // framework's own five-second-interval logging.
            return HealthCheckResult.Unhealthy(exception.Message, exception);
        }
    }
}
