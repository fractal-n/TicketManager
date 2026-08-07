using System.Diagnostics;
using Microsoft.Extensions.Logging;
using TicketManager.Application.Users;
using TicketManager.Domain.Users;

namespace TicketManager.Application.Auth;

public sealed class AuthService(
    IUserRepository users,
    IPasswordHasher passwordHasher,
    IAccessTokenIssuer tokenIssuer,
    ILogger<AuthService> logger
)
{
    public async Task<AuthResponse?> LoginAsync(LoginRequest request, CancellationToken ct)
    {
        var started = Stopwatch.GetTimestamp();

        // System.Text.Json enforces no non-nullable reference types, so an absent field binds as null
        // rather than failing - reaching Trim()/Pbkdf2() and turning the 401-only endpoint into a 500.
        // Logged apart from the rejection below: one is a malformed request, the other a credential problem.
        if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrWhiteSpace(request.Password))
        {
            logger.LogWarning("Login rejected: the request supplied no email or no password");
            return null;
        }

        var user = await FindActiveAsync(request.Email, ct);

        // Unknown email, deactivated account, and wrong password answer identically - the caller
        // learning which one cannot help them. -> docs/ops-runbook.md.
        if (user is null || !passwordHasher.Verify(request.Password, user.PasswordHash))
        {
            logger.LogWarning(
                "Login rejected for {Email}, ElapsedMs: {ElapsedMs}",
                request.Email,
                Stopwatch.GetElapsedTime(started).TotalMilliseconds
            );
            return null;
        }

        logger.LogInformation(
            "Login succeeded for {UserId}, ElapsedMs: {ElapsedMs}",
            user.Id,
            Stopwatch.GetElapsedTime(started).TotalMilliseconds
        );

        return Respond(user);
    }

    /// <summary>
    /// Mints a token with no credentials. Both callers are Development-only - the dev-token endpoint
    /// and the startup log line - and both are gated by IsDevelopment() at their own registration,
    /// so there is no path from a request to here outside Development.
    /// </summary>
    public async Task<AuthResponse?> IssueDevTokenAsync(string email, CancellationToken ct)
    {
        var user = await FindActiveAsync(email, ct);

        if (user is null)
        {
            logger.LogWarning("Dev token refused: no active user {Email}", email);
            return null;
        }

        // No success line, unlike LoginAsync: this only runs at boot, and an Information line here would
        // be a sixth entry in a five-stage startup log. The refusal above stays - that's the branch a bug hides in.
        return Respond(user);
    }

    // A deactivated user is unauthenticatable everywhere, not just login - stated once so the two entry points above can't drift.
    private async Task<User?> FindActiveAsync(string email, CancellationToken ct)
    {
        var user = await users.GetByEmailAsync(email, ct);
        return user is { IsActive: true } ? user : null;
    }

    private AuthResponse Respond(User user)
    {
        var token = tokenIssuer.Issue(user);
        return new AuthResponse(token.Value, token.ExpiresAt, UserResponse.From(user));
    }
}
