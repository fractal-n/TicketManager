using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TicketManager.Domain.Projects;

namespace TicketManager.Infrastructure.Persistence.Configurations;

internal sealed class ProjectConfiguration : IEntityTypeConfiguration<Project>
{
    public void Configure(EntityTypeBuilder<Project> builder)
    {
        builder.ToTable("projects");

        builder.HasKey(project => project.Id);
        builder.Property(project => project.Id).HasColumnName("id");

        // Width from the entity, so the column and the request-validation bound cannot drift apart.
        builder
            .Property(project => project.Key)
            .HasColumnName("key")
            .HasMaxLength(Project.KeyMaxLength)
            .IsRequired();

        builder
            .Property(project => project.Name)
            .HasColumnName("name")
            .HasMaxLength(128)
            .IsRequired();

        // The source of every issue key. It is incremented and read back inside the same transaction
        // as the issue insert, so it is a plain column rather than a database sequence: a Postgres
        // sequence is non-transactional and would leave gaps on any rollback.
        builder
            .Property(project => project.IssueSequence)
            .HasColumnName("issue_sequence")
            .IsRequired();

        builder.HasIndex(project => project.Key).IsUnique();
    }
}
