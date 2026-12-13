using Cadence.Kernel.Domain.Entities;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Kernel.Persistence.Configurations;

/// <summary>
/// EF Core mapping for <c>kernel.identifier_types</c>: non-PII tenant-scoped identifier validation and uniqueness
/// policies (<c>WORK-FEAT-740</c>, <c>WORK-FEAT-741</c>). Tenant-isolated with forced Row-Level Security.
/// </summary>
internal sealed class IdentifierTypePolicyConfiguration : IEntityTypeConfiguration<IdentifierTypePolicy>
{
    public void Configure(EntityTypeBuilder<IdentifierTypePolicy> builder)
    {
        builder.ToTable("identifier_types");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Code).HasMaxLength(64).IsRequired();
        builder.Property(x => x.DisplayName).HasMaxLength(200).IsRequired();
        builder.Property(x => x.RegexPattern).HasMaxLength(512);
        builder.Property(x => x.CheckDigitAlgorithm).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(x => x.UniquenessScope).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(x => x.MinSearchLength).HasDefaultValue(3).IsRequired();
        builder.Property(x => x.IsRequiredForRegistration).HasDefaultValue(false).IsRequired();
        builder.Property(x => x.IsActive).HasDefaultValue(true).IsRequired();
        builder.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
        builder.HasAlternateKey(x => new { x.TenantId, x.Id });
        builder.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
        AuditColumns.Configure(builder);
    }
}

/// <summary>
/// EF Core mapping for <c>kernel.patient_moved_links</c>: pseudonymous provenance links recorded during duplicate
/// patient consolidation (<c>WORK-FEAT-745</c>). Zero direct PII (<c>K-IDN-1</c>); forced Row-Level Security.
/// </summary>
internal sealed class PatientMovedLinkConfiguration : IEntityTypeConfiguration<PatientMovedLink>
{
    public void Configure(EntityTypeBuilder<PatientMovedLink> builder)
    {
        builder.ToTable("patient_moved_links");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.RecordKind).HasMaxLength(64).IsRequired();
        builder.Property(x => x.RecordId).IsRequired();
        builder.Property(x => x.FromParticipantId).IsRequired();
        builder.Property(x => x.ToParticipantId).IsRequired();
        builder.Property(x => x.MovedBy).HasMaxLength(256).IsRequired();
        builder.Property(x => x.MovedAt).HasColumnType("timestamp with time zone").IsRequired();
        builder.HasIndex(x => new { x.TenantId, x.FromParticipantId });
        builder.HasIndex(x => new { x.TenantId, x.ToParticipantId });
        builder.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
        AuditColumns.Configure(builder);
    }
}
