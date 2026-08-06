using System.Reflection;

namespace TicketManager.Domain.Tests;

// Project references make it impossible for Domain to see the layers above it, but nothing stops a
// PackageReference being added here — that compiles cleanly. These two tests cover the half of hard
// rules 2 and 4 the compiler cannot.
public class DomainLayerTests
{
    private static readonly Assembly DomainAssembly = Assembly.Load("TicketManager.Domain");

    private static readonly string[] ForbiddenReferencePrefixes =
    [
        "Microsoft.AspNetCore",
        "Microsoft.EntityFrameworkCore",
        "Microsoft.Extensions",
        "Npgsql",
        "Serilog",
    ];

    [Fact]
    public void Domain_TakesNoDependencyOnAnOuterLayer()
    {
        // GetReferencedAssemblies lists what the compiled IL actually binds to, so a referenced but
        // unused package does not trip this. That is the right granularity: the rule is about what
        // Domain *contains*, not what its project file happens to mention.
        var offenders = DomainAssembly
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

    [Fact]
    public void Domain_ExposesNoAwaitableMethod()
    {
        var offenders = DomainAssembly
            .GetTypes()
            .SelectMany(type =>
                type.GetMethods(
                    BindingFlags.Public
                        | BindingFlags.NonPublic
                        | BindingFlags.Instance
                        | BindingFlags.Static
                        | BindingFlags.DeclaredOnly
                )
            )
            .Where(method => IsAwaitable(method.ReturnType))
            .Select(method => $"{method.DeclaringType!.Name}.{method.Name}")
            .ToList();

        offenders.ShouldBeEmpty();
    }

    private static bool IsAwaitable(Type returnType) =>
        typeof(Task).IsAssignableFrom(returnType)
        || returnType == typeof(ValueTask)
        || (
            returnType.IsGenericType && returnType.GetGenericTypeDefinition() == typeof(ValueTask<>)
        );
}
