using TicketManager.Infrastructure.Security;

namespace TicketManager.WebApi.Integration.Tests.Security;

// Not an IntegrationTestBase subclass - it boots no host and needs no database, so it costs nothing
// to run here. It lives in this project rather than a fifth test tier because this is the only
// project that already references Infrastructure, and PasswordHasher would be its single occupant.
// See docs/testing-guide.md on why there is no Infrastructure tier.
public class PasswordHasherTests
{
    private readonly PasswordHasher _hasher = new();

    [Fact]
    public void Verify_AgainstItsOwnHash_Succeeds()
    {
        _hasher.Verify("Password123!", _hasher.Hash("Password123!")).ShouldBeTrue();
    }

    [Fact]
    public void Verify_WithTheWrongPassword_Fails()
    {
        _hasher.Verify("not-the-password", _hasher.Hash("Password123!")).ShouldBeFalse();
    }

    [Fact]
    public void Hash_SaltsEachCall_SoTwoHashesOfOnePasswordDiffer()
    {
        // Both must still verify. A hasher that produced a stable digest would make the stored
        // column a rainbow-table lookup, and nothing else in the suite would notice.
        var first = _hasher.Hash("Password123!");
        var second = _hasher.Hash("Password123!");

        first.ShouldNotBe(second);
        _hasher.Verify("Password123!", first).ShouldBeTrue();
        _hasher.Verify("Password123!", second).ShouldBeTrue();
    }

    // Corrupt data can only arrive from the database, and the contract is to deny the login rather
    // than throw - one bad row must not become a 500 on a path that has a correct answer. Nothing
    // else in the suite reaches this branch: AuthServiceTests mocks the hasher out entirely, and the
    // login integration test only ever round-trips a hash this class produced.
    [Theory]
    [InlineData("", "empty")]
    [InlineData("not-a-hash", "no separators")]
    [InlineData("100000.c2FsdA==", "two segments, not three")]
    [InlineData("100000.c2FsdA==.aGFzaA==.extra", "four segments")]
    [InlineData("iterations.c2FsdA==.aGFzaA==", "non-numeric iteration count")]
    [InlineData("0.c2FsdA==.aGFzaA==", "zero iterations, which Pbkdf2 rejects")]
    [InlineData("-1.c2FsdA==.aGFzaA==", "negative iterations")]
    [InlineData("100000.not!base64.aGFzaA==", "salt is not base64")]
    [InlineData("100000.c2FsdA==.not!base64", "hash is not base64")]
    [InlineData("100000..aGFzaA==", "empty salt")]
    [InlineData("100000.c2FsdA==.", "empty hash")]
    public void Verify_WithAMalformedStoredHash_ReturnsFalseRatherThanThrowing(
        string stored,
        string reason
    )
    {
        Should.NotThrow(() => _hasher.Verify("Password123!", stored).ShouldBeFalse(), reason);
    }
}
