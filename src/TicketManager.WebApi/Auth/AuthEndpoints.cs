using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using TicketManager.Application.Auth;
using TicketManager.Application.Users;
using TicketManager.Infrastructure.Persistence;

namespace TicketManager.WebApi.Auth;

// Handlers are internal rather than private so the OpenAPI generator can reach them; every /// below
// is read by a consumer of the API. -> docs/coding-standards.md § Comments.
public static class AuthEndpoints
{
    public static RouteGroupBuilder MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/auth").WithTags("Auth");

        group.MapPost("login", LoginAsync).AllowAnonymous();
        group.MapGet("me", Me);

        return group;
    }

    // Registers GET /api/v1/auth/dev-token. Call this only inside an IsDevelopment() check: outside
    // Development the route must not exist at all, so an unauthenticated caller gets a 404 rather
    // than a 403. Absent beats forbidden - there is no code path left to misconfigure.
    //
    // A // comment rather than a ///, because registration plumbing reaches no consumer: the
    // generated document describes the route this maps, never the mapping call.
    public static void MapDevTokenEndpoint(this RouteGroupBuilder group) =>
        group.MapGet("dev-token", DevTokenAsync).AllowAnonymous();

    /// <summary>Exchanges credentials for a bearer token.</summary>
    /// <remarks>
    /// The only endpoint under <c>/api/v1</c> that takes no token outside Development, and every other
    /// one needs the token this returns. Send it back as
    /// <c>Authorization: Bearer {accessToken}</c>.
    ///
    /// A wrong password, an unknown email and an incomplete body all answer the same <c>401</c>, so
    /// the response never reveals whether an account exists. Tokens last 8 hours outside Development
    /// and 30 days inside it, and there is no refresh endpoint — log in again.
    /// </remarks>
    internal static async Task<Results<Ok<AuthResponse>, UnauthorizedHttpResult>> LoginAsync(
        LoginRequest request,
        AuthService auth,
        CancellationToken ct
    )
    {
        var result = await auth.LoginAsync(request, ct);

        // One outcome for every way login can fail. AuthService already logged which one it was.
        return result is null ? TypedResults.Unauthorized() : TypedResults.Ok(result);
    }

    /// <summary>Returns the authenticated caller.</summary>
    /// <remarks>
    /// Read from the token's own claims rather than from the database, so it answers "what identity is
    /// this token carrying" — which is the question worth asking when a request is attributed to the
    /// wrong actor. The <c>id</c> here is the one that lands in <c>reporterId</c> on a create and in
    /// <c>actorId</c> on every history entry.
    /// </remarks>
    internal static Ok<UserResponse> Me(ClaimsPrincipal principal) =>
        TypedResults.Ok(
            new UserResponse(principal.UserId(), principal.Email(), principal.DisplayName())
        );

    /// <summary>Mints a token for a seeded user with no credentials. Development only.</summary>
    /// <remarks>
    /// Outside Development this route is not registered at all, so it answers <c>404</c> rather than
    /// refusing the caller — there is no configuration that could turn it on.
    ///
    /// <c>?email=</c> selects a seeded user other than the admin, which is how assignment and
    /// reporter-versus-assignee behaviour becomes demonstrable from one machine. An email that matches
    /// no seeded user is a <c>404</c>; an empty <c>?email=</c> means the same as omitting it.
    /// </remarks>
    /// <param name="email">A seeded user's email. Defaults to the seeded admin.</param>
    internal static async Task<Results<Ok<AuthResponse>, NotFound>> DevTokenAsync(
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
