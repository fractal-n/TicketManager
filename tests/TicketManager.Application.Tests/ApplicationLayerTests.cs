using System.Reflection;

namespace TicketManager.Application.Tests;

// Application is allowed to log, so Microsoft.Extensions.* is not forbidden here — unlike in
// Domain.Tests. What it may never hold is an EF type or an HTTP concern, and only this test enforces
// that; the compiler is happy either way.
public class ApplicationLayerTests
{
    private static readonly Assembly ApplicationAssembly = Assembly.Load(
        "TicketManager.Application"
    );

    private static readonly string[] ForbiddenReferencePrefixes =
    [
        "Microsoft.AspNetCore",
        "Microsoft.EntityFrameworkCore",
        "Npgsql",
    ];

    [Fact]
    public void Application_TakesNoDependencyOnEfCoreOrHttp()
    {
        var offenders = ApplicationAssembly
            .GetReferencedAssemblies()
            .Select(assembly => assembly.Name)
            .Where(name =>
                name is not null
                && ForbiddenReferencePrefixes.Any(prefix =>
                    name.StartsWith(prefix, StringComparison.Ordinal)
                )
            )
            .ToList();

        offenders.ShouldBeEmpty();
    }
}
