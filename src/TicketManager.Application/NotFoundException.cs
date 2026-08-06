namespace TicketManager.Application;

/// <summary>
/// Thrown when a use case cannot find something it was asked for. The message names what was missing,
/// and middleware translates it to <c>404 Not Found</c>.
/// </summary>
/// <remarks>
/// Application rather than Domain, unlike <c>DomainException</c>: "no issue has that key" is not an
/// invariant of the issue, it is the absence of one. Domain stays about rules that hold between values
/// it can see.
/// </remarks>
public sealed class NotFoundException(string message) : Exception(message);
