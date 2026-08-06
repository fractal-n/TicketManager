using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TicketManager.Infrastructure.Health;
using TicketManager.Infrastructure.Persistence;
using TicketManager.Infrastructure.Security;

namespace TicketManager.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddPersistence(
        this IServiceCollection services,
        IConfiguration configuration
    )
    {
        var connectionString =
            configuration.GetConnectionString("Default")
            ?? throw new InvalidOperationException(
                "ConnectionStrings:Default is not configured. Compose supplies it for the container; "
                    + "appsettings.Development.json supplies the host-side value dotnet ef uses."
            );

        services.AddDbContext<AppDbContext>(options => options.UseNpgsql(connectionString));

        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<PasswordHasher>();
        services.AddScoped<DatabaseSeeder>();

        // The three checks docs/ops-runbook.md publishes. They exist only where a database does, so
        // a host configured without one reports an empty `checks` object rather than Unhealthy.
        services
            .AddHealthChecks()
            .AddCheck<DatabaseHealthCheck>("database")
            .AddCheck<MigrationsHealthCheck>("migrations")
            .AddCheck<SeedHealthCheck>("seed");

        return services;
    }
}
