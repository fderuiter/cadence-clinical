using Cadence.Apps.Econsent.Domain;
using Cadence.Security.FieldProtection;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Econsent.Infrastructure.Persistence.Configurations;

/// <summary>
/// Consent signature mapping. The signer e-mail is encrypted at rest and the raw signature capture is replaced by a
/// SHA-256 binding to the signed content (#4770).
/// </summary>
public class ConsentSignatureConfiguration(IFieldEncryptor fieldEncryptor) : IEntityTypeConfiguration<ConsentSignature>
{
    /// <summary>Encryption purpose (associated data) for <see cref="ConsentSignature.SignerEmail"/>.</summary>
    public const string SignerEmailPurpose = "econsent.consent_signatures.signer_email";

    /// <summary>Longest signer e-mail accepted, in characters.</summary>
    public const int MaxSignerEmailLength = 255;

    public void Configure(EntityTypeBuilder<ConsentSignature> builder)
    {
        builder.ToTable("consent_signatures");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.TemplateId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.TemplateId);
        builder.Property(x => x.SubjectPseudonym).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.SubjectPseudonym);
        builder.Property(x => x.Role).HasMaxLength(50).IsRequired();
        builder.Property(x => x.SignerName).HasMaxLength(255);
        builder.Property(x => x.SignerEmail).IsEncrypted(fieldEncryptor, SignerEmailPurpose, MaxSignerEmailLength);
        builder.Property(x => x.Meaning).HasMaxLength(255);
        builder.Property(x => x.DigestSha256).HasMaxLength(64);
        builder.Property(x => x.SignatureBindingSha256).HasMaxLength(64);
        builder.Property(x => x.LarRelationship).HasMaxLength(100);
        builder.Property(x => x.LarAuthorityBasis).HasMaxLength(500);
        builder.Property(x => x.CreatedBy).HasMaxLength(255).IsRequired();
        builder.Property(x => x.ReasonForChange).HasMaxLength(1000).IsRequired();
    }
}
