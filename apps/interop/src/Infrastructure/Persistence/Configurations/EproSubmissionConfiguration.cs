using Cadence.Apps.Interop.Domain;
using Cadence.Security.FieldProtection;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Interop.Infrastructure.Persistence.Configurations;

public class EproSubmissionConfiguration : IEntityTypeConfiguration<EproSubmission>
{
    public void Configure(EntityTypeBuilder<EproSubmission> builder)
    {
        builder.ToTable("epro_submissions");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.SubjectId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.SubjectId);
        builder.Property(x => x.DiaryId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.DiaryId);
        builder.HasIndex(x => x.DeviceTimestamp);
        builder.Property(x => x.AnswersJson).HasColumnType("jsonb");
        builder.Property(x => x.OfflineSyncMarkersJson).HasColumnType("jsonb");
        builder.Property(x => x.SyncStatus).HasMaxLength(50).IsRequired();
        builder.Property(x => x.CreatedBy).HasMaxLength(255).IsRequired();
        builder.Property(x => x.ReasonForChange).HasMaxLength(1000).IsRequired();
    }
}
