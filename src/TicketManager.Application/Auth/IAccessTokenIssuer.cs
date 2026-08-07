using TicketManager.Domain.Users;

namespace TicketManager.Application.Auth;

/// <summary>Mints an access token for a user. Implemented by Infrastructure, which owns JWT.</summary>
public interface IAccessTokenIssuer
{
    // Synchronous: signing is CPU-only, no I/O. -> docs/coding-standards.md § Async.
    AccessToken Issue(User user);
}

/// <summary>A minted token and the moment it stops being accepted.</summary>
public sealed record AccessToken(string Value, DateTimeOffset ExpiresAt);
