using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using TicketManager.Application.Auth;
using TicketManager.Application.Users;
using TicketManager.Infrastructure.Persistence;

namespace TicketManager.WebApi.Auth;

// Handlers are internal so the OpenAPI generator can reach them. -> docs/coding-standards.md § Comments.
public static class AuthEndpoints
{
    public static RouteGroupBuilder MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/auth").WithTags("Auth");

        group.MapPost("login", LoginAsync).AllowAnonymous();
        group.MapGet("me", Me);

        return group;
    }

    // Call only inside an IsDevelopment() check: outside Development the route must not exist at all,
    // so an unauthenticated caller gets a 404 rather than a 403 - absent beats forbidden. A //
    // comment, not ///: registration plumbing reaches no consumer of the generated document.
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

        // AuthService already logged which failure this is.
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
        // IsNullOrWhiteSpace, not ??: a bare ?email= must mean the same as omitting it, not an empty-string lookup that 404s.
        var target = string.IsNullOrWhiteSpace(email) ? SeedUsers.AdminEmail : email;
        var result = await auth.IssueDevTokenAsync(target, ct);

        // 404, not 401: this route never authenticates anyone, so a missing user is just not found.
        return result is null ? TypedResults.NotFound() : TypedResults.Ok(result);
    }
}
