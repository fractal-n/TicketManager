using Microsoft.Extensions.Logging.Abstractions;
using TicketManager.Application.Auth;
using TicketManager.Application.Users;
using TicketManager.Domain.Users;

namespace TicketManager.Application.Tests.Auth;

public class AuthServiceTests
{
    private const string Email = "alice@ticketmanager.local";
    private const string Password = "Password123!";
    private const string StoredHash = "100000.c2FsdA==.aGFzaA==";

    private static readonly DateTimeOffset Expiry = new(2026, 9, 4, 12, 0, 0, TimeSpan.Zero);

    private readonly Mock<IUserRepository> _users = new();
    private readonly Mock<IPasswordHasher> _passwordHasher = new();
    private readonly Mock<IAccessTokenIssuer> _tokenIssuer = new();

    [Fact]
    public async Task LoginAsync_WithValidCredentials_ReturnsTheTokenAndTheUser()
    {
        var user = SeededUser();
        _users
            .Setup(r => r.GetByEmailAsync(Email, It.IsAny<CancellationToken>()))
            .ReturnsAsync(user);
        _passwordHasher.Setup(h => h.Verify(Password, StoredHash)).Returns(true);
        _tokenIssuer.Setup(i => i.Issue(user)).Returns(new AccessToken("token-value", Expiry));

        var result = await Login();

        result.ShouldNotBeNull();
        result.AccessToken.ShouldBe("token-value");
        result.ExpiresAt.ShouldBe(Expiry);
        result.User.Id.ShouldBe(user.Id);
    }

    [Fact]
    public async Task LoginAsync_WithUnknownEmail_ReturnsNull()
    {
        // Left unconfigured on purpose: an unset Moq repository returns null, which is precisely the
        // "no such user" case. The happy path above has to set it up for the same reason.
        var result = await Login();

        result.ShouldBeNull();
    }

    [Fact]
    public async Task LoginAsync_WithWrongPassword_ReturnsNull()
    {
        _users
            .Setup(r => r.GetByEmailAsync(Email, It.IsAny<CancellationToken>()))
            .ReturnsAsync(SeededUser());
        _passwordHasher.Setup(h => h.Verify(It.IsAny<string>(), It.IsAny<string>())).Returns(false);

        var result = await Login();

        result.ShouldBeNull();
    }

    // null! rather than a literal: this is exactly what System.Text.Json produces for a body that
    // omits the property, since it does not enforce non-nullable reference types. Reaching the
    // repository or the hasher with one of these throws, so the guard has to come first.
    [Theory]
    [InlineData(null, Password)]
    [InlineData(Email, null)]
    [InlineData("", Password)]
    [InlineData(Email, "   ")]
    public async Task LoginAsync_WithIncompleteCredentials_ReturnsNullWithoutTouchingTheRepository(
        string? email,
        string? password
    )
    {
        var result = await CreateService()
            .LoginAsync(new LoginRequest(email!, password!), CancellationToken.None);

        result.ShouldBeNull();

        // The fact of *not* calling out is the behaviour: a null email reaching GetByEmailAsync is
        // what produced the 500 this guard exists to prevent.
        _users.Verify(
            r => r.GetByEmailAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Never
        );
    }

    [Fact]
    public async Task IssueDevTokenAsync_WithKnownEmail_MintsWithoutConsultingTheHasher()
    {
        var user = SeededUser();
        _users
            .Setup(r => r.GetByEmailAsync(Email, It.IsAny<CancellationToken>()))
            .ReturnsAsync(user);
        _tokenIssuer.Setup(i => i.Issue(user)).Returns(new AccessToken("dev-token", Expiry));

        var result = await CreateService().IssueDevTokenAsync(Email, CancellationToken.None);

        result.ShouldNotBeNull();
        result.AccessToken.ShouldBe("dev-token");

        // Verified deliberately, against the default rule: skipping the credential check IS this
        // method's behaviour, and it is the whole reason its endpoint is registered only inside
        // IsDevelopment(). A hasher call creeping in here would mean dev-token had quietly started
        // requiring a password.
        _passwordHasher.Verify(h => h.Verify(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task IssueDevTokenAsync_WithUnknownEmail_ReturnsNull()
    {
        var result = await CreateService().IssueDevTokenAsync(Email, CancellationToken.None);

        result.ShouldBeNull();
    }

    private Task<AuthResponse?> Login() =>
        CreateService().LoginAsync(new LoginRequest(Email, Password), CancellationToken.None);

    private AuthService CreateService() =>
        new(
            _users.Object,
            _passwordHasher.Object,
            _tokenIssuer.Object,
            NullLogger<AuthService>.Instance
        );

    // Built per test rather than shared. User exposes no mutating method, so a static instance would
    // be safe today - but "safe today" is how shared fixtures start.
    private static User SeededUser() =>
        User.Create(
            new Guid("0199a000-0000-7000-8000-000000000001"),
            Email,
            "Alice Adams",
            StoredHash
        );
}
