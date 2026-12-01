using Cadence.Apps.Fileshare.Domain;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Fileshare.Infrastructure.Persistence.Configurations;

public sealed class FileRecordConfiguration : IEntityTypeConfiguration<FileRecord>
{
    public void Configure(EntityTypeBuilder<FileRecord> builder)
    {
        builder.ToTable("file_records");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.StudyId).HasMaxLength(255).IsRequired();
        builder.Property(x => x.SiteId).HasMaxLength(255);
        builder.Property(x => x.Filename).HasMaxLength(500).IsRequired();
        builder.Property(x => x.MimeType).HasMaxLength(255).IsRequired();
        builder.Property(x => x.SizeBytes).IsRequired();
        builder.Property(x => x.ObjectKey).HasMaxLength(1000).IsRequired();
        builder.Property(x => x.ChecksumSha256).HasMaxLength(64);
        builder.Property(x => x.VersionIndex).IsRequired();
        builder.Property(x => x.UploadedBy).HasMaxLength(255).IsRequired();
        builder.Property(x => x.UploadedAt).IsRequired();
        builder.Property(x => x.IsOnHold).IsRequired();
        builder.Property(x => x.HoldReason).HasMaxLength(1000);
        builder.Property(x => x.IsDeleted).IsRequired();
        builder.Property(x => x.Status).HasMaxLength(50).IsRequired();
        builder.Property(x => x.ScanStatus).HasMaxLength(50).IsRequired();
        builder.Property(x => x.ScanEngine).HasMaxLength(100);
        builder.Property(x => x.ScanThreatName).HasMaxLength(255);
        builder.Property(x => x.TranscodeStatus).HasMaxLength(50).IsRequired();
        builder.Property(x => x.HlsManifestKey).HasMaxLength(1000);
        builder.Property(x => x.TranscodeError).HasMaxLength(2000);
        builder.Property(x => x.PdfRenditionKey).HasMaxLength(1000);
        builder.Property(x => x.ConversionStatus).HasMaxLength(50).IsRequired();
        builder.Property(x => x.ConversionError).HasMaxLength(2000);
        builder.Property(x => x.ApprovalStatus).HasMaxLength(50).IsRequired();
        builder.Property(x => x.SignatureManifestation).HasColumnType("jsonb");
        builder.Property(x => x.ApprovedBy).HasMaxLength(255);
        builder.Property(x => x.ApprovalReason).HasMaxLength(1000);
        builder.Property(x => x.CreatedAt).IsRequired();
        builder.Property(x => x.CreatedBy).HasMaxLength(255).IsRequired();
        builder.Property(x => x.ReasonForChange).HasMaxLength(1000).IsRequired();

        builder.HasIndex(x => x.ApprovedBy);
        builder.HasIndex(x => x.ChecksumSha256);
        builder.HasIndex(x => x.ConversionStatus);
        builder.HasIndex(x => x.ObjectKey).IsUnique();
        builder.HasIndex(x => x.ScanStatus);
        builder.HasIndex(x => x.SiteId);
        builder.HasIndex(x => x.Status);
        builder.HasIndex(x => x.StudyId);
        builder.HasIndex(x => x.TranscodeStatus);
        builder.HasIndex(x => x.UploadedBy);
    }
}
