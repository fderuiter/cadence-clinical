using Cadence.Apps.Tickets.Domain;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Tickets.Infrastructure.Persistence.Configurations;

public class TicketConfiguration : IEntityTypeConfiguration<Ticket>
{
    public void Configure(EntityTypeBuilder<Ticket> builder)
    {
        builder.ToTable("tickets", t =>
        {
            t.HasCheckConstraint(
                "ck_tickets_status",
                "\"Status\" IN ('OPEN', 'IN_PROGRESS', 'WAITING_ON_SITE', 'WAITING_ON_SPONSOR', 'PENDING_REGULATORY_REVIEW', 'RESOLVED', 'CLOSED', 'REOPENED', 'CANCELLED')");
        });
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.Reference).HasMaxLength(50).IsRequired();
        builder.HasIndex(x => x.Reference).IsUnique();
        builder.Property(x => x.Title).HasMaxLength(255).IsRequired();
        builder.Property(x => x.Category).HasMaxLength(50).IsRequired();
        builder.Property(x => x.Priority).HasMaxLength(50).IsRequired();
        builder.Property(x => x.Status)
            .HasConversion<string>()
            .HasMaxLength(50)
            .IsRequired();
        builder.Property(x => x.Reporter).HasMaxLength(255).IsRequired();
        builder.Property(x => x.AssigneeUser).HasMaxLength(255);
        builder.Property(x => x.AssigneeRole).HasMaxLength(255);
        builder.Property(x => x.OrgId).HasMaxLength(255);
        builder.HasIndex(x => x.OrgId);
        builder.Property(x => x.SiteId).HasMaxLength(255);
        builder.HasIndex(x => x.SiteId);
        builder.Property(x => x.StudyId).HasMaxLength(255);
        builder.HasIndex(x => x.StudyId);
        builder.Property(x => x.RelatedEntityType).HasMaxLength(100);
        builder.Property(x => x.RelatedEntityId).HasMaxLength(255);
        builder.Property(x => x.GxpSeverity).HasMaxLength(50).IsRequired();
        builder.Property(x => x.RootCauseCategory).HasMaxLength(50);
        builder.Property(x => x.RootCauseSummary).HasMaxLength(1000);
        builder.Property(x => x.ResolutionCode).HasMaxLength(50);
        builder.Property(x => x.WorkflowType).HasMaxLength(100);
        builder.Property(x => x.ActionType).HasMaxLength(100);
        builder.Property(x => x.SignatureAction).HasMaxLength(255);
        builder.Property(x => x.SignatureToken).HasMaxLength(512);
        builder.Property(x => x.SignatureMeaning).HasMaxLength(255);
        builder.Property(x => x.SignatureUser).HasMaxLength(255);
        builder.Property(x => x.CreatedBy).HasMaxLength(255).IsRequired();
        builder.Property(x => x.ReasonForChange).HasMaxLength(1000).IsRequired();
    }
}
