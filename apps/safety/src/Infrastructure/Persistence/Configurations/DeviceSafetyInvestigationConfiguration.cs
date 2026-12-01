using Cadence.Apps.Safety.Domain;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Safety.Infrastructure.Persistence.Configurations;

public class DeviceSafetyInvestigationConfiguration : IEntityTypeConfiguration<DeviceSafetyInvestigation>
{
    public void Configure(EntityTypeBuilder<DeviceSafetyInvestigation> builder)
    {
        builder.ToTable("device_safety_investigations");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.CaseNumber).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.CaseNumber).IsUnique();
        builder.Property(x => x.StudyId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.StudyId);
        builder.Property(x => x.SiteId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.SiteId);
        builder.Property(x => x.SubjectId).HasMaxLength(255);
        builder.HasIndex(x => x.SubjectId);
        builder.Property(x => x.DeficiencyId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.DeficiencyId);
        builder.Property(x => x.DeviceName).HasMaxLength(255).IsRequired();
        builder.Property(x => x.DeviceUdiDi).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.DeviceUdiDi);
        builder.Property(x => x.LotNumber).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.LotNumber);
        builder.Property(x => x.SerialNumber).HasMaxLength(255);
        builder.HasIndex(x => x.SerialNumber);
        builder.Property(x => x.Classification).HasMaxLength(50).IsRequired();
        builder.HasIndex(x => x.Classification);
        builder.Property(x => x.Causality).HasMaxLength(50).IsRequired();
        builder.Property(x => x.Status).HasMaxLength(50).IsRequired();
        builder.HasIndex(x => x.Status);
        builder.Property(x => x.InvestigationNotes).HasMaxLength(4000);
        builder.Property(x => x.RootCauseSummary).HasMaxLength(4000);
        builder.Property(x => x.CapaReference).HasMaxLength(255);
        builder.Property(x => x.SafetyPhysicianUserId).HasMaxLength(255);
        // Holds a whole signed GxPSigner manifest, which never fits varchar(255) (#5482, ADR-2519).
        builder.Property(x => x.EsignatureManifestId).HasColumnType("text");
        builder.Property(x => x.CreatedBy).HasMaxLength(255).IsRequired();
        builder.Property(x => x.ReasonForChange).HasMaxLength(1000).IsRequired();
    }
}
