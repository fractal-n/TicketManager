using System.Text;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using TicketManager.Application.Auth;
using TicketManager.Domain.Users;

namespace TicketManager.Infrastructure.Security;

// HS256, self-issued. docs/architecture.md rules out RSA/JWKS deliberately: the API is its own
// issuer, so there is no key to distribute and no discovery document to configure.
internal sealed class JwtAccessTokenIssuer(JwtOptions options, TimeProvider clock)
    : IAccessTokenIssuer
{
    private static readonly JsonWebTokenHandler Handler = new();

    private readonly SigningCredentials _credentials = new(
        new SymmetricSecurityKey(Encoding.UTF8.GetBytes(options.SigningKey)),
        SecurityAlgorithms.HmacSha256
    );

    public AccessToken Issue(User user)
    {
        var issuedAt = clock.GetUtcNow();
        var expiresAt = issuedAt + options.AccessTokenLifetime;

        // iat and nbf are set rather than left to the handler, which would default them from
        // DateTime.UtcNow - giving a token whose expiry comes from the injected clock and whose
        // other timestamps do not.
        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = options.Issuer,
            Audience = options.Audience,
            IssuedAt = issuedAt.UtcDateTime,
            NotBefore = issuedAt.UtcDateTime,
            Expires = expiresAt.UtcDateTime,
            SigningCredentials = _credentials,
            Claims = new Dictionary<string, object>
            {
                // The claim every endpoint reads the actor id from. JwtBearer is configured with
                // MapInboundClaims = false so it survives to the ClaimsPrincipal under this name.
                [JwtRegisteredClaimNames.Sub] = user.Id.ToString(),
                [JwtRegisteredClaimNames.Email] = user.Email,
                [JwtRegisteredClaimNames.Name] = user.DisplayName,
            },
        };

        return new AccessToken(Handler.CreateToken(descriptor), expiresAt);
    }
}
