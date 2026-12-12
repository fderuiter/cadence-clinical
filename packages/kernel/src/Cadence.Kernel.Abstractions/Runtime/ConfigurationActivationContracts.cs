using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Cadence.Kernel.Runtime;

/// <summary>Reference to a secret or environment binding required by a candidate configuration revision.</summary>
/// <param name="Key">Logical configuration key (e.g., <c>Security:GatewaySecret</c>).</param>
/// <param name="Provider">Secret provider name (e.g., <c>env</c>, <c>keyvault</c>, <c>kms</c>).</param>
/// <param name="ReferenceUri">Provider-specific reference identifier; never contains raw secret material.</param>
/// <param name="Required">True when the binding is mandatory for activation.</param>
public sealed record SecretBindingReference(
    string Key,
    string Provider,
    string ReferenceUri,
    bool Required = true);

/// <summary>Outcome of probing a single <see cref="SecretBindingReference"/> without exposing secret values.</summary>
/// <param name="Key">Logical configuration key checked.</param>
/// <param name="IsReachable">True when the binding resolves to a non-empty reachable value.</param>
/// <param name="Reason">Safe diagnostic explanation free of secret material.</param>
public sealed record SecretBindingCheckResult(
    string Key,
    bool IsReachable,
    string Reason);

/// <summary>Candidate configuration revision submitted for controlled activation (<c>CORE-FEAT-751</c>).</summary>
/// <param name="RevisionId">Unique immutable revision identifier (e.g., <c>cfg-2026.12.12-001</c>).</param>
/// <param name="EnvironmentName">Target runtime environment (e.g., <c>production</c>, <c>staging</c>).</param>
/// <param name="SchemaVersion">Declared configuration schema version checked for compatibility.</param>
/// <param name="ContentSha256">Hex-encoded SHA-256 digest of the canonical configuration document.</param>
/// <param name="SecretBindings">Secret/environment references that must resolve before activation.</param>
/// <param name="SubmittedBy">Authenticated actor submitting the activation request.</param>
/// <param name="ChangeReason">Auditable reason for the configuration change.</param>
public sealed record ConfigurationRevisionCandidate(
    string RevisionId,
    string EnvironmentName,
    string SchemaVersion,
    string ContentSha256,
    IReadOnlyList<SecretBindingReference> SecretBindings,
    string SubmittedBy,
    string ChangeReason);

/// <summary>Durable outcome status of a configuration activation attempt.</summary>
public enum ConfigurationActivationStatus
{
    /// <summary>Candidate passed compatibility and secret-reachability checks and became active.</summary>
    Activated = 0,

    /// <summary>Candidate failed schema compatibility validation; prior approved revision remains active.</summary>
    RejectedCompatibility = 1,

    /// <summary>Candidate contained unresolved or unreachable secret bindings; prior approved revision remains active.</summary>
    RejectedUnresolvedSecret = 2,

    /// <summary>Candidate failed structural or digest validation; prior approved revision remains active.</summary>
    RejectedInvalidCandidate = 3,
}

/// <summary>Immutable configuration revision activation/rejection row persisted in <c>kernel.configuration_revisions</c>.</summary>
/// <param name="RecordId">Unique row identifier.</param>
/// <param name="TenantId">Owning tenant identifier (forced PostgreSQL RLS).</param>
/// <param name="RevisionId">Candidate or activated revision identifier.</param>
/// <param name="EnvironmentName">Target runtime environment.</param>
/// <param name="SchemaVersion">Declared configuration schema version.</param>
/// <param name="ContentSha256">Canonical SHA-256 digest of the configuration payload.</param>
/// <param name="Status">Activation or rejection outcome.</param>
/// <param name="PreviousRevisionId">The approved revision that was active immediately before this attempt.</param>
/// <param name="ActorId">Authenticated actor who initiated activation.</param>
/// <param name="Reason">Auditable activation or rejection reason.</param>
/// <param name="RecordedAtUtc">UTC timestamp recorded via injected <c>IClock</c>.</param>
public sealed record ConfigurationRevisionRecord(
    Guid RecordId,
    TenantId TenantId,
    string RevisionId,
    string EnvironmentName,
    string SchemaVersion,
    string ContentSha256,
    ConfigurationActivationStatus Status,
    string? PreviousRevisionId,
    string ActorId,
    string Reason,
    DateTimeOffset RecordedAtUtc);

/// <summary>Result returned by <see cref="IConfigurationActivationGuard.ActivateAsync"/>.</summary>
/// <param name="Succeeded">True when the candidate revision was atomically activated.</param>
/// <param name="Status">Structured activation outcome.</param>
/// <param name="ActiveRevisionId">Revision ID currently enforced after the call (retains prior approved revision on failure).</param>
/// <param name="CandidateRevisionId">Candidate revision ID that was evaluated.</param>
/// <param name="Reason">Safe explanation of the activation decision.</param>
/// <param name="FailedBindings">Keys of any unresolved or unreachable secret bindings.</param>
/// <param name="AuditRecordId">Identifier of the immutable audit row persisted in <c>kernel.configuration_revisions</c>.</param>
public sealed record ConfigurationActivationResult(
    bool Succeeded,
    ConfigurationActivationStatus Status,
    string? ActiveRevisionId,
    string CandidateRevisionId,
    string Reason,
    IReadOnlyList<string> FailedBindings,
    Guid AuditRecordId);

/// <summary>Verifies whether a secret binding reference is resolvable and reachable without returning the secret value.</summary>
public interface ISecretBindingReachabilityChecker
{
    /// <summary>Checks reachability of <paramref name="binding"/>.</summary>
    Task<SecretBindingCheckResult> CheckAsync(
        SecretBindingReference binding,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Validates candidate configuration revisions for schema compatibility and secret-reference reachability before atomic
/// activation, failing closed and retaining the last approved revision on any invalid or unresolved binding (<c>CORE-FEAT-751</c>).
/// </summary>
public interface IConfigurationActivationGuard
{
    /// <summary>Validates and atomically activates <paramref name="candidate"/>, or records a fail-closed rejection.</summary>
    Task<ConfigurationActivationResult> ActivateAsync(
        TenantId tenantId,
        ConfigurationRevisionCandidate candidate,
        CancellationToken cancellationToken = default);

    /// <summary>Returns the most recently activated approved configuration revision for <paramref name="environmentName"/>.</summary>
    Task<ConfigurationRevisionRecord?> GetActiveRevisionAsync(
        TenantId tenantId,
        string environmentName,
        CancellationToken cancellationToken = default);

    /// <summary>Lists immutable configuration activation and rejection history for <paramref name="environmentName"/>.</summary>
    Task<IReadOnlyList<ConfigurationRevisionRecord>> ListHistoryAsync(
        TenantId tenantId,
        string environmentName,
        CancellationToken cancellationToken = default);
}
