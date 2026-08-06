using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TicketManager.Domain.Users;

namespace TicketManager.Infrastructure.Persistence.Configurations;

// Table and column names are written out rather than left to EF's PascalCase default. Postgres folds
// an unquoted identifier to lower case, so a "Users" table makes every ad-hoc `select ... from users`
// in docs/ops-runbook.md fail until it is quoted.
internal sealed class UserConfiguration : IEntityTypeConfiguration<User>
{
    public void Configure(EntityTypeBuilder<User> builder)
    {
        builder.ToTable("users");

        builder.HasKey(user => user.Id);
        builder.Property(user => user.Id).HasColumnName("id");

        builder.Property(user => user.Email).HasColumnName("email").HasMaxLength(256).IsRequired();

        builder
            .Property(user => user.DisplayName)
            .HasColumnName("display_name")
            .HasMaxLength(128)
            .IsRequired();

        builder
            .Property(user => user.PasswordHash)
            .HasColumnName("password_hash")
            .HasMaxLength(256)
            .IsRequired();

        builder.Property(user => user.IsActive).HasColumnName("is_active").IsRequired();

        builder.HasIndex(user => user.Email).IsUnique();
    }
}
