using Cadence.Apps.Interop.Domain;
using Cadence.Security.FieldProtection;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Interop.Infrastructure.Persistence.Configurations;

public class EhrEndpointRecordConfiguration : IEntityTypeConfiguration<EhrEndpointRecord>
{
    public void Configure(EntityTypeBuilder<EhrEndpointRecord> builder)
    {
        builder.ToTable("ehr_endpoints");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.StudyId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.StudyId);
        builder.Property(x => x.SiteId).HasMaxLength(255);
        builder.HasIndex(x => x.SiteId);
        builder.Property(x => x.Name).HasMaxLength(255).IsRequired();
        builder.Property(x => x.SystemType).HasMaxLength(50).IsRequired();
        builder.HasIndex(x => x.SystemType);
        builder.Property(x => x.FhirBaseUrl).HasMaxLength(500).IsRequired();
        builder.Property(x => x.TokenUrl).HasMaxLength(500).IsRequired();
        builder.Property(x => x.ClientId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.ClientId);
        builder.Property(x => x.PublicKeyJwksUrl).HasMaxLength(500);
        builder.Property(x => x.SigningKeyRef).HasMaxLength(64);
        builder.Property(x => x.SigningKeyId).HasMaxLength(255);
        builder.Property(x => x.ScopesJson).HasColumnType("jsonb");
        builder.HasIndex(x => x.IsActive);
        builder.Property(x => x.CreatedBy).HasMaxLength(255).IsRequired();
        builder.Property(x => x.ReasonForChange).HasMaxLength(1000).IsRequired();
    }
}
