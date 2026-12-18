using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Commands;

namespace Cadence.Kernel.Recovery;

/// <summary>Capabilities required for Kernel recovery control-plane operations.</summary>
public static class RecoveryCapabilities
{
    /// <summary>Authorizes capturing a consistent backup snapshot and manifest (<c>CORE-FEAT-753</c>).</summary>
    public const string CaptureBackup = "recovery.capture";

    /// <summary>Authorizes reconciling an isolated candidate database (<c>CORE-FEAT-754</c>).</summary>
    public const string ReconcileCandidate = "recovery.reconcile";

    /// <summary>Authorizes activating a verified recovery candidate and advancing the write epoch (<c>CORE-FEAT-755</c>).</summary>
    public const string ActivateRecovery = "recovery.activate";
}

/// <summary>Registered Kernel error codes for recovery control-plane operations.</summary>
public static class RecoveryErrors
{
    /// <summary>
    /// Returned when a caller lacks authority for the requested recovery scope or operation. Intentionally generic so
    /// zero restricted records, fields, counts, or identifiers are leaked.
    /// </summary>
    public static readonly KernelError UnauthorizedScope =
        new("K.Recovery.UnauthorizedScope", 403, "The caller is not authorized for the requested recovery scope.");

    /// <summary>Returned when a backup package is missing required audit or integrity evidence.</summary>
    public static readonly KernelError IncompleteBackup =
        new("K.Recovery.IncompleteBackup", 422, "The backup package is missing required audit or integrity evidence and is ineligible for activation.");

    /// <summary>Returned when isolated candidate reconciliation detects missing evidence, broken chains, or tampered hashes.</summary>
    public static readonly KernelError ReconciliationBlocked =
        new("K.Recovery.ReconciliationBlocked", 409, "Candidate reconciliation failed integrity verification; activation is blocked.");

    /// <summary>Returned when a recovery activation request lacks a valid signed reconciliation certificate.</summary>
    public static readonly KernelError InvalidCertificate =
        new("K.Recovery.InvalidCertificate", 422, "The reconciliation certificate is missing, invalid, or does not match the candidate.");
}

/// <summary>Declared scope of a backup capture, reconciliation, or recovery activation.</summary>
/// <param name="TenantIds">Tenants covered by the recovery operation.</param>
/// <param name="StudyId">Optional study restriction within the declared scope.</param>
/// <param name="SiteId">Optional site restriction within the declared scope.</param>
/// <param name="ParticipantId">Optional participant restriction within the declared scope.</param>
/// <param name="IncludeBlindedRecords">Whether the caller requests access to blinded scope metadata (requires explicit blinding authority).</param>
public sealed record RecoveryScope(
    IReadOnlyList<TenantId> TenantIds,
    StudyId? StudyId = null,
    SiteId? SiteId = null,
    ParticipantId? ParticipantId = null,
    bool IncludeBlindedRecords = false);

/// <summary>Caller authority and scope boundaries evaluated fail-closed before any recovery operation executes.</summary>
/// <param name="Actor">Accountable operator or approver executing the operation.</param>
/// <param name="GrantedCapabilities">Capabilities granted to the caller (e.g., <see cref="RecoveryCapabilities.CaptureBackup"/>).</param>
/// <param name="AuthorizedTenants">Tenants the caller is authorized to operate on.</param>
/// <param name="AuthorizedStudies">Optional set of studies the caller is restricted to; null means unrestricted within authorized tenants.</param>
/// <param name="AuthorizedSites">Optional set of sites the caller is restricted to; null means unrestricted within authorized tenants.</param>
/// <param name="AuthorizedParticipants">Optional set of participants the caller is restricted to; null means unrestricted within authorized tenants.</param>
/// <param name="CanAccessBlindedScope">True only when the caller holds explicit authority for blinded scope operations.</param>
public sealed record RecoveryCallerContext(
    Actor Actor,
    IReadOnlySet<string> GrantedCapabilities,
    IReadOnlySet<TenantId> AuthorizedTenants,
    IReadOnlySet<StudyId>? AuthorizedStudies = null,
    IReadOnlySet<SiteId>? AuthorizedSites = null,
    IReadOnlySet<ParticipantId>? AuthorizedParticipants = null,
    bool CanAccessBlindedScope = false);

/// <summary>Completeness and activation eligibility classification of a captured backup package.</summary>
public enum BackupCompletenessStatus
{
    Complete,
    Incomplete,
    IneligibleForActivation,
}

/// <summary>SHA-256 digest and metadata for one artifact inside a backup package.</summary>
public sealed record BackupArtifactDigest(
    string RelativePath,
    string Sha256Hex,
    long ByteLength,
    string Category);

/// <summary>Per-tenant audit chain watermark captured at the backup's consistency point.</summary>
public sealed record TenantAuditWatermark(
    TenantId TenantId,
    long AuditHeadSequence,
    string AuditHeadHash,
    long LatestSealSequence,
    string? LatestSealHash,
    long AuditEntryCount,
    long IdempotencyRecordCount);

/// <summary>Per-tenant, per-schema GxP audit chain watermark captured at the backup's consistency point.</summary>
public sealed record SchemaAuditWatermark(
    TenantId TenantId,
    string SchemaName,
    long EntryCount,
    string SchemaMerkleRootSha256,
    string? LatestBlockHash,
    bool RequiresBlindingAuthority = false,
    bool BlindedScopeWithheld = false);

/// <summary>Per-tenant Core electronic signature receipt and consumed token watermark.</summary>
public sealed record SignatureReceiptWatermark(
    TenantId TenantId,
    long ReceiptCount,
    long ConsumedTokenCount,
    string ReceiptsDigestSha256);

/// <summary>Identifiable, integrity-sealed manifest for a consistent Kernel backup package (<c>CORE-FEAT-753</c>).</summary>
public sealed record BackupManifest(
    Guid BackupId,
    DateTimeOffset CapturedAtUtc,
    RecoveryScope DeclaredScope,
    string PostgresVersion,
    string ConsistencyWatermarkLsn,
    string ExportedSnapshotId,
    long ActiveRecoveryEpoch,
    IReadOnlyList<TenantAuditWatermark> TenantWatermarks,
    IReadOnlyList<BackupArtifactDigest> Artifacts,
    BackupCompletenessStatus CompletenessStatus,
    bool IsEligibleForActivation,
    IReadOnlyList<string> CompletenessFindings,
    string ManifestIntegritySeal,
    IReadOnlyList<SchemaAuditWatermark>? SchemaWatermarks = null,
    IReadOnlyList<SignatureReceiptWatermark>? SignatureWatermarks = null);

/// <summary>Request to capture a consistent Kernel backup package (<c>CORE-FEAT-753</c>).</summary>
public sealed record BackupCaptureRequest(
    RecoveryScope Scope,
    string ReasonForChange,
    IReadOnlyList<BackupArtifactDigest>? PreCapturedArtifacts = null);

/// <summary>Outcome of isolated candidate reconciliation (<c>CORE-FEAT-754</c>).</summary>
public enum ReconciliationStatus
{
    Verified,
    Blocked,
}

/// <summary>Per-version reconciliation outcome pairing a persisted clinical revision with its audit transition.</summary>
public sealed record VersionReconciliationEntry(
    TenantId TenantId,
    string AggregateType,
    string AggregateId,
    long VersionIndex,
    Guid? ActivityId,
    long? AuditSequence,
    string? AuditHash,
    bool HasMatchingAuditTransition,
    string? Discrepancy);

/// <summary>Per-receipt reconciliation outcome pairing an acknowledged write receipt with its audit transition.</summary>
public sealed record ReceiptReconciliationEntry(
    TenantId TenantId,
    string IdempotencyKey,
    string CommandType,
    Guid ActivityId,
    long? AuditSequence,
    string? AuditHash,
    bool HasMatchingAuditTransition,
    string? Discrepancy);

/// <summary>Per-tenant summary inside a candidate reconciliation report (redacted of PHI and blinded treatment data).</summary>
public sealed record TenantReconciliationSummary(
    TenantId TenantId,
    bool AuditChainIntact,
    long AuditEntriesChecked,
    long LatestSealSequence,
    bool SealCoversHead,
    int AcknowledgedReceiptsChecked,
    int PersistedVersionsChecked,
    int DiscrepancyCount,
    string? ChainProblem);

/// <summary>Signed verification certificate bound to a backup ID and candidate digest (<c>CORE-FEAT-754</c>).</summary>
public sealed record ReconciliationCertificate(
    Guid CertificateId,
    Guid BackupId,
    string CandidateDigest,
    DateTimeOffset IssuedAtUtc,
    string IssuedBy,
    long VerifiedReceipts,
    long VerifiedVersions,
    long VerifiedAuditEntries,
    string CertificateSignature);

/// <summary>Per-tenant, per-schema reconciliation summary (redacted of PHI and blinded treatment data).</summary>
public sealed record SchemaReconciliationSummary(
    TenantId TenantId,
    string SchemaName,
    bool AuditChainIntact,
    long AuditEntriesChecked,
    string SchemaMerkleRootSha256,
    long SignatureReceiptsChecked,
    long ConsumedTokensMatched,
    int DiscrepancyCount,
    bool BlindedScopeWithheld,
    string? Problem);

/// <summary>Redacted audit reference collected in application memory for cross-schema Part 11 signature linkage verification.</summary>
public sealed record VerifiedSchemaAuditReference(
    string SchemaName,
    string EntityName,
    string EntityId,
    long VersionIndex,
    string Action,
    string BlockHash);

/// <summary>Outcome produced by an <see cref="IRecoverySchemaParticipant"/> during candidate reconciliation.</summary>
public sealed record RecoverySchemaReconciliationResult(
    SchemaReconciliationSummary Summary,
    IReadOnlyList<string> BlockingReasons,
    IReadOnlyList<VerifiedSchemaAuditReference>? VerifiedAuditReferences = null);

/// <summary>Structured reconciliation report produced by <see cref="IKernelRecoveryReconciler"/> (<c>CORE-FEAT-754</c>).</summary>
public sealed record ReconciliationReport(
    Guid ReportId,
    Guid BackupId,
    string CandidateDigest,
    DateTimeOffset ReconciledAtUtc,
    ReconciliationStatus Status,
    bool ManifestIntegrityValid,
    bool EligibleForActivation,
    IReadOnlyList<TenantReconciliationSummary> Tenants,
    IReadOnlyList<ReceiptReconciliationEntry> ReceiptOutcomes,
    IReadOnlyList<VersionReconciliationEntry> VersionOutcomes,
    IReadOnlyList<string> BlockingReasons,
    ReconciliationCertificate? Certificate,
    IReadOnlyList<SchemaReconciliationSummary>? SchemaSummaries = null,
    IReadOnlyList<ProductWriteReceiptReconciliationEntry>? ProductWriteReceiptOutcomes = null,
    DateTimeOffset? ProductWriteReceiptLedgerCoverageStartUtc = null);

/// <summary>Request to activate a verified recovery candidate and fence prior write epochs (<c>CORE-FEAT-755</c>).</summary>
public sealed record RecoveryActivationRequest(
    RecoveryScope Scope,
    Guid BackupId,
    string CandidateDigest,
    ReconciliationCertificate Certificate,
    string ReasonForChange,
    bool AlignCurrentHost = true);

/// <summary>Outcome of an authorized recovery epoch activation (<c>CORE-FEAT-755</c>).</summary>
public sealed record RecoveryActivationOutcome(
    long PreviousEpoch,
    long ActiveEpoch,
    Guid BackupId,
    Guid CertificateId,
    DateTimeOffset ActivatedAtUtc,
    IReadOnlyDictionary<TenantId, long> FencingAuditSequences);

/// <summary>Readiness alignment snapshot comparing this host's epoch to the database's active recovery epoch.</summary>
public sealed record WriteAuthorityStatus(
    bool IsAligned,
    long HostEpoch,
    long ActiveDatabaseEpoch,
    string Detail);

/// <summary>
/// Exception thrown inside persistence transactions when a host's active epoch has been fenced by a newer recovery epoch.
/// </summary>
public sealed class WriteAuthorityFencedException(long hostEpoch, long activeDatabaseEpoch)
    : InvalidOperationException(
        $"Write authority fenced: host epoch {hostEpoch} does not match authoritative recovery epoch {activeDatabaseEpoch}.")
{
    /// <summary>The stale epoch held by the host attempting the write.</summary>
    public long HostEpoch { get; } = hostEpoch;

    /// <summary>The current authoritative recovery epoch recorded in <c>kernel.recovery_epochs</c>.</summary>
    public long ActiveDatabaseEpoch { get; } = activeDatabaseEpoch;
}

/// <summary>Authorizes caller scope and capability fail-closed for recovery operations.</summary>
public interface IRecoveryScopeAuthorizer
{
    /// <summary>Returns null when authorized, or <see cref="RecoveryErrors.UnauthorizedScope"/> with zero leaked details.</summary>
    KernelError? Authorize(RecoveryCallerContext caller, RecoveryScope scope, string requiredCapability);
}

/// <summary>Captures a consistent PostgreSQL 18 logical backup snapshot and signed manifest (<c>CORE-FEAT-753</c>).</summary>
public interface IKernelBackupCaptureService
{
    /// <summary>
    /// Opens a single <c>REPEATABLE READ READ ONLY</c> snapshot via <c>pg_export_snapshot()</c>, optionally invokes
    /// <paramref name="artifactExporter"/> with the exported snapshot ID while the transaction is held open, evaluates
    /// audit/integrity completeness, and returns a signed <see cref="BackupManifest"/>.
    /// </summary>
    Task<CommandResult<BackupManifest>> CaptureAsync(
        RecoveryCallerContext caller,
        BackupCaptureRequest request,
        Func<string, CancellationToken, Task<IReadOnlyList<BackupArtifactDigest>>>? artifactExporter = null,
        CancellationToken cancellationToken = default);
}

/// <summary>Reconciles an isolated candidate database against a backup manifest and acknowledged writes (<c>CORE-FEAT-754</c>).</summary>
public interface IKernelRecoveryReconciler
{
    /// <summary>
    /// Verifies manifest integrity, per-tenant audit chains and seals, acknowledged write receipts, and persisted
    /// clinical revisions, returning a structured report and signed <see cref="ReconciliationCertificate"/> when verified.
    /// </summary>
    Task<CommandResult<ReconciliationReport>> ReconcileAsync(
        RecoveryCallerContext caller,
        BackupManifest manifest,
        string candidateDigest,
        bool requireAllChainsSealed = true,
        CancellationToken cancellationToken = default);
}

/// <summary>Activates a reconciled recovery candidate by advancing the monotonic recovery epoch (<c>CORE-FEAT-755</c>).</summary>
public interface IKernelRecoveryActivationService
{
    /// <summary>
    /// Validates <c>recovery.activate</c> authority and the signed <see cref="ReconciliationCertificate"/>, atomically
    /// increments <c>kernel.recovery_epochs</c>, records the fencing event in each in-scope tenant's audit chain, and
    /// fences prior epochs.
    /// </summary>
    Task<CommandResult<RecoveryActivationOutcome>> ActivateAsync(
        RecoveryCallerContext caller,
        RecoveryActivationRequest request,
        CancellationToken cancellationToken = default);
}

/// <summary>Guards host write authority against the authoritative monotonic recovery epoch (<c>CORE-FEAT-755</c>).</summary>
public interface IKernelWriteAuthorityGuard
{
    /// <summary>The recovery epoch currently held by this host instance.</summary>
    long HostEpoch { get; }

    /// <summary>Sets this host's active epoch (used during startup alignment, activation, or stale-writer simulation).</summary>
    void SetHostEpoch(long epoch);

    /// <summary>Synchronizes this host's epoch with the current authoritative epoch in PostgreSQL.</summary>
    Task<long> SyncWithDatabaseAsync(CancellationToken cancellationToken = default);

    /// <summary>Checks whether this host's epoch matches the authoritative epoch in PostgreSQL for readiness probes.</summary>
    Task<WriteAuthorityStatus> CheckAlignmentAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Validates that this host's <see cref="HostEpoch"/> matches the authoritative epoch in
    /// <c>kernel.recovery_epochs</c> and binds transaction-local <c>cadence.writer_epoch</c> via
    /// <c>pg_catalog.set_config(..., true)</c> on an active relational transaction.
    /// Throws <see cref="WriteAuthorityFencedException"/> on mismatch.
    /// </summary>
    Task EnforceOnTransactionAsync(
        DbConnection connection,
        DbTransaction transaction,
        CancellationToken cancellationToken = default);
}

/// <summary>Acknowledged product-schema write receipt correlated against verified single-schema <c>audit_log_entries</c> (<c>CORE-NFR-704</c>).</summary>
public sealed record ProductWriteReceipt(
    TenantId TenantId,
    string SchemaName,
    string EntityName,
    string EntityId,
    long VersionIndex,
    string Action,
    string BlockHash);

/// <summary>Per-receipt reconciliation outcome for an acknowledged product-schema write (<c>CORE-NFR-704</c>).</summary>
public sealed record ProductWriteReceiptReconciliationEntry(
    TenantId TenantId,
    string SchemaName,
    string EntityName,
    string EntityId,
    long VersionIndex,
    bool HasMatchingAuditTransition,
    string? Discrepancy);

/// <summary>
/// Self-registering single-schema participant for multi-schema backup watermark capture and candidate
/// reconciliation (<c>CORE-NFR-704</c>, <c>CORE-NFR-710</c>) with zero cross-schema SQL joins.
/// </summary>
public interface IRecoverySchemaParticipant
{
    /// <summary>PostgreSQL schema or participant identifier (e.g. <c>core</c>, <c>folio</c>, <c>allocate</c>, <c>core.signatures</c>).</summary>
    string SchemaName { get; }

    /// <summary>True when accessing this schema requires explicit caller blinding authority (<c>CanAccessBlindedScope</c>).</summary>
    bool RequiresBlindingAuthority { get; }

    /// <summary>Captures a consistent per-tenant audit watermark inside the open backup snapshot transaction.</summary>
    Task<SchemaAuditWatermark> CaptureWatermarkAsync(
        DbConnection connection,
        DbTransaction transaction,
        RecoveryCallerContext caller,
        TenantId tenantId,
        CancellationToken cancellationToken = default);

    /// <summary>Optionally captures a Core signature receipt and consumed-token watermark inside the open backup snapshot transaction.</summary>
    Task<SignatureReceiptWatermark?> CaptureSignatureWatermarkAsync(
        DbConnection connection,
        DbTransaction transaction,
        RecoveryCallerContext caller,
        TenantId tenantId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<SignatureReceiptWatermark?>(null);

    /// <summary>
    /// Reconciles this participant's schema for <paramref name="tenantId"/> against its manifest watermark,
    /// returning redacted summary diagnostics and verified audit references for in-memory Part 11 linkage checks.
    /// </summary>
    Task<RecoverySchemaReconciliationResult> ReconcileSchemaAsync(
        RecoveryCallerContext caller,
        TenantId tenantId,
        SchemaAuditWatermark? expectedWatermark,
        SignatureReceiptWatermark? expectedSignatureWatermark,
        IReadOnlyList<VerifiedSchemaAuditReference> verifiedAuditReferences,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Correlates acknowledged product-schema write receipts against verified single-schema <c>audit_log_entries</c>
    /// in application memory with zero cross-schema SQL joins while preserving blinding redaction (<c>CORE-NFR-704</c>).
    /// Fails closed if receipts exist for <see cref="SchemaName"/> and the participant has not implemented receipt reconciliation.
    /// </summary>
    Task<IReadOnlyList<ProductWriteReceiptReconciliationEntry>> ReconcileWriteReceiptsAsync(
        RecoveryCallerContext caller,
        TenantId tenantId,
        IReadOnlyList<ProductWriteReceipt> expectedReceipts,
        IReadOnlyList<VerifiedSchemaAuditReference> verifiedAuditReferences,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(expectedReceipts);
        var unmatched = new List<ProductWriteReceiptReconciliationEntry>();
        foreach (ProductWriteReceipt receipt in expectedReceipts)
        {
            if (receipt.TenantId != tenantId
                || !string.Equals(receipt.SchemaName, SchemaName, StringComparison.Ordinal))
            {
                continue;
            }

            string entityName = RequiresBlindingAuthority ? "[REDACTED]" : receipt.EntityName;
            string entityId = RequiresBlindingAuthority ? "[REDACTED]" : receipt.EntityId;
            string discrepancy = RequiresBlindingAuthority
                ? "Write-receipt reconciliation is not implemented for blinded schema (details redacted)."
                : $"Recovery participant '{SchemaName}' does not implement product write-receipt reconciliation.";
            unmatched.Add(new ProductWriteReceiptReconciliationEntry(
                tenantId,
                receipt.SchemaName,
                entityName,
                entityId,
                receipt.VersionIndex,
                HasMatchingAuditTransition: false,
                Discrepancy: discrepancy));
        }

        return Task.FromResult<IReadOnlyList<ProductWriteReceiptReconciliationEntry>>(unmatched);
    }
}
