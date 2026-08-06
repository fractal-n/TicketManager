using TicketManager.Application.Users;

namespace TicketManager.Application.Auth;

/// <summary>Credentials for <c>POST /api/v1/auth/login</c>.</summary>
public sealed record LoginRequest(string Email, string Password);

/// <summary>A successful authentication: the bearer token, its expiry, and who it belongs to.</summary>
public sealed record AuthResponse(string AccessToken, DateTimeOffset ExpiresAt, UserResponse User);
