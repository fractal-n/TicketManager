using Microsoft.AspNetCore.Http;

namespace TicketManager.Infrastructure.Observability;

// Compose healthcheck endpoints, not real traffic - named once so the request log and trace
// exporter share one predicate instead of reaching into each other.
internal static class ProbePaths
{
    internal static bool Matches(PathString path) =>
        path.StartsWithSegments("/health") || path.StartsWithSegments("/alive");
}
