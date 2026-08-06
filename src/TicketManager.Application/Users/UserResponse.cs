using TicketManager.Domain.Users;

namespace TicketManager.Application.Users;

/// <summary>A user as the API exposes them. Never carries the password hash.</summary>
public sealed record UserResponse(Guid Id, string Email, string DisplayName)
{
    public static UserResponse From(User user) => new(user.Id, user.Email, user.DisplayName);
}
