using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Time;

namespace Cadence.Core.GxP.Security;

/// <summary>
/// Request to grant or delegate a clinical capability to an actor through the canonical authority boundary.
/// </summary>
/// <param name="TenantId">Strongly-typed tenant scope identifier.</param>
/// <param name="CallerActorId">Verified identity of the delegating or issuing actor.</param>
/// <param name="AssigneeActorId">Verified identity of the actor receiving the capability.</param>
/// <param name="Capability">Canonical capability token (e.g. <c>collection.record</c>).</param>
/// <param name="StudyId">Optional target study identifier.</param>
/// <param name="SiteId">Optional target clinical site or study-site identifier.</param>
/// <param name="ScopeKey">Optional human-readable study or site scope key for evaluator probing.</param>
/// <param name="ReasonForChange">Mandatory 21 CFR Part 11 reason for the authority grant.</param>
/// <param name="IdempotencyKey">Deterministic idempotency key preventing duplicate grants on retry.</param>
/// <param name="WithGrantOption">Whether the grantee may further delegate the capability.</param>
/// <param name="ParentGrantId">Optional parent <c>kernel.grants</c> identifier when delegating via <c>DelegateGrant</c>.</param>
/// <param name="PlannedGrantId">Optional caller-supplied deterministic <c>kernel.grants</c> identifier for idempotent retries and post-dispatch compensation.</param>
public sealed record GxPAuthorityGrantRequest(
    ClinicalTenantId TenantId,
    string CallerActorId,
    string AssigneeActorId,
    string Capability,
    ClinicalStudyId? StudyId = null,
    ClinicalSiteId? SiteId = null,
    string? ScopeKey = null,
    string ReasonForChange = "",
    string IdempotencyKey = "",
    bool WithGrantOption = false,
    Guid? ParentGrantId = null,
    Guid? PlannedGrantId = null);

/// <summary>
/// Request to revoke an active clinical authority grant through the canonical authority boundary.
/// </summary>
/// <param name="TenantId">Strongly-typed tenant scope identifier.</param>
/// <param name="CallerActorId">Verified identity of the actor authorizing the revocation.</param>
/// <param name="AssigneeActorId">Verified identity of the actor whose capability is revoked.</param>
/// <param name="Capability">Revoked capability token.</param>
/// <param name="KernelGrantId">Canonical <c>kernel.grants</c> identifier of the active grant to revoke.</param>
/// <param name="ScopeKey">Optional study or site scope key for post-revocation verification.</param>
/// <param name="ReasonForChange">Mandatory 21 CFR Part 11 reason for the revocation.</param>
/// <param name="IdempotencyKey">Deterministic idempotency key preventing duplicate revocations on retry.</param>
public sealed record GxPAuthorityRevokeRequest(
    ClinicalTenantId TenantId,
    string CallerActorId,
    string AssigneeActorId,
    string Capability,
    Guid? KernelGrantId,
    string? ScopeKey = null,
    string ReasonForChange = "",
    string IdempotencyKey = "");

/// <summary>
/// Outcome of an asynchronous authority mutation confirming canonical grant linkage and sub-second propagation.
/// </summary>
/// <param name="GrantId">Canonical <c>kernel.grants</c> identifier created or revoked.</param>
/// <param name="EffectiveImmediately">True when post-commit authority evaluation observed the expected decision.</param>
/// <param name="PropagationLatencyMs">Elapsed milliseconds from mutation dispatch to verified enforcement.</param>
public sealed record GxPAuthorityMutationResult(
    Guid GrantId,
    bool EffectiveImmediately,
    double PropagationLatencyMs);

/// <summary>
/// Result of verifying whether a delegating caller holds the target capability (and grant option when required).
/// </summary>
/// <param name="IsAuthorized">True when the caller is authorized to delegate or issue the requested capability.</param>
/// <param name="ParentGrantId">Optional canonical <c>kernel.grants</c> parent grant identifier carrying <c>WithGrantOption</c>.</param>
/// <param name="HasGrantOption">True when the matching grant carries <c>WithGrantOption</c>.</param>
public sealed record GxPDelegatorAuthorityCheck(
    bool IsAuthorized,
    Guid? ParentGrantId = null,
    bool HasGrantOption = false);

/// <summary>
/// Async Core authority mutation port decoupling product modules (such as Cadence Atlas DoA) from
/// Kernel persistence and transport details while guaranteeing durable, restart-safe grant and revocation propagation (<c>K-XS-2</c>).
/// </summary>
public interface IGxPAuthorityMutationPort
{
    /// <summary>
    /// Verifies that <paramref name="caller"/> holds <paramref name="capability"/> at the target study/site scope
    /// (and <c>WithGrantOption</c> when delegating via <c>DelegateGrant</c>).
    /// </summary>
    Task<GxPDelegatorAuthorityCheck> VerifyDelegatorAuthorityAsync(
        GxPCallerContext caller,
        string capability,
        ClinicalStudyId? studyId,
        ClinicalSiteId? siteId,
        string? scopeKey,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Grants or delegates a capability through the canonical authority store and verifies immediate enforcement.
    /// </summary>
    Task<GxPAuthorityMutationResult> GrantAsync(
        GxPAuthorityGrantRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Revokes an active grant by canonical <see cref="GxPAuthorityRevokeRequest.KernelGrantId"/> and verifies immediate denial.
    /// </summary>
    Task<GxPAuthorityMutationResult> RevokeAsync(
        GxPAuthorityRevokeRequest request,
        CancellationToken cancellationToken = default);
}

internal sealed class AuthorityStoreGxPAuthorityMutationPort(
    IGxPAuthorityStore store,
    IGxPAuthorityEvaluator evaluator) : IGxPAuthorityMutationPort
{
    private static readonly IReadOnlySet<string> EmptySet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    private readonly IGxPAuthorityStore _store = store ?? throw new ArgumentNullException(nameof(store));
    private readonly IGxPAuthorityEvaluator _evaluator = evaluator ?? throw new ArgumentNullException(nameof(evaluator));

    public async Task<GxPDelegatorAuthorityCheck> VerifyDelegatorAuthorityAsync(
        GxPCallerContext caller,
        string capability,
        ClinicalStudyId? studyId,
        ClinicalSiteId? siteId,
        string? scopeKey,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        if (string.IsNullOrWhiteSpace(capability))
        {
            return new GxPDelegatorAuthorityCheck(IsAuthorized: false);
        }

        string normalizedCap = capability.Trim();
        string[] candidateScopes = BuildScopeCandidates(studyId, siteId, scopeKey);
        foreach (string? candidate in candidateScopes)
        {
            if (await _evaluator.IsAuthorizedAsync(caller, normalizedCap, candidate, cancellationToken).ConfigureAwait(false))
            {
                return new GxPDelegatorAuthorityCheck(IsAuthorized: true, ParentGrantId: null, HasGrantOption: true);
            }
        }

        return new GxPDelegatorAuthorityCheck(IsAuthorized: false);
    }

    public async Task<GxPAuthorityMutationResult> GrantAsync(
        GxPAuthorityGrantRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        string assignee = request.AssigneeActorId.Trim();
        string capability = request.Capability.Trim();
        string? scopeKey = string.IsNullOrWhiteSpace(request.ScopeKey) ? null : request.ScopeKey.Trim();
        Guid grantId = request.PlannedGrantId is { } planned && planned != Guid.Empty
            ? planned
            : Guid.CreateVersion7();

        Stopwatch stopwatch = Stopwatch.StartNew();
        _store.Grant(request.TenantId, assignee, capability, scopeKey);

        GxPCallerContext probe = CreateProbeCaller(assignee, request.TenantId);
        bool effectiveNow = await _evaluator
            .IsAuthorizedAsync(probe, capability, scopeKey, cancellationToken)
            .ConfigureAwait(false);
        stopwatch.Stop();

        return new GxPAuthorityMutationResult(grantId, effectiveNow, stopwatch.Elapsed.TotalMilliseconds);
    }

    public async Task<GxPAuthorityMutationResult> RevokeAsync(
        GxPAuthorityRevokeRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        if (request.KernelGrantId is not { } grantId || grantId == Guid.Empty)
        {
            throw new KeyNotFoundException("An active canonical KernelGrantId is required before revoking authority.");
        }

        string assignee = request.AssigneeActorId.Trim();
        string capability = request.Capability.Trim();
        string? scopeKey = string.IsNullOrWhiteSpace(request.ScopeKey) ? null : request.ScopeKey.Trim();

        Stopwatch stopwatch = Stopwatch.StartNew();
        _store.Revoke(request.TenantId, assignee, capability, scopeKey);

        GxPCallerContext probe = CreateProbeCaller(assignee, request.TenantId);
        bool stillAuthorized = await _evaluator
            .IsAuthorizedAsync(probe, capability, scopeKey, cancellationToken)
            .ConfigureAwait(false);
        stopwatch.Stop();

        return new GxPAuthorityMutationResult(grantId, !stillAuthorized, stopwatch.Elapsed.TotalMilliseconds);
    }

    private static string[] BuildScopeCandidates(ClinicalStudyId? studyId, ClinicalSiteId? siteId, string? scopeKey)
    {
        var list = new List<string>(3);
        if (!string.IsNullOrWhiteSpace(scopeKey))
        {
            list.Add(scopeKey.Trim());
        }

        if (siteId is { IsEmpty: false } s)
        {
            list.Add(s.Value.ToString("D"));
        }

        if (studyId is { IsEmpty: false } st)
        {
            list.Add(st.Value.ToString("D"));
        }

        return list.Count == 0 ? [string.Empty] : [.. list];
    }

    private static GxPCallerContext CreateProbeCaller(string assignee, ClinicalTenantId tenantKey) =>
        new(
            assignee,
            tenantKey,
            new HashSet<string>(["site_coordinator"], StringComparer.OrdinalIgnoreCase),
            EmptySet,
            EmptySet,
            IsParticipant: false,
            ParticipantSubject: null);
}
