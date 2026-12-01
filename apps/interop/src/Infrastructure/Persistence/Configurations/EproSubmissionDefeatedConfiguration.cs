using Cadence.Apps.Interop.Domain;
using Cadence.Security.FieldProtection;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Interop.Infrastructure.Persistence.Configurations;

public class EproSubmissionDefeatedConfiguration : IEntityTypeConfiguration<EproSubmissionDefeated>
{
    public void Configure(EntityTypeBuilder<EproSubmissionDefeated> builder)
    {
        builder.ToTable("epro_defeated_submissions");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.SubjectId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.SubjectId);
        builder.Property(x => x.DiaryId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.DiaryId);
        builder.Property(x => x.AnswersJson).HasColumnType("jsonb");
        builder.Property(x => x.OfflineSyncMarkersJson).HasColumnType("jsonb");
        builder.Property(x => x.Status).HasMaxLength(100).IsRequired();
    }
}
