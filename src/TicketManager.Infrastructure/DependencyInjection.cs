using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using TicketManager.Application.Activities;
using TicketManager.Application.Auth;
using TicketManager.Application.Boards;
using TicketManager.Application.Common;
using TicketManager.Application.Issues;
using TicketManager.Application.Projects;
using TicketManager.Application.Users;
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

        services.TryAddSingleton(TimeProvider.System);
        // TryAdd, and registered by AddAuth too: DatabaseSeeder below needs a hasher, so this method
        // would otherwise depend on AddAuth having been called first without saying so anywhere.
        services.TryAddSingleton<IPasswordHasher, PasswordHasher>();
        services.AddScoped<IUserRepository, UserRepository>();
        services.AddScoped<IIssueRepository, IssueRepository>();
        services.AddScoped<IProjectRepository, ProjectRepository>();
        services.AddScoped<IActivityRepository, ActivityRepository>();
        services.AddScoped<IUnitOfWork, UnitOfWork>();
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

    /// <summary>
    /// The use-case services. Registered by what they are rather than alongside one feature's wiring:
    /// AuthService and UserService lived in AddAuth until issues arrived, and adding IssueService there
    /// would have put the issue tier inside a method named for authentication.
    /// </summary>
    /// <remarks>
    /// Not part of AddPersistence, even though every one of these needs a repository. AddPersistence is
    /// gated on Database:Enabled, and the integration tier boots with it false and resolves these
    /// against mocked repositories - so services registered there would not exist for the tests that
    /// exercise them.
    /// </remarks>
    public static IServiceCollection AddApplicationServices(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<AuthService>();
        services.AddScoped<UserService>();
        services.AddScoped<IssueService>();
        services.AddScoped<BoardService>();

        return services;
    }

    // Deliberately not gated on Database:Enabled, unlike AddPersistence. The integration tier boots
    // this same Program in-process against no database and still has to exercise [Authorize] with a
    // real token, so authentication has to exist wherever the app does.
    public static IServiceCollection AddAuth(
        this IServiceCollection services,
        IConfiguration configuration
    )
    {
        var options =
            configuration.GetSection(JwtOptions.SectionName).Get<JwtOptions>() ?? new JwtOptions();

        if (options.SigningKey.Length < JwtOptions.MinimumSigningKeyLength)
        {
            throw new InvalidOperationException(
                $"Jwt:SigningKey must be at least {JwtOptions.MinimumSigningKeyLength} characters - "
                    + "HS256 requires a 256-bit key. appsettings.Development.json commits a "
                    + "local-only key on purpose (see docs/architecture.md, Auth); any other "
                    + "environment supplies its own through configuration git already excludes."
            );
        }

        services.AddSingleton(options);
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<IPasswordHasher, PasswordHasher>();
        services.AddSingleton<IAccessTokenIssuer, JwtAccessTokenIssuer>();

        services
            .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(jwt =>
            {
                // Left at its default, this rewrites `sub` to ClaimTypes.NameIdentifier. The token
                // still validates, so nothing looks wrong - but principal.FindFirst("sub") returns
                // null and every endpoint that reads the actor id gets nothing.
                jwt.MapInboundClaims = false;

                jwt.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidIssuer = options.Issuer,
                    ValidateAudience = true,
                    ValidAudience = options.Audience,
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = new SymmetricSecurityKey(
                        Encoding.UTF8.GetBytes(options.SigningKey)
                    ),
                    ValidateLifetime = true,
                };
            });

        // Authenticated by default, per docs/architecture.md. A fallback policy rather than a
        // RequireAuthorization() per group, because it makes a *new* endpoint protected until
        // someone opts it out - the safe direction for the mistake to fall. Every carve-out says so
        // explicitly in Program.cs, and there are more of them than architecture.md's list of four:
        // OpenAPI, Scalar and the catch-all that keeps an unknown URL a 404 all need it too.
        services.AddAuthorization(authorization =>
            authorization.FallbackPolicy = new AuthorizationPolicyBuilder()
                .RequireAuthenticatedUser()
                .Build()
        );

        return services;
    }
}
