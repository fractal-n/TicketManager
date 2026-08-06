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

        // A JSON body may omit either field. System.Text.Json does not enforce non-nullable
        // reference types, so an absent property binds as null rather than failing - and that null
        // reaches Trim() in the repository or Pbkdf2() in the hasher and throws, turning the one
        // endpoint whose job is to answer 401 into a 500. Blank credentials are invalid
        // credentials, so they take the same path as wrong ones.
        //
        // Logged apart from the rejection below because the two mean different things to whoever is
        // reading: this one is a malformed client request, that one is a credential problem.
        if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrWhiteSpace(request.Password))
        {
            logger.LogWarning("Login rejected: the request supplied no email or no password");
            return null;
        }

        var user = await FindActiveAsync(request.Email, ct);

        // Unknown email, deactivated account and wrong password produce one indistinguishable
        // outcome. Nothing in this stack is hardened - see docs/ops-runbook.md - but the caller
        // learning which of the three it was buys them nothing and costs the log its monopoly on
        // the real reason.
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

        // No success line, unlike LoginAsync. This runs once during boot to fill the Listening
        // stage, and an Information line there would put a sixth entry into a startup log whose
        // whole design is five discrete stages - saying nothing the Listening line does not already
        // carry. On the request path the middleware already logs the call. The refusal above stays:
        // that is the branch a bug hides in.
        return Respond(user);
    }

    // A deactivated user is unauthenticatable by every route, not just login. Stated once here so
    // the two entry points above cannot drift into disagreeing about it.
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
