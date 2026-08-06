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

    // There is no try/catch above and no explicit RollbackAsync, which reads like an omission and is
    // not: disposing an EF transaction that was never committed rolls it back, and `await using` runs
    // that dispose on the exception path. Adding a catch to roll back and rethrow would log or
    // duplicate nothing useful and would double the exit paths.
    //
    // The rollback is load-bearing rather than tidiness. A hierarchy violation throws out of
    // Issue.Create after Project.NextIssueKey() has already incremented the tracked project, so
    // without it a rejected create would consume an issue key. scripts/verify.ps1 probes exactly that
    // by checking the keys either side of a rejected create are consecutive.
}
