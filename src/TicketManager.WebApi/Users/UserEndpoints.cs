using Microsoft.AspNetCore.Http.HttpResults;
using TicketManager.Application.Common;
using TicketManager.Application.Users;

namespace TicketManager.WebApi.Users;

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

    /// <summary>Lists every user. Feeds assignment pickers and the Development user switcher.</summary>
    private static async Task<Ok<PagedResponse<UserResponse>>> ListAsync(
        UserService service,
        CancellationToken ct
    ) => TypedResults.Ok(await service.ListAsync(ct));
}
