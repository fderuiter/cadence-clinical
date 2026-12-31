using Cadence.Kernel.Persistence.Evidence;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Kernel.Persistence.Configurations;

internal sealed class ExportSignatureSidecarConfiguration : IEntityTypeConfiguration<ExportSignatureSidecarRecord>
{
    public void Configure(EntityTypeBuilder<ExportSignatureSidecarRecord> builder)
    {
        builder.ToTable("export_signature_sidecars");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.Property(x => x.PayloadSha256).HasMaxLength(64).IsRequired();
        builder.Property(x => x.ContentType).HasMaxLength(128).IsRequired();
        builder.Property(x => x.SubjectRef).HasMaxLength(256).IsRequired();
        builder.Property(x => x.Disclosure).HasMaxLength(32).IsRequired();
        builder.Property(x => x.KeyId).HasMaxLength(128).IsRequired();
        builder.Property(x => x.Algorithm).HasMaxLength(64).IsRequired();
        builder.Property(x => x.EnvelopeVersion).HasMaxLength(64).IsRequired();
        builder.Property(x => x.SignatureBase64).HasMaxLength(2048).IsRequired();

        builder.HasIndex(x => new { x.TenantId, x.StudyId, x.ArtifactVersionId })
            .IsUnique()
            .HasDatabaseName("UX_export_signature_sidecars_tenant_study_version");

        builder.HasIndex(x => new { x.TenantId, x.CreatedAtUtc });
    }
}
