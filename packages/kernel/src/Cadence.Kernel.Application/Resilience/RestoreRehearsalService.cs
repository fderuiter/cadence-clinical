using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Commands;
using Cadence.Kernel.Time;

namespace Cadence.Kernel.Application.Resilience;

/// <summary>Classification of a restore rehearsal exercise (<c>WORK-NFR-707</c>).</summary>
public enum RestoreExerciseKind
{
    PreRelease,
    QuarterlyAnnex11,
}

/// <summary>Stage timing and verification result within a 60-minute RTO restore drill.</summary>
public sealed record RestoreRehearsalStage(string StageName, TimeSpan Duration, bool Passed, string Detail);

/// <summary>Auditable evidence record emitted by a completed restore rehearsal (<c>WORK-NFR-707</c>).</summary>
public sealed record RestoreRehearsalEvidence(
    Guid RehearsalId,
    RestoreExerciseKind ExerciseKind,
    string EnvironmentName,
    string OperatorId,
    DateTimeOffset StartedAt,
    DateTimeOffset CompletedAt,
    TimeSpan ElapsedRto,
    TimeSpan TargetRtoBudget,
    bool WithinRtoBudget,
    int VerifiedAcknowledgedRevisions,
    bool AuditMerkleChainIntact,
    IReadOnlyList<RestoreRehearsalStage> Stages);

/// <summary>Errors raised when a restore rehearsal fails or exceeds the 60-minute RTO budget.</summary>
public static class RestoreRehearsalErrors
{
    public static readonly KernelError Unauthorized =
        new("K.Resilience.Unauthorized", 403, "Caller lacks operations resilience rehearsal authority.");

    public static readonly KernelError RtoBudgetExceeded =
        new("K.Resilience.RtoBudgetExceeded", 500, "Critical operations restore exceeded the 60-minute RTO budget.");

    public static readonly KernelError IntegrityVerificationFailed =
        new("K.Resilience.IntegrityVerificationFailed", 500, "Restored data or audit Merkle chain verification failed.");
}

/// <summary>Delegate executing restore drill stages in a representative environment.</summary>
public interface IRestoreDrillRunner
{
    Task<RestoreRehearsalStage> CaptureConsistentBackupAsync(CancellationToken ct);

    Task<RestoreRehearsalStage> RestoreIsolatedInstanceAsync(CancellationToken ct);

    Task<(RestoreRehearsalStage Stage, int VerifiedRevisions, bool MerkleIntact)> VerifyRestoredIntegrityAsync(CancellationToken ct);
}

/// <summary>
/// Orchestrates and measures the 60-minute critical-operations restore rehearsal using <see cref="IClock"/>
/// and emits auditable recovery evidence (<c>WORK-NFR-707</c>).
/// </summary>
public sealed class RestoreRehearsalService(IRestoreDrillRunner runner, IClock clock)
{
    /// <summary>Normative 60-minute Recovery Time Objective (<c>WORK-NFR-707</c>).</summary>
    public static readonly TimeSpan TargetRtoBudget = TimeSpan.FromMinutes(60);

    public const string ExecuteRehearsalCapability = "ops.resilience.restore_rehearsal";

    public async Task<CommandResult<RestoreRehearsalEvidence>> ExecuteRehearsalAsync(
        RestoreExerciseKind kind,
        string environmentName,
        string operatorId,
        IReadOnlySet<string> operatorGrants,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(operatorGrants);
        if (!operatorGrants.Contains(ExecuteRehearsalCapability))
        {
            return RestoreRehearsalErrors.Unauthorized;
        }

        var startedAt = clock.UtcNow;
        var backupStage = await runner.CaptureConsistentBackupAsync(ct).ConfigureAwait(false);
        var restoreStage = await runner.RestoreIsolatedInstanceAsync(ct).ConfigureAwait(false);
        var (verifyStage, verifiedRevisions, merkleIntact) = await runner.VerifyRestoredIntegrityAsync(ct).ConfigureAwait(false);
        var completedAt = clock.UtcNow;
        var elapsed = completedAt - startedAt;

        var stages = new[] { backupStage, restoreStage, verifyStage };
        bool allPassed = backupStage.Passed && restoreStage.Passed && verifyStage.Passed && merkleIntact;
        if (!allPassed)
        {
            return RestoreRehearsalErrors.IntegrityVerificationFailed;
        }

        if (elapsed > TargetRtoBudget)
        {
            return RestoreRehearsalErrors.RtoBudgetExceeded;
        }

        var evidence = new RestoreRehearsalEvidence(
            Guid.CreateVersion7(startedAt),
            kind,
            environmentName,
            operatorId,
            startedAt,
            completedAt,
            elapsed,
            TargetRtoBudget,
            WithinRtoBudget: true,
            verifiedRevisions,
            merkleIntact,
            stages);

        return CommandResult<RestoreRehearsalEvidence>.Success(evidence);
    }
}
