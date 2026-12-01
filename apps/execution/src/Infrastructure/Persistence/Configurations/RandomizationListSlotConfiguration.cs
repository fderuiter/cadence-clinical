using Cadence.Apps.Execution.Domain.Randomization;
using Cadence.Apps.Execution.Domain.Subjects;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Execution.Infrastructure.Persistence.Configurations;

/// <summary>
/// <c>randomization_list_slots</c> (#5607): a permuted-block list, unique per scheme, stratum and position; a slot
/// is consumed by at most one allocation.
/// </summary>
public sealed class RandomizationListSlotConfiguration : IEntityTypeConfiguration<RandomizationListSlot>
{
    public void Configure(EntityTypeBuilder<RandomizationListSlot> builder)
    {
        builder.ToTable("randomization_list_slots");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.StratumKey).HasMaxLength(1024).IsRequired();
        builder.Property(x => x.ArmCiphertext).IsRequired();
        builder.HasIndex(x => new { x.SchemeId, x.StratumKey, x.Sequence }).IsUnique();
        builder.HasIndex(x => x.AllocationId).IsUnique().HasFilter("\"AllocationId\" IS NOT NULL");
        builder.HasOne<RandomizationScheme>().WithMany().HasForeignKey(x => x.SchemeId).OnDelete(DeleteBehavior.Restrict);
    }
}
