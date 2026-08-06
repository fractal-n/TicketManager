using TicketManager.Application.Users;

namespace TicketManager.Application.Auth;

/// <summary>Credentials for <c>POST /api/v1/auth/login</c>.</summary>
/// <param name="Email">A seeded user's email address. Both fields are required.</param>
/// <param name="Password">The password. A wrong one and an unknown email answer the same 401.</param>
public sealed record LoginRequest(string Email, string Password);

/// <summary>A successful authentication.</summary>
/// <param name="AccessToken">Send as <c>Authorization: Bearer {accessToken}</c>.</param>
/// <param name="ExpiresAt">When it stops working. There is no refresh endpoint — log in again.</param>
/// <param name="User">Who the token belongs to, so a client needs no second call to find out.</param>
public sealed record AuthResponse(string AccessToken, DateTimeOffset ExpiresAt, UserResponse User);
