using Cadence.Apps.Org.Domain;
using Cadence.Database.Temporal;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Org.Infrastructure.Persistence.Configurations;

public class TrainingLogConfiguration : IEntityTypeConfiguration<TrainingLog>
{
    public void Configure(EntityTypeBuilder<TrainingLog> builder)
    {
        builder.ToTable("org_training_logs");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.PersonnelId).HasMaxLength(36).IsRequired();
        builder.HasIndex(x => x.PersonnelId);
        builder.Property(x => x.SiteId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.SiteId);
        builder.Property(x => x.StudyId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.StudyId);
        builder.Property(x => x.TrainingTopic).HasMaxLength(255).IsRequired();
        builder.Property(x => x.SignatureManifestationJson).HasColumnType("jsonb");
        builder.Property(x => x.Signer).HasMaxLength(255);
        builder.Property(x => x.CreatedBy).HasMaxLength(255).IsRequired();
        builder.Property(x => x.ReasonForChange).HasMaxLength(1000).IsRequired();
    }
}
