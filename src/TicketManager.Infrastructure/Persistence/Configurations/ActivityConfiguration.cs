using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TicketManager.Domain.Activities;
using TicketManager.Domain.Issues;
using TicketManager.Domain.Users;

namespace TicketManager.Infrastructure.Persistence.Configurations;

internal sealed class ActivityConfiguration : IEntityTypeConfiguration<Activity>
{
    public void Configure(EntityTypeBuilder<Activity> builder)
    {
        builder.ToTable("activities");

        builder.HasKey(activity => activity.Id);
        builder.Property(activity => activity.Id).HasColumnName("id");

        builder.Property(activity => activity.IssueId).HasColumnName("issue_id").IsRequired();
        builder.Property(activity => activity.ActorId).HasColumnName("actor_id").IsRequired();

        builder
            .Property(activity => activity.Field)
            .HasColumnName("field")
            .HasMaxLength(64)
            .IsRequired();

        // Left unbounded: these hold whatever the changed field held, and a title edit records two
        // full titles. A max length here would reject a legal edit at write time.
        builder.Property(activity => activity.OldValue).HasColumnName("old_value");
        builder.Property(activity => activity.NewValue).HasColumnName("new_value");

        builder
            .Property(activity => activity.OccurredAt)
            .HasColumnName("occurred_at")
            .HasColumnType("timestamptz")
            .IsRequired();

        // The history feed reads one issue's entries oldest-first, which this covers end to end.
        builder.HasIndex(activity => new { activity.IssueId, activity.OccurredAt });

        // The one Cascade in the schema, and deliberate: an activity row has no meaning without the
        // issue it describes, so orphaning it would leave history nothing can reach or interpret.
        builder
            .HasOne<Issue>()
            .WithMany()
            .HasForeignKey(activity => activity.IssueId)
            .OnDelete(DeleteBehavior.Cascade);

        builder
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(activity => activity.ActorId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
