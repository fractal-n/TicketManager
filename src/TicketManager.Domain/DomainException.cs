namespace TicketManager.Domain;

/// <summary>
/// Thrown when a domain invariant is violated. The message names the values involved, and middleware
/// translates it to <c>409 Conflict</c> — the domain itself knows nothing about HTTP.
/// </summary>
public sealed class DomainException(string message) : Exception(message);
