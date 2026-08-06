using Microsoft.Extensions.Logging.Abstractions;
using TicketManager.Application.Users;
using TicketManager.Domain.Users;

namespace TicketManager.Application.Tests.Users;

public class UserServiceTests
{
    [Fact]
    public async Task ListAsync_ReturnsEveryUserInsideTheEnvelope()
    {
        var users = new Mock<IUserRepository>();
        users
            .Setup(r => r.ListAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([Seeded(1, "alice"), Seeded(2, "bob")]);

        var page = await new UserService(users.Object, NullLogger<UserService>.Instance).ListAsync(
            CancellationToken.None
        );

        // The three counters are asserted, not just the rows: the envelope is the contract
        // docs/architecture.md publishes for every list response, and it is what a client unwraps.
        page.Items.Select(user => user.Email)
            .ShouldBe(["alice@ticketmanager.local", "bob@ticketmanager.local"]);
        page.Page.ShouldBe(1);
        page.PageSize.ShouldBe(2);
        page.TotalCount.ShouldBe(2);
    }

    private static User Seeded(int index, string name) =>
        User.Create(
            new Guid($"0199a000-0000-7000-8000-00000000000{index}"),
            $"{name}@ticketmanager.local",
            name,
            "100000.c2FsdA==.aGFzaA=="
        );
}
