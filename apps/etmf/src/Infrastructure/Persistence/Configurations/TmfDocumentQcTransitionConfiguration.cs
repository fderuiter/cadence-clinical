using Cadence.Apps.Etmf.Domain;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Etmf.Infrastructure.Persistence.Configurations;

public sealed class TmfDocumentQcTransitionConfiguration : IEntityTypeConfiguration<TmfDocumentQcTransition>
{
    public void Configure(EntityTypeBuilder<TmfDocumentQcTransition> builder)
    {
        builder.ToTable("tmf_document_qc_transitions");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.DocumentId).HasMaxLength(36).IsRequired();
        builder.Property(x => x.TransitionSequence).IsRequired();
        builder.Property(x => x.FromStatus).HasMaxLength(50).IsRequired();
        builder.Property(x => x.ToStatus).HasMaxLength(50).IsRequired();
        builder.Property(x => x.ActorId).HasMaxLength(255).IsRequired();
        builder.Property(x => x.ActorRole).HasMaxLength(255).IsRequired();
        builder.Property(x => x.ReasonForChange).HasMaxLength(1000).IsRequired();
        builder.Property(x => x.Timestamp).IsRequired();

        builder.HasOne<TmfDocument>()
            .WithMany()
            .HasForeignKey(x => x.DocumentId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(x => new { x.DocumentId, x.TransitionSequence }).IsUnique();
        builder.HasIndex(x => x.DocumentId);
        builder.HasIndex(x => x.Timestamp);
    }
}
