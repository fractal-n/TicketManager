using Microsoft.EntityFrameworkCore;
using TicketManager.Application.Common;

namespace TicketManager.Infrastructure.Persistence;

internal sealed class UnitOfWork(AppDbContext db) : IUnitOfWork
{
    public async Task SaveChangesAsync(CancellationToken ct) => await db.SaveChangesAsync(ct);

    public async Task<T> ExecuteInTransactionAsync<T>(
        Func<CancellationToken, Task<T>> work,
        CancellationToken ct
    )
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        var result = await work(ct);

        await transaction.CommitAsync(ct);

        return result;
    }

    // No try/catch above and no explicit RollbackAsync: disposing an uncommitted EF transaction
    // rolls it back, and `await using` runs that dispose on the exception path. A catch here
    // would duplicate nothing useful.
    //
    // The rollback is load-bearing: Issue.Create can throw after Project.NextIssueKey() already
    // incremented the tracked project, so without it a rejected create consumes an issue key.
    // scripts/verify.ps1 checks the keys either side of a rejected create stay consecutive.
}
