using Cadence.Apps.Safety.Domain;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Safety.Infrastructure.Persistence.Configurations;

public class As2TransmissionConfiguration : IEntityTypeConfiguration<As2Transmission>
{
    public void Configure(EntityTypeBuilder<As2Transmission> builder)
    {
        builder.ToTable("safety_as2_transmissions");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.TransmissionId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.TransmissionId).IsUnique();
        builder.Property(x => x.CaseId).HasMaxLength(255);
        builder.HasIndex(x => x.CaseId);
        builder.Property(x => x.StudyId).HasMaxLength(255);
        builder.HasIndex(x => x.StudyId);
        builder.Property(x => x.WorldwideUniqueCaseId).HasMaxLength(255);
        builder.HasIndex(x => x.WorldwideUniqueCaseId);
        builder.Property(x => x.MessageId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.MessageId).IsUnique();
        builder.Property(x => x.As2From).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.As2From);
        builder.Property(x => x.As2To).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.As2To);
        builder.Property(x => x.TargetAuthority).HasMaxLength(100).IsRequired();
        builder.HasIndex(x => x.TargetAuthority);
        builder.Property(x => x.Environment).HasMaxLength(50).IsRequired();
        builder.Property(x => x.Status).HasMaxLength(50).IsRequired();
        builder.HasIndex(x => x.Status);
        builder.Property(x => x.PayloadDigestSha256).HasMaxLength(64).IsRequired();
        builder.Property(x => x.Mic).HasMaxLength(255).IsRequired();
        builder.Property(x => x.EncryptionAlgorithm).HasMaxLength(50).IsRequired();
        builder.Property(x => x.SignatureAlgorithm).HasMaxLength(50).IsRequired();
        builder.Property(x => x.MdnMessageId).HasMaxLength(255);
        builder.Property(x => x.MdnDisposition).HasMaxLength(255);
        builder.Property(x => x.MdnMic).HasMaxLength(255);
        builder.Property(x => x.MdnStatus).HasMaxLength(50);
        builder.Property(x => x.AckAStatus).HasMaxLength(50);
        builder.Property(x => x.AckBStatus).HasMaxLength(50);
        builder.Property(x => x.AckBErrorsJson).HasColumnType("jsonb");
        builder.Property(x => x.AckCStatus).HasMaxLength(50);
        builder.Property(x => x.AckCDetailsJson).HasColumnType("jsonb");
        builder.Property(x => x.ErrorMessage).HasMaxLength(2000);
        builder.Property(x => x.CreatedBy).HasMaxLength(255).IsRequired();
        builder.Property(x => x.ReasonForChange).HasMaxLength(1000).IsRequired();
    }
}
