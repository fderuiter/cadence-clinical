using System;
using System.Data;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Persistence.Background;
using Cadence.Kernel.Persistence.Tenancy;
using Cadence.Kernel.Recovery;
using Cadence.Kernel.Time;

using Npgsql;

namespace Cadence.Kernel.Persistence.Recovery;

/// <summary>
/// Authorized recovery activation workflow (<c>CORE-FEAT-755</c>). Validates <c>recovery.activate</c> scope
/// authority and the signed <see cref="ReconciliationCertificate"/>, atomically advances
/// <c>kernel.recovery_epochs</c>, records a fencing audit entry in each in-scope tenant's Merkle audit chain, and
/// fences all prior write epochs.
/// </summary>
internal sealed class KernelRecoveryActivationService(
    KernelConnectionString connectionString,
    IRecoveryScopeAuthorizer scopeAuthorizer,
    RecoveryManifestSigner signer,
    KernelWriteAuthorityGuard writeAuthorityGuard,
    IClock clock) : IKernelRecoveryActivationService
{
    /// <inheritdoc />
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
            || request.ReasonForChange.Trim().Length < KernelCommandPipeline.MinimumReasonLength)
        {
            return KernelErrors.ReasonForChangeRequired;
        }

        if (request.Certificate is null
            || request.Certificate.BackupId != request.BackupId
            || !string.Equals(request.Certificate.CandidateDigest, request.CandidateDigest, StringComparison.Ordinal)
            || !signer.VerifyCertificateSignature(request.Certificate))
        {
            return RecoveryErrors.InvalidCertificate;
        }

        var activatedAt = KernelTimestamps.ToStoredPrecision(clock.UtcNow);

        await using var connection = new NpgsqlConnection(connectionString.Value);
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
            RecoveryEpochSql.WriterEpochSetting,
            TenantIsolationSql.TenantSetting,
            cancellationToken).ConfigureAwait(false);

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);

        if (request.AlignCurrentHost)
        {
            writeAuthorityGuard.SetHostEpoch(outcome.ActiveEpoch);
        }

        return CommandResult<RecoveryActivationOutcome>.Success(outcome);
    }
}
