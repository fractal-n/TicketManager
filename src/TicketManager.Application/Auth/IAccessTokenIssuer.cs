using TicketManager.Domain.Users;

namespace TicketManager.Application.Auth;

/// <summary>Mints an access token for a user. Implemented by Infrastructure, which owns JWT.</summary>
public interface IAccessTokenIssuer
{
    // Synchronous, and takes no CancellationToken: signing is CPU work with no I/O, so an async
    // signature here would be the gratuitous async docs/coding-standards.md bans by name.
    AccessToken Issue(User user);
}

/// <summary>A minted token and the moment it stops being accepted.</summary>
public sealed record AccessToken(string Value, DateTimeOffset ExpiresAt);
