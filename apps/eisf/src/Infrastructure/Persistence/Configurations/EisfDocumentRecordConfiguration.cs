using Cadence.Apps.Eisf.Domain;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Eisf.Infrastructure.Persistence.Configurations;

public class EisfDocumentRecordConfiguration : IEntityTypeConfiguration<EisfDocumentRecord>
{
    public void Configure(EntityTypeBuilder<EisfDocumentRecord> builder)
    {
        builder.ToTable("eisf_document_records");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.SiteId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.SiteId);
        builder.Property(x => x.StudyId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.StudyId);
        builder.Property(x => x.SectionCode).HasMaxLength(50).IsRequired();
        builder.HasIndex(x => x.SectionCode);
        builder.Property(x => x.Filename).HasMaxLength(255).IsRequired();
        builder.Property(x => x.FilePath).HasMaxLength(500).IsRequired();
        builder.Property(x => x.Sha256Checksum).HasMaxLength(64).IsRequired();
        builder.Property(x => x.Status).HasMaxLength(50).IsRequired();
        builder.Property(x => x.CreatedBy).HasMaxLength(255).IsRequired();
        builder.Property(x => x.ReasonForChange).HasMaxLength(1000).IsRequired();
    }
}
