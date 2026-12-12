using System;
using System.Collections.Generic;

using Cadence.Kernel.Evidence;
using Cadence.Kernel.Recovery;

namespace Cadence.Security.Audit;

/// <summary>
/// Pure, DB-free offline verifier for exported Kernel audit streams against an externally held, asymmetrically
/// signed <see cref="AuditCheckpointEnvelope"/> (<c>PLAT-FEAT-703</c> Req 5).
/// Uses only the caller-supplied public PEM key and expected cutoff—never trusts the live database or holds signing keys.
/// </summary>
public sealed class AuditCheckpointVerifier : IAuditCheckpointVerifier
{
    /// <summary>Singleton stateless verifier instance.</summary>
    public static readonly AuditCheckpointVerifier Instance = new();

    /// <inheritdoc />
    public AuditCheckpointVerificationResult Verify(
        AuditCheckpointEnvelope checkpoint,
        IReadOnlyList<AuditEvidenceEntry> entries,
        string publicKeyPem,
        DateTimeOffset? expectedCutoffAtUtc = null)
    {
        if (checkpoint is null)
        {
            return AuditCheckpointVerificationResult.Invalid("checkpoint_missing", "Audit checkpoint envelope is required.");
        }

        if (entries is null)
        {
            return AuditCheckpointVerificationResult.Invalid("entries_missing", "Exported audit entry stream is required.");
        }

        if (!AuditCheckpointCrypto.VerifyEnvelopeSignature(checkpoint, publicKeyPem, out string? signatureError))
        {
            return AuditCheckpointVerificationResult.Invalid(
                "invalid_signature",
                signatureError ?? "Audit checkpoint asymmetric signature verification failed.");
        }

        if (expectedCutoffAtUtc is { } expectedCutoff)
        {
            string actualCutoffText = KernelAuditCanonicalHash.FormatTime(checkpoint.CutoffAtUtc);
            string expectedCutoffText = KernelAuditCanonicalHash.FormatTime(expectedCutoff);
            if (!string.Equals(actualCutoffText, expectedCutoffText, StringComparison.Ordinal))
            {
                return AuditCheckpointVerificationResult.Invalid(
                    "cutoff_mismatch",
                    $"Checkpoint cutoff '{actualCutoffText}' does not match expected cutoff '{expectedCutoffText}'.");
            }
        }

        string expectedPredecessor = KernelAuditCanonicalHash.Genesis;
        long verifiedCount = 0;

        for (int i = 0; i < entries.Count; i++)
        {
            AuditEvidenceEntry entry = entries[i];
            long expectedSequence = i + 1L;

            if (entry.Sequence != expectedSequence)
            {
                string code = entry.Sequence > expectedSequence ? "sequence_missing" : "sequence_out_of_order";
                return AuditCheckpointVerificationResult.Invalid(
                    code,
                    $"Expected sequence {expectedSequence} at stream position {i + 1}, but found sequence {entry.Sequence}.",
                    failedAtSequence: expectedSequence,
                    verifiedEntryCount: verifiedCount);
            }

            if (!string.Equals(entry.PredecessorHash, expectedPredecessor, StringComparison.Ordinal))
            {
                return AuditCheckpointVerificationResult.Invalid(
                    "predecessor_mismatch",
                    $"Entry at sequence {entry.Sequence} has predecessor hash '{entry.PredecessorHash}' instead of expected '{expectedPredecessor}'.",
                    failedAtSequence: entry.Sequence,
                    verifiedEntryCount: verifiedCount);
            }

            var hashInput = new KernelAuditHashInput(
                checkpoint.TenantId,
                entry.Sequence,
                entry.RecordedAt,
                entry.OccurredValid,
                entry.ActorId,
                entry.DelegatedClientId,
                entry.Action,
                entry.Outcome,
                entry.AggregateType,
                entry.AggregateId,
                entry.AggregateVersion,
                entry.ReasonForChange,
                entry.ActivityId,
                entry.Changes,
                entry.PredecessorHash,
                entry.HashVersion);

            string recomputedHash = KernelAuditCanonicalHash.Compute(in hashInput);
            if (!string.Equals(recomputedHash, entry.Hash, StringComparison.Ordinal))
            {
                return AuditCheckpointVerificationResult.Invalid(
                    "hash_mismatch",
                    $"Entry at sequence {entry.Sequence} failed canonical hash recomputation.",
                    failedAtSequence: entry.Sequence,
                    verifiedEntryCount: verifiedCount);
            }

            expectedPredecessor = entry.Hash;
            verifiedCount++;
        }

        if (verifiedCount != checkpoint.EntryCount)
        {
            long failedSequence = verifiedCount < checkpoint.EntryCount ? verifiedCount + 1 : checkpoint.EntryCount + 1;
            return AuditCheckpointVerificationResult.Invalid(
                "terminal_count_mismatch",
                $"Stream contains {verifiedCount} entries, but checkpoint covers {checkpoint.EntryCount} entries.",
                failedAtSequence: failedSequence,
                verifiedEntryCount: verifiedCount);
        }

        if (!string.Equals(expectedPredecessor, checkpoint.FinalDigest, StringComparison.Ordinal))
        {
            return AuditCheckpointVerificationResult.Invalid(
                "terminal_digest_mismatch",
                $"Stream terminal digest '{expectedPredecessor}' does not match checkpoint final digest '{checkpoint.FinalDigest}'.",
                failedAtSequence: verifiedCount,
                verifiedEntryCount: verifiedCount);
        }

        return AuditCheckpointVerificationResult.Valid(verifiedCount);
    }
}
