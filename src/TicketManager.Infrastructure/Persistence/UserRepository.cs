using Microsoft.EntityFrameworkCore;
using TicketManager.Application.Users;
using TicketManager.Domain.Users;

namespace TicketManager.Infrastructure.Persistence;

internal sealed class UserRepository(AppDbContext db) : IUserRepository
{
    public async Task<User?> GetByEmailAsync(string email, CancellationToken ct)
    {
        // Normalised here, in C#, never in the predicate. User.Create already stores trimmed
        // lower-invariant, so the column needs no function applied to it - and a ToLower() inside a
        // Where is the EF translation failure docs/ops-runbook.md names as the classic. It would
        // also discard the unique index on email.
        var normalised = email.Trim().ToLowerInvariant();

        return await db
            .Users.AsNoTracking()
            .FirstOrDefaultAsync(user => user.Email == normalised, ct);
    }

    public async Task<IReadOnlyList<User>> ListAsync(CancellationToken ct) =>
        await db
            .Users.AsNoTracking()
            .OrderBy(user => user.DisplayName)
            // Unique tiebreaker - display name is not unique, and an order that is not total is the
            // paging bug no mocked repository can reveal.
            .ThenBy(user => user.Id)
            .ToListAsync(ct);
}
