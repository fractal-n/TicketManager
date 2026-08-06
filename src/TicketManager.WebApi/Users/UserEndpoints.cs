using Microsoft.AspNetCore.Http.HttpResults;
using TicketManager.Application.Common;
using TicketManager.Application.Users;

namespace TicketManager.WebApi.Users;

// The handler is internal rather than private so the OpenAPI generator can reach it, and its /// is
// read by a consumer of the API. -> docs/coding-standards.md § Comments.
public static class UserEndpoints
{
    public static RouteGroupBuilder MapUserEndpoints(this IEndpointRouteBuilder app)
    {
        // RequireAuthorization is redundant against the fallback policy in AddAuth and is kept as
        // documentation: reading this file alone should say whether the group is protected.
        var group = app.MapGroup("/api/v1/users").WithTags("Users").RequireAuthorization();

        group.MapGet("", ListAsync);

        return group;
    }

    /// <summary>Lists every user.</summary>
    /// <remarks>
    /// The set is whatever the seeder wrote — there is no registration endpoint, so it does not grow.
    /// These are the ids <c>POST /issues/{key}/assign</c> accepts, and the ones an <c>assigneeId</c>,
    /// <c>reporterId</c> or <c>actorId</c> elsewhere resolves to.
    ///
    /// Enveloped like every list response but not actually paged, so <c>page</c> is always <c>1</c>
    /// and <c>totalCount</c> equals the number of items returned. Never carries a password hash.
    /// </remarks>
    internal static async Task<Ok<PagedResponse<UserResponse>>> ListAsync(
        UserService service,
        CancellationToken ct
    ) => TypedResults.Ok(await service.ListAsync(ct));
}
