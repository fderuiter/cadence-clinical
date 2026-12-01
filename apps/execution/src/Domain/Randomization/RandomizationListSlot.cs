using System;

namespace Cadence.Apps.Execution.Domain.Randomization;

/// <summary>
/// One slot of a permuted-block list, generated when the scheme version is approved (#5607). The arm is encrypted and
/// bound to the slot's scheme, stratum and position, so slots cannot be swapped or reordered without failing to
/// decrypt. Slots are consumed in sequence order and never reused. The list is not itself audited row by row: the
/// approval entry records its size, and each consumption is audited through its <see cref="RandomizationAllocation"/>.
/// @req:PRD-SUB-001
/// </summary>
public sealed class RandomizationListSlot
{
    public Guid Id { get; private set; }
    public Guid SchemeId { get; private set; }
    public string StratumKey { get; private set; } = string.Empty;
    public int Sequence { get; private set; }
    public string ArmCiphertext { get; private set; } = string.Empty;
    public Guid? AllocationId { get; private set; }

    private RandomizationListSlot() { } // EF Core

    /// <summary>The encryption purpose of a slot's arm.</summary>
    public static string ArmPurpose(Guid schemeId, string stratumKey, int sequence) =>
        $"execution.randomization.slot:{schemeId:D}:{stratumKey}:{sequence}";

    public static RandomizationListSlot Create(Guid schemeId, string stratumKey, int sequence, string armCiphertext) =>
        new()
        {
            Id = Guid.NewGuid(),
            SchemeId = schemeId,
            StratumKey = stratumKey,
            Sequence = sequence,
            ArmCiphertext = armCiphertext,
        };

    /// <summary>Marks the slot used by <paramref name="allocationId"/>.</summary>
    public void Consume(Guid allocationId)
    {
        if (AllocationId is not null)
            throw new InvalidOperationException($"List slot {Id} is already consumed.");
        AllocationId = allocationId;
    }
}
