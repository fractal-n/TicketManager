using System.Data.Common;
using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace TicketManager.Infrastructure.Persistence;

// Stages two to four of the boot sequence in docs/ops-runbook.md: reach the database, apply
// migrations by name, seed. Runs to completion before the server starts listening, so a failure here
// is a container that never accepted a request rather than one serving a half-built schema.
public static class DatabaseStartup
{
    private const int MaxConnectionAttempts = 10;
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(2);

    // Returns false when a stage failed, which the caller turns into a non-zero exit. It does not
    // rethrow: the exception is already logged here with its stage name, and bubbling it would print
    // the same stack a second time.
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
            // Logged exactly once, here, and deliberately not rethrown. The stage name is the whole
            // diagnostic - "how far did it get" - and letting the host bubble the same exception
            // would print the identical stack a second time, which docs/coding-standards.md bans.
            logger.LogCritical(exception, "Startup failed at stage {Stage}", stage);
            return false;
        }
    }

    private static async Task ConnectAsync(AppDbContext db, ILogger logger, CancellationToken ct)
    {
        var started = Stopwatch.GetTimestamp();
        var connection = db.Database.GetDbConnection();

        // depends_on: service_healthy already gates on pg_isready, so this loop is for the window
        // where Postgres accepts connections but has not finished recovery. Nothing is swallowed:
        // the last failure becomes the inner exception, which is where the real cause lives.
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

        // Applied one at a time rather than through a single Database.MigrateAsync call. That is the
        // only way the failure names the migration, and docs/ops-runbook.md is explicit that
        // "migration failed" is not diagnosable while "AddIssueLabels failed" is.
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
