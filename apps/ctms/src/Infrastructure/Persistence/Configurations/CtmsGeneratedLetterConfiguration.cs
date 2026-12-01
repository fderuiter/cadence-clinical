using Cadence.Apps.Ctms.Domain;
using Cadence.Database.Temporal;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Ctms.Infrastructure.Persistence.Configurations;

public sealed class CtmsGeneratedLetterConfiguration : IEntityTypeConfiguration<CtmsGeneratedLetter>
{
    public void Configure(EntityTypeBuilder<CtmsGeneratedLetter> builder)
    {
        builder.ToTable("ctms_generated_letters");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.StudyId).HasMaxLength(255).IsRequired();
        builder.Property(x => x.SiteId).HasMaxLength(255).IsRequired();
        builder.Property(x => x.VisitId).HasMaxLength(36).IsRequired();
        builder.Property(x => x.LetterType).HasMaxLength(50).IsRequired();
        builder.Property(x => x.RenderedContent).HasMaxLength(100000).IsRequired();
        builder.Property(x => x.PdfObjectKey).HasMaxLength(1000);
        builder.Property(x => x.PdfSha256Hash).HasMaxLength(64);
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(50).IsRequired();
        builder.Property(x => x.IsSigned).IsRequired();
        builder.Property(x => x.SignatureManifestation).HasColumnType("jsonb");
        builder.Property(x => x.EtmfDocumentId).HasMaxLength(100);
        builder.Property(x => x.RecipientEmail).HasMaxLength(255);
        builder.Property(x => x.CreatedAt).IsRequired();
        builder.Property(x => x.CreatedBy).HasMaxLength(255).IsRequired();
        builder.Property(x => x.ReasonForChange).HasMaxLength(1000).IsRequired();
        builder.Property(x => x.VersionIndex).IsRequired();

        builder.HasIndex(x => x.StudyId);
        builder.HasIndex(x => x.SiteId);
        builder.HasIndex(x => x.VisitId);
    }
}
