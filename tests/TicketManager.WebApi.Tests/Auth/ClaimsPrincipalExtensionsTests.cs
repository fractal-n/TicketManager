using System.Security.Claims;
using Microsoft.IdentityModel.JsonWebTokens;
using TicketManager.WebApi.Auth;

namespace TicketManager.WebApi.Tests.Auth;

public class ClaimsPrincipalExtensionsTests
{
    private static readonly Guid UserId = new("0199a000-0000-7000-8000-000000000001");

    [Fact]
    public void UserId_ReadsTheSubClaim()
    {
        var principal = PrincipalWith(
            (JwtRegisteredClaimNames.Sub, UserId.ToString()),
            (JwtRegisteredClaimNames.Email, "alice@ticketmanager.local"),
            (JwtRegisteredClaimNames.Name, "Alice Adams")
        );

        principal.UserId().ShouldBe(UserId);
        principal.Email().ShouldBe("alice@ticketmanager.local");
        principal.DisplayName().ShouldBe("Alice Adams");
    }

    [Fact]
    public void UserId_WhenSubIsMappedToNameIdentifier_Throws()
    {
        // Exactly the shape JwtBearer produces with MapInboundClaims left at its default. The token
        // validates, the caller is authenticated, and the actor id is nowhere - so this has to fail
        // loudly rather than hand back Guid.Empty.
        var principal = PrincipalWith((ClaimTypes.NameIdentifier, UserId.ToString()));

        Should.Throw<InvalidOperationException>(() => principal.UserId());
    }

    [Fact]
    public void UserId_WhenSubIsNotAGuid_Throws()
    {
        var principal = PrincipalWith((JwtRegisteredClaimNames.Sub, "not-a-guid"));

        Should.Throw<InvalidOperationException>(() => principal.UserId());
    }

    private static ClaimsPrincipal PrincipalWith(params (string Type, string Value)[] claims) =>
        new(
            new ClaimsIdentity(
                claims.Select(claim => new Claim(claim.Type, claim.Value)),
                "TestAuthentication"
            )
        );
}
