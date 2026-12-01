using Cadence.Apps.Etmf.Domain;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Etmf.Infrastructure.Persistence.Configurations;

public sealed class TmfAuditLedgerSealConfiguration : IEntityTypeConfiguration<TmfAuditLedgerSeal>
{
    public void Configure(EntityTypeBuilder<TmfAuditLedgerSeal> builder)
    {
        builder.ToTable("tmf_audit_ledger_seals");
        builder.HasKey(x => x.BlockIndex);
        builder.Property(x => x.BlockIndex).ValueGeneratedOnAdd();
        builder.Property(x => x.PreviousBlockHash).HasMaxLength(64).IsRequired();
        builder.Property(x => x.CurrentBlockHash).HasMaxLength(64).IsRequired();
        builder.Property(x => x.Timestamp).IsRequired();
        builder.Property(x => x.SealedRecordCount).IsRequired();
        builder.Property(x => x.MerkleRootHash).HasMaxLength(64).IsRequired();
    }
}
