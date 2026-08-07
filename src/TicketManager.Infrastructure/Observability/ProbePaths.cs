using Microsoft.AspNetCore.Http;

namespace TicketManager.Infrastructure.Observability;

// Compose healthcheck endpoints and SPA assets, not real traffic - named once so the request log and
// trace exporter share one predicate instead of reaching into each other. /assets is here for the
// same reason as the other two: one page load fires a dozen of them, and they would bury the request
// this repository's diagnostic loop is actually looking for. -> docs/ops-runbook.md.
internal static class ProbePaths
{
    internal static bool Matches(PathString path) =>
        path.StartsWithSegments("/health")
        || path.StartsWithSegments("/alive")
        || path.StartsWithSegments("/assets");
}
