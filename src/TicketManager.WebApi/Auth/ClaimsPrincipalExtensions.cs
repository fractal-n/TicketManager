using System.Security.Claims;
using Microsoft.IdentityModel.JsonWebTokens;

namespace TicketManager.WebApi.Auth;

// These names survive only because JwtBearer is registered with MapInboundClaims = false -
// otherwise `sub` arrives remapped to ClaimTypes.NameIdentifier and every method here finds nothing.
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

    // Throws rather than defaulting: a missing claim on a validated token is a defect in issuance.
    private static string Required(ClaimsPrincipal principal, string claim) =>
        principal.FindFirstValue(claim)
        ?? throw new InvalidOperationException(
            $"The authenticated principal carries no '{claim}' claim. Every token this API issues "
                + "has one, so check that JwtBearer is registered with MapInboundClaims = false."
        );
}
