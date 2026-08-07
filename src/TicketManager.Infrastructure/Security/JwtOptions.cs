namespace TicketManager.Infrastructure.Security;

/// <summary>The <c>Jwt</c> configuration section.</summary>
public sealed class JwtOptions
{
    public const string SectionName = "Jwt";

    // HS256 needs a 256-bit key, read as UTF-8 (not base64) so Development's value stays plain text.
    public const int MinimumSigningKeyLength = 32;

    public string SigningKey { get; init; } = string.Empty;

    public string Issuer { get; init; } = string.Empty;

    public string Audience { get; init; } = string.Empty;

    // TimeSpan, not a day count: docs/architecture.md wants 30 days in Development, 8 hours elsewhere.
    public TimeSpan AccessTokenLifetime { get; init; }
}
