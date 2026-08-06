using Microsoft.AspNetCore.Http;

namespace TicketManager.Infrastructure.Observability;

// The endpoints the compose healthcheck polls rather than real traffic. Both the request log and the
// trace exporter drop them, so the concept is named once here instead of one setup class reaching
// into the other for a predicate that is not really either one's business.
internal static class ProbePaths
{
    internal static bool Matches(PathString path) =>
        path.StartsWithSegments("/health") || path.StartsWithSegments("/alive");
}
