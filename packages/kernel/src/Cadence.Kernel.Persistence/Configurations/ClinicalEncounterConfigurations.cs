using Cadence.Kernel.Domain.Clinical;
using Cadence.Kernel.Domain.Entities;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Kernel.Persistence.Configurations;

/// <summary>
/// EF Core mapping for <c>kernel.clinical_visits</c> (<c>bc-08</c>, <c>WORK-FEAT-747</c>, <c>749</c>).
/// </summary>
internal sealed class ClinicalVisitConfiguration : IEntityTypeConfiguration<ClinicalVisit>
{
    public void Configure(EntityTypeBuilder<ClinicalVisit> builder)
    {
        builder.ToTable("clinical_visits");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.Property(x => x.VoidReason).HasMaxLength(1000);
        builder.Ignore(x => x.IsActive);
        builder.HasAlternateKey(x => new { x.TenantId, x.Id });
        builder.HasIndex(x => new { x.TenantId, x.ParticipantId });
        builder.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Participant>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.ParticipantId }).HasPrincipalKey(x => new { x.TenantId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        AuditColumns.Configure(builder);
    }
}

/// <summary>
/// EF Core mapping for <c>kernel.clinical_encounters</c> (<c>bc-08</c>, <c>WORK-FEAT-756</c>).
/// </summary>
internal sealed class ClinicalEncounterConfiguration : IEntityTypeConfiguration<ClinicalEncounter>
{
    public void Configure(EntityTypeBuilder<ClinicalEncounter> builder)
    {
        builder.ToTable("clinical_encounters");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.Property(x => x.EncounterType).HasMaxLength(128).IsRequired();
        builder.Property(x => x.VoidReason).HasMaxLength(1000);
        builder.Property(x => x.VoidedBy).HasMaxLength(255);
        builder.Ignore(x => x.ContainedObservationIds);
        builder.HasAlternateKey(x => new { x.TenantId, x.Id });
        builder.HasIndex(x => new { x.TenantId, x.ParticipantId });
        builder.HasIndex(x => new { x.TenantId, x.VisitId });
        builder.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Participant>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.ParticipantId }).HasPrincipalKey(x => new { x.TenantId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ClinicalVisit>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.VisitId }).HasPrincipalKey(x => new { x.TenantId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasMany(x => x.Participations).WithOne()
            .HasForeignKey(x => new { x.TenantId, x.EncounterId }).HasPrincipalKey(x => new { x.TenantId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.Navigation(x => x.Participations).UsePropertyAccessMode(PropertyAccessMode.Field).AutoInclude();
        AuditColumns.Configure(builder);
    }
}

/// <summary>
/// EF Core mapping for <c>kernel.encounter_participations</c> (<c>WORK-FEAT-752</c>).
/// </summary>
internal sealed class EncounterParticipationConfiguration : IEntityTypeConfiguration<EncounterParticipation>
{
    public void Configure(EntityTypeBuilder<EncounterParticipation> builder)
    {
        builder.ToTable("encounter_participations");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.Property(x => x.ProviderId).HasMaxLength(255).IsRequired();
        builder.Property(x => x.Role).HasMaxLength(128).IsRequired();
        builder.Property(x => x.VoidReason).HasMaxLength(1000);
        builder.Property(x => x.VoidedBy).HasMaxLength(255);
        builder.HasIndex(x => new { x.TenantId, x.EncounterId });
        builder.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
    }
}
