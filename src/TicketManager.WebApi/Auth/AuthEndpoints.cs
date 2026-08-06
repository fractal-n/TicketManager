using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using TicketManager.Application.Auth;
using TicketManager.Application.Users;
using TicketManager.Infrastructure.Persistence;

namespace TicketManager.WebApi.Auth;

public static class AuthEndpoints
{
    public static RouteGroupBuilder MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/auth").WithTags("Auth");

        group.MapPost("login", LoginAsync).AllowAnonymous();
        group.MapGet("me", Me);

        return group;
    }

    /// <summary>
    /// Registers <c>GET /api/v1/auth/dev-token</c>. Call this only inside an IsDevelopment() check:
    /// outside Development the route must not exist at all, so an unauthenticated caller gets a 404
    /// rather than a 403. Absent beats forbidden - there is no code path left to misconfigure.
    /// </summary>
    public static void MapDevTokenEndpoint(this RouteGroupBuilder group) =>
        group.MapGet("dev-token", DevTokenAsync).AllowAnonymous();

    /// <summary>Exchanges seeded credentials for a bearer token.</summary>
    private static async Task<Results<Ok<AuthResponse>, UnauthorizedHttpResult>> LoginAsync(
        LoginRequest request,
        AuthService auth,
        CancellationToken ct
    )
    {
        var result = await auth.LoginAsync(request, ct);

        // One outcome for every way login can fail. AuthService already logged which one it was.
        return result is null ? TypedResults.Unauthorized() : TypedResults.Ok(result);
    }

    /// <summary>Returns the authenticated caller, read from the token rather than the database.</summary>
    private static Ok<UserResponse> Me(ClaimsPrincipal principal) =>
        TypedResults.Ok(
            new UserResponse(principal.UserId(), principal.Email(), principal.DisplayName())
        );

    /// <summary>
    /// Mints a token for a seeded user with no credentials. Development only. <c>?email=</c> selects
    /// a user other than the seeded admin, which is how assignment and reporter-versus-assignee
    /// behaviour becomes demonstrable from one machine.
    /// </summary>
    private static async Task<Results<Ok<AuthResponse>, NotFound>> DevTokenAsync(
        string? email,
        AuthService auth,
        CancellationToken ct
    )
    {
        // IsNullOrWhiteSpace rather than ??, so a bare `?email=` means the same as no ?email= at all
        // instead of looking up the empty string and 404ing.
        var target = string.IsNullOrWhiteSpace(email) ? SeedUsers.AdminEmail : email;
        var result = await auth.IssueDevTokenAsync(target, ct);

        // 404 rather than 401: the caller asked for a user that is not there, and this route never
        // authenticates anyone in the first place.
        return result is null ? TypedResults.NotFound() : TypedResults.Ok(result);
    }
}
