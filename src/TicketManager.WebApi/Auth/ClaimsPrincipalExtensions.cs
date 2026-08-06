using System.Security.Claims;
using Microsoft.IdentityModel.JsonWebTokens;

namespace TicketManager.WebApi.Auth;

// Reads the claims JwtAccessTokenIssuer writes. They survive to the principal under these names only
// because JwtBearer is registered with MapInboundClaims = false; with the default on, `sub` arrives
// as ClaimTypes.NameIdentifier and every method here finds nothing.
internal static class ClaimsPrincipalExtensions
{
    internal static Guid UserId(this ClaimsPrincipal principal)
    {
        var value = Required(principal, JwtRegisteredClaimNames.Sub);

        return Guid.TryParse(value, out var id)
            ? id
            : throw new InvalidOperationException($"The 'sub' claim '{value}' is not a user id.");
    }

    internal static string Email(this ClaimsPrincipal principal) =>
        Required(principal, JwtRegisteredClaimNames.Email);

    internal static string DisplayName(this ClaimsPrincipal principal) =>
        Required(principal, JwtRegisteredClaimNames.Name);

    // Throws rather than defaulting. Every caller sits behind the fallback authorization policy, so
    // the token validated against this API's own key - which means a missing claim is a defect in
    // issuance or in the JwtBearer registration, and a 500 naming it beats an endpoint quietly
    // attributing work to Guid.Empty or reporting a blank identity.
    private static string Required(ClaimsPrincipal principal, string claim) =>
        principal.FindFirstValue(claim)
        ?? throw new InvalidOperationException(
            $"The authenticated principal carries no '{claim}' claim. Every token this API issues "
                + "has one, so check that JwtBearer is registered with MapInboundClaims = false."
        );
}
