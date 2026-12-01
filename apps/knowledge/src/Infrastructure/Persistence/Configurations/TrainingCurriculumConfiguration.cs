using Cadence.Apps.Knowledge.Domain;
using Cadence.Kernel.Tenancy;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Knowledge.Infrastructure.Persistence.Configurations;

public sealed class TrainingCurriculumConfiguration : IEntityTypeConfiguration<TrainingCurriculum>
{
    public void Configure(EntityTypeBuilder<TrainingCurriculum> builder)
    {
        builder.ToTable("TrainingCurricula");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.StudyId)
            .HasConversion(v => v.Value, raw => new KernelStudyCode(raw))
            .IsRequired();
        builder.Property(x => x.QualificationCode).HasMaxLength(128).HasDefaultValue("protocol_training").IsRequired();
        builder.Property(x => x.ProtocolVersionNumber).HasDefaultValue(1);
        builder.Property(x => x.PassingScore).HasDefaultValue(0.8);
    }
}
