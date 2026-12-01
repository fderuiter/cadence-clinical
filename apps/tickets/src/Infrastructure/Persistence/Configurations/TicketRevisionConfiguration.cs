using Cadence.Apps.Tickets.Domain;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Tickets.Infrastructure.Persistence.Configurations;

public sealed class TicketRevisionConfiguration : IEntityTypeConfiguration<TicketRevision>
{
    public void Configure(EntityTypeBuilder<TicketRevision> builder)
    {
        builder.ToTable("ticket_revisions");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.TicketId).HasMaxLength(36).IsRequired();
        builder.Property(x => x.RevisionNumber).IsRequired();
        builder.Property(x => x.Reference).HasMaxLength(50).IsRequired();
        builder.Property(x => x.Title).HasMaxLength(255).IsRequired();
        builder.Property(x => x.Category).HasMaxLength(50).IsRequired();
        builder.Property(x => x.Priority).HasMaxLength(50).IsRequired();
        builder.Property(x => x.Status)
            .HasConversion<string>()
            .HasMaxLength(50)
            .IsRequired();
        builder.Property(x => x.GxpSeverity).HasMaxLength(50).IsRequired();
        builder.Property(x => x.AssigneeUser).HasMaxLength(255);
        builder.Property(x => x.AssigneeRole).HasMaxLength(255);
        builder.Property(x => x.StudyCode).HasMaxLength(255);
        builder.Property(x => x.SiteCode).HasMaxLength(255);
        builder.Property(x => x.RootCauseCategory).HasMaxLength(50);
        builder.Property(x => x.RootCauseSummary).HasMaxLength(1000);
        builder.Property(x => x.ResolutionCode).HasMaxLength(50);
        builder.Property(x => x.RecordedAt).IsRequired();
        builder.Property(x => x.RecordedBy).HasMaxLength(255).IsRequired();
        builder.Property(x => x.ReasonForChange).HasMaxLength(1000).IsRequired();

        builder.HasOne<Ticket>()
            .WithMany()
            .HasForeignKey(x => x.TicketId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(x => x.TicketId);
        builder.HasIndex(x => new { x.TicketId, x.RevisionNumber }).IsUnique();
    }
}
