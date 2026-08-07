using System.Diagnostics;
using Microsoft.Extensions.Logging;
using TicketManager.Application.Common;

namespace TicketManager.Application.Users;

public sealed class UserService(IUserRepository users, ILogger<UserService> logger)
{
    public async Task<PagedResponse<UserResponse>> ListAsync(CancellationToken ct)
    {
        var started = Stopwatch.GetTimestamp();
        var items = (await users.ListAsync(ct)).Select(UserResponse.From).ToList();

        logger.LogInformation(
            "Listed {UserCount} users, ElapsedMs: {ElapsedMs}",
            items.Count,
            Stopwatch.GetElapsedTime(started).TotalMilliseconds
        );

        // Enveloped even though nothing pages this - the envelope is unconditional across list
        // responses. -> docs/architecture.md.
        return new PagedResponse<UserResponse>(items, 1, items.Count, items.Count);
    }
}
