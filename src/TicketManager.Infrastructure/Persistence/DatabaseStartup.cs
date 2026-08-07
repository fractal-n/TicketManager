using System.Data.Common;
using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace TicketManager.Infrastructure.Persistence;

// Stages two-to-four of the boot sequence (docs/ops-runbook.md). Runs to completion before the
// server listens, so a failure here means no request was ever served against a half-built schema.
public static class DatabaseStartup
{
    private const int MaxConnectionAttempts = 10;
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(2);

    // Returns false on failure (caller exits non-zero) rather than rethrowing: the catch below
    // already logs the exception with its stage name.
    public static async Task<bool> TryRunAsync(IServiceProvider services, CancellationToken ct)
    {
        await using var scope = services.CreateAsyncScope();
        var logger = scope
            .ServiceProvider.GetRequiredService<ILoggerFactory>()
            .CreateLogger(typeof(DatabaseStartup));

        var stage = "Database reachable";

        try
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await ConnectAsync(db, logger, ct);

            stage = "Migrations applied";
            await MigrateAsync(db, logger, ct);

            stage = "Seed complete";
            await SeedAsync(scope.ServiceProvider, logger, ct);

            return true;
        }
        catch (Exception exception)
        {
            // Logged exactly once, here (docs/coding-standards.md); the stage name is the diagnostic.
            logger.LogCritical(exception, "Startup failed at stage {Stage}", stage);
            return false;
        }
    }

    private static async Task ConnectAsync(AppDbContext db, ILogger logger, CancellationToken ct)
    {
        var started = Stopwatch.GetTimestamp();
        var connection = db.Database.GetDbConnection();

        // depends_on: service_healthy already gates on pg_isready; this loop covers the window
        // where Postgres accepts connections but hasn't finished recovery. Last failure becomes
        // the inner exception below.
        Exception? lastFailure = null;

        for (var attempt = 1; attempt <= MaxConnectionAttempts; attempt++)
        {
            try
            {
                if (await db.Database.CanConnectAsync(ct))
                {
                    logger.LogInformation(
                        "Database reachable: {Database} on {Host} after {Attempts} attempt(s), "
                            + "ElapsedMs: {ElapsedMs}",
                        connection.Database,
                        connection.DataSource,
                        attempt,
                        Stopwatch.GetElapsedTime(started).TotalMilliseconds
                    );
                    return;
                }
            }
            catch (DbException exception)
            {
                lastFailure = exception;
            }

            // Not after the final attempt: the answer is already known, and sleeping on it only
            // delays the line that says which stage failed.
            if (attempt < MaxConnectionAttempts)
            {
                await Task.Delay(RetryDelay, ct);
            }
        }

        throw new InvalidOperationException(
            $"Database {connection.Database} on {connection.DataSource} did not answer after "
                + $"{MaxConnectionAttempts} attempts.",
            lastFailure
        );
    }

    private static async Task MigrateAsync(AppDbContext db, ILogger logger, CancellationToken ct)
    {
        var started = Stopwatch.GetTimestamp();
        var pending = (await db.Database.GetPendingMigrationsAsync(ct)).ToList();

        if (pending.Count == 0)
        {
            var applied = await db.Database.GetAppliedMigrationsAsync(ct);

            logger.LogInformation(
                "Migrations applied: already current at {CurrentMigration}, ElapsedMs: {ElapsedMs}",
                applied.LastOrDefault() ?? "(none)",
                Stopwatch.GetElapsedTime(started).TotalMilliseconds
            );
            return;
        }

        // Applied one at a time, not via a single MigrateAsync call, so a failure names the
        // migration (docs/ops-runbook.md).
        var migrator = db.Database.GetService<IMigrator>();

        foreach (var migration in pending)
        {
            try
            {
                await migrator.MigrateAsync(migration, ct);
            }
            catch (Exception exception)
            {
                throw new InvalidOperationException(
                    $"Migration {migration} would not apply.",
                    exception
                );
            }
        }

        logger.LogInformation(
            "Migrations applied: {Migrations}, ElapsedMs: {ElapsedMs}",
            pending,
            Stopwatch.GetElapsedTime(started).TotalMilliseconds
        );
    }

    private static async Task SeedAsync(
        IServiceProvider scoped,
        ILogger logger,
        CancellationToken ct
    )
    {
        var started = Stopwatch.GetTimestamp();
        var summary = await scoped.GetRequiredService<DatabaseSeeder>().SeedAsync(ct);

        logger.LogInformation(
            "Seed complete: {Outcome}, {UserCount} users, project {ProjectKey}, "
                + "{IssueCount} issues, ElapsedMs: {ElapsedMs}",
            summary.AlreadySeeded ? "already seeded" : "seeded",
            summary.UserCount,
            summary.ProjectKey,
            summary.IssueCount,
            Stopwatch.GetElapsedTime(started).TotalMilliseconds
        );
    }
}
