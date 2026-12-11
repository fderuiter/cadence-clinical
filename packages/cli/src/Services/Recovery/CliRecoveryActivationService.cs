using System;
using System.Data;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Commands;
using Cadence.Kernel.Recovery;
using Cadence.Kernel.Time;

using Npgsql;

namespace Cadence.Cli.Services.Recovery;

/// <summary>
/// Native AOT-compatible <see cref="IKernelRecoveryActivationService"/> backed by Npgsql (<c>CORE-FEAT-755</c>).
/// Validates <c>recovery.activate</c> authority and the signed <see cref="ReconciliationCertificate"/>, monotonically
/// advances <c>kernel.recovery_epochs</c>, records a <c>RecoveryEpochActivated</c> audit link per in-scope tenant,
/// and verifies write-authority fencing alignment.
/// </summary>
public sealed class CliRecoveryActivationService(
    string connectionString,
    IRecoveryScopeAuthorizer scopeAuthorizer,
    CliRecoverySigner signer,
    IClock? clock = null) : IKernelRecoveryActivationService
{
    private static readonly KernelError ReasonForChangeRequired =
        new("K.ReasonForChangeRequired", 400, "A reason for change is required for every mutation.");

    private readonly IClock _clock = clock ?? SystemClock.Instance;

    public async Task<CommandResult<RecoveryActivationOutcome>> ActivateAsync(
        RecoveryCallerContext caller,
        RecoveryActivationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (scopeAuthorizer.Authorize(caller, request.Scope, RecoveryCapabilities.ActivateRecovery) is { } denial)
        {
            return denial;
        }

        if (string.IsNullOrWhiteSpace(request.ReasonForChange)
            || request.ReasonForChange.Trim().Length < RecoveryActivationShared.MinimumReasonLength)
        {
            return ReasonForChangeRequired;
        }

        if (request.Certificate is null
            || request.Certificate.BackupId != request.BackupId
            || !string.Equals(request.Certificate.CandidateDigest, request.CandidateDigest, StringComparison.Ordinal)
            || !signer.VerifyCertificateSignature(request.Certificate))
        {
            return RecoveryErrors.InvalidCertificate;
        }

        var activatedAt = KernelTimestamps.ToStoredPrecision(_clock.UtcNow);

        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection
            .BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken)
            .ConfigureAwait(false);

        var outcome = await RecoveryActivationShared.ActivateInTransactionAsync(
            connection,
            transaction,
            caller,
            request,
            activatedAt,
            CliKernelAuditVerifier.WriterEpochSetting,
            CliKernelAuditVerifier.TenantSetting,
            cancellationToken).ConfigureAwait(false);

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);

        return CommandResult<RecoveryActivationOutcome>.Success(outcome);
    }

    /// <summary>Verifies that PostgreSQL's authoritative <c>kernel.recovery_epochs</c> matches <paramref name="expectedEpoch"/>.</summary>
    public async Task<WriteAuthorityStatus> VerifyWriteAuthorityAlignmentAsync(
        long expectedEpoch,
        CancellationToken cancellationToken = default)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand("SELECT COALESCE(MAX(epoch_number), 0) FROM kernel.recovery_epochs", connection);
        var scalar = await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        var activeEpoch = Convert.ToInt64(scalar, CultureInfo.InvariantCulture);

        var aligned = expectedEpoch == activeEpoch;
        var detail = aligned
            ? $"Write authority aligned at recovery epoch {activeEpoch}."
            : $"Write authority fenced: expected epoch {expectedEpoch} does not match authoritative epoch {activeEpoch}.";

        return new WriteAuthorityStatus(aligned, expectedEpoch, activeEpoch, detail);
    }
}
