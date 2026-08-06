namespace TicketManager.Infrastructure.Security;

/// <summary>The <c>Jwt</c> configuration section.</summary>
public sealed class JwtOptions
{
    public const string SectionName = "Jwt";

    // HS256 needs a 256-bit key, and the key is read as UTF-8 rather than base64 so the committed
    // Development value can say in plain text what it is. Enforced in AddAuth.
    public const int MinimumSigningKeyLength = 32;

    public string SigningKey { get; init; } = string.Empty;

    public string Issuer { get; init; } = string.Empty;

    public string Audience { get; init; } = string.Empty;

    // A TimeSpan rather than a count of days: docs/architecture.md wants 30 days in Development and
    // 8 hours everywhere else, and one key that expresses both beats two keys with different units.
    public TimeSpan AccessTokenLifetime { get; init; }
}
