using Cadence.Apps.Interop.Domain;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Interop.Infrastructure.Persistence.Configurations;

public class DatabaseLockAuthTokenConfiguration : IEntityTypeConfiguration<DatabaseLockAuthToken>
{
    public void Configure(EntityTypeBuilder<DatabaseLockAuthToken> builder)
    {
        builder.ToTable("sce_database_lock_auth_tokens");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.TokenId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.TokenId).IsUnique();
        builder.Property(x => x.StudyId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.StudyId);
        builder.Property(x => x.LockId).HasMaxLength(255).IsRequired();
        builder.Property(x => x.Milestone).HasMaxLength(255).IsRequired();
        builder.Property(x => x.IssuedTo).HasMaxLength(255).IsRequired();
        builder.Property(x => x.AuthorizedRolesJson).HasColumnType("jsonb");
        builder.Property(x => x.SignatureHash).HasMaxLength(128).IsRequired();
        builder.Property(x => x.CertificateId).HasMaxLength(128);
        builder.HasIndex(x => x.CertificateId);
        builder.Property(x => x.CertificateFingerprint).HasMaxLength(128);
        builder.Property(x => x.LockCertificateJson).HasColumnType("jsonb");
        builder.Property(x => x.CreatedBy).HasMaxLength(255).IsRequired();
        builder.Property(x => x.ReasonForChange).HasMaxLength(1000).IsRequired();
    }
}
