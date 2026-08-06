using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TicketManager.Domain.Issues;
using TicketManager.Domain.Projects;
using TicketManager.Domain.Users;

namespace TicketManager.Infrastructure.Persistence.Configurations;

internal sealed class IssueConfiguration : IEntityTypeConfiguration<Issue>
{
    public void Configure(EntityTypeBuilder<Issue> builder)
    {
        builder.ToTable("issues");

        builder.HasKey(issue => issue.Id);
        builder.Property(issue => issue.Id).HasColumnName("id");

        // Widths come from the entity, not from a literal here. Request validation bounds input
        // against the same constants, and that rule only holds while there is one number per column.
        builder
            .Property(issue => issue.Key)
            .HasColumnName("key")
            .HasMaxLength(Issue.KeyMaxLength)
            .IsRequired();

        builder.Property(issue => issue.ProjectId).HasColumnName("project_id").IsRequired();

        // Enums are stored as their names, not their ordinals. Reading the database directly is a
        // documented diagnostic step, and `InProgress` answers the question that `2` only postpones.
        // It also means inserting a value ahead of an enum member cannot silently reinterpret rows.
        builder
            .Property(issue => issue.Type)
            .HasColumnName("type")
            .HasConversion<string>()
            .HasMaxLength(16)
            .IsRequired();

        builder
            .Property(issue => issue.Title)
            .HasColumnName("title")
            .HasMaxLength(Issue.TitleMaxLength)
            .IsRequired();

        builder.Property(issue => issue.Description).HasColumnName("description");

        builder
            .Property(issue => issue.Status)
            .HasColumnName("status")
            .HasConversion<string>()
            .HasMaxLength(16)
            .IsRequired();

        builder
            .Property(issue => issue.Priority)
            .HasColumnName("priority")
            .HasConversion<string>()
            .HasMaxLength(16)
            .IsRequired();

        builder.Property(issue => issue.StoryPoints).HasColumnName("story_points");
        builder.Property(issue => issue.AssigneeId).HasColumnName("assignee_id");
        builder.Property(issue => issue.ReporterId).HasColumnName("reporter_id").IsRequired();
        builder.Property(issue => issue.ParentId).HasColumnName("parent_id");

        builder
            .Property(issue => issue.CreatedAt)
            .HasColumnName("created_at")
            .HasColumnType("timestamptz")
            .IsRequired();

        builder
            .Property(issue => issue.UpdatedAt)
            .HasColumnName("updated_at")
            .HasColumnType("timestamptz")
            .IsRequired();

        builder.HasIndex(issue => issue.Key).IsUnique();

        // Composite rather than two singles: the leading column serves the board, which filters on
        // ProjectId alone and groups the rows in memory, and the pair serves a status-filtered search.
        builder.HasIndex(issue => new { issue.ProjectId, issue.Status });

        // No navigation properties on Issue, so each relationship is stated from this side alone.
        // Restrict throughout rather than EF's convention: a required reference defaults to Cascade,
        // which would delete every issue in a project along with the project, and every issue a user
        // ever reported along with the user.
        builder
            .HasOne<Project>()
            .WithMany()
            .HasForeignKey(issue => issue.ProjectId)
            .OnDelete(DeleteBehavior.Restrict);

        builder
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(issue => issue.ReporterId)
            .OnDelete(DeleteBehavior.Restrict);

        builder
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(issue => issue.AssigneeId)
            .OnDelete(DeleteBehavior.Restrict);

        // Self-reference for the Epic/Story/Task hierarchy. Restrict so deleting an Epic cannot take
        // its Stories with it; the hierarchy rule itself lives in Domain, not in this constraint.
        builder
            .HasOne<Issue>()
            .WithMany()
            .HasForeignKey(issue => issue.ParentId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
