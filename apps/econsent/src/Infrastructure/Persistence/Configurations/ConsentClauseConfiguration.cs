using Cadence.Apps.Econsent.Domain;
using Cadence.Security.FieldProtection;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Econsent.Infrastructure.Persistence.Configurations;

public class ConsentClauseConfiguration : IEntityTypeConfiguration<ConsentClause>
{
    public void Configure(EntityTypeBuilder<ConsentClause> builder)
    {
        builder.ToTable("consent_clauses");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.ClauseId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.ClauseId);
        builder.Property(x => x.StudyId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.StudyId);
        builder.Property(x => x.Title).HasMaxLength(255).IsRequired();
        builder.Property(x => x.CreatedBy).HasMaxLength(255).IsRequired();
        builder.Property(x => x.ReasonForChange).HasMaxLength(1000).IsRequired();
    }
}
