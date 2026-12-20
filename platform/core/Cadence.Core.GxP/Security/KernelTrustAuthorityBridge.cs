using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Time;
using Cadence.Kernel;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Execution;
using Cadence.Kernel.Trust;

namespace Cadence.Core.GxP.Security;

/// <summary>
/// Durable PostgreSQL-backed <see cref="IGxPAuthorityMutationPort"/> bridging Core/Atlas Delegation of Authority
/// mutations directly into canonical Clinical Kernel <c>kernel.grants</c> via <see cref="IKernelCommandSender"/>
/// (<see cref="IssueGrant"/> / <see cref="DelegateGrant"/> / <see cref="RevokeGrant"/>) and verifying live enforcement
/// against <see cref="IKernelTrustReader"/> and <see cref="IGxPAuthorityEvaluator"/>.
/// </summary>
public sealed class KernelTrustAuthorityBridge(
    IKernelCommandSender commandSender,
    IKernelTrustReader trustReader,
    IGxPAuthorityEvaluator authorityEvaluator,
    IGxPClock clock,
    IStudyDirectory studyDirectory) : IGxPAuthorityMutationPort
{
    private static readonly IReadOnlySet<string> EmptySet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    private readonly IKernelCommandSender _commandSender = commandSender ?? throw new ArgumentNullException(nameof(commandSender));
    private readonly IKernelTrustReader _trustReader = trustReader ?? throw new ArgumentNullException(nameof(trustReader));
    private readonly IGxPAuthorityEvaluator _authorityEvaluator = authorityEvaluator ?? throw new ArgumentNullException(nameof(authorityEvaluator));
    private readonly IGxPClock _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    private readonly IStudyDirectory _studyDirectory = studyDirectory ?? throw new ArgumentNullException(nameof(studyDirectory));

    /// <inheritdoc />
    public async Task<GxPDelegatorAuthorityCheck> VerifyDelegatorAuthorityAsync(
        GxPCallerContext caller,
        string capability,
        ClinicalStudyId? studyId,
        ClinicalSiteId? siteId,
        string? scopeKey,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        if (string.IsNullOrWhiteSpace(caller.ActorId) || caller.TenantId.IsEmpty || string.IsNullOrWhiteSpace(capability))
        {
            return new GxPDelegatorAuthorityCheck(IsAuthorized: false);
        }

        string normalizedCap = capability.Trim();
        DateTimeOffset now = _clock.UtcNow;
        IReadOnlyList<KernelGrantReadModel> grants = await _trustReader
            .ListGrantsAsync(
                new TenantId(caller.TenantId.Value),
                new KernelGrantQuery(
                    ValidAt: now,
                    KnownAt: now,
                    GranteeId: caller.ActorId.Trim(),
                    IncludeInactive: false),
                cancellationToken)
            .ConfigureAwait(false);

        List<KernelGrantReadModel> matchingGrants = grants
            .Where(g => IsGrantMatching(g, normalizedCap, studyId, siteId, scopeKey))
            .ToList();

        KernelGrantReadModel? delegableParent = matchingGrants
            .OrderByDescending(static g => g.ScopeLevel)
            .FirstOrDefault(static g => g.WithGrantOption);
        if (delegableParent is not null)
        {
            return new GxPDelegatorAuthorityCheck(
                IsAuthorized: true,
                ParentGrantId: delegableParent.GrantId.Value,
                HasGrantOption: true);
        }

        bool holdsGrantIssue = grants.Any(g => IsGrantMatching(g, "grant.issue", studyId, siteId, scopeKey));
        if (matchingGrants.Count > 0 && holdsGrantIssue)
        {
            return new GxPDelegatorAuthorityCheck(
                IsAuthorized: true,
                ParentGrantId: null,
                HasGrantOption: false);
        }

        return new GxPDelegatorAuthorityCheck(IsAuthorized: false);
    }

    /// <inheritdoc />
    public async Task<GxPAuthorityMutationResult> GrantAsync(
        GxPAuthorityGrantRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        if (request.TenantId.IsEmpty)
        {
            throw new ArgumentException("TenantId must be non-empty.", nameof(request));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(request.AssigneeActorId);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Capability);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ReasonForChange);

        var tenantId = new TenantId(request.TenantId.Value);
        Guid rawGrantId = request.PlannedGrantId is { } planned && planned != Guid.Empty
            ? planned
            : Guid.CreateVersion7();
        var grantId = GrantId.FromGuid(rawGrantId);
        var grantee = Actor.Person(request.AssigneeActorId.Trim());
        string capability = request.Capability.Trim();
        string reason = request.ReasonForChange.Trim();
        string idempotencyKey = string.IsNullOrWhiteSpace(request.IdempotencyKey)
            ? $"atlas-doa-grant:{grantId.Value:D}"
            : request.IdempotencyKey.Trim();
        DateTimeOffset now = _clock.UtcNow;

        AuthorityScope scope = await ResolveTargetScopeAsync(
            tenantId,
            request.StudyId,
            request.SiteId,
            cancellationToken).ConfigureAwait(false);

        Stopwatch stopwatch = Stopwatch.StartNew();
        CommandResult<GrantState> result = await DispatchGrantAsync(
            tenantId,
            grantId,
            request.ParentGrantId is { } parent && parent != Guid.Empty ? GrantId.FromGuid(parent) : null,
            grantee,
            capability,
            scope,
            now,
            request.WithGrantOption,
            idempotencyKey,
            reason,
            cancellationToken).ConfigureAwait(false);

        if (!result.IsSuccess || result.Value is null)
        {
            throw MapKernelError(result.Error ?? KernelErrors.AuthorizationDenied);
        }

        string? probeScope = ResolveProbeScope(request.ScopeKey, scope, request.SiteId, request.StudyId);
        GxPCallerContext probe = CreateProbeCaller(request.AssigneeActorId.Trim(), request.TenantId);
        bool effectiveNow = await _authorityEvaluator
            .IsAuthorizedAsync(probe, capability, probeScope, cancellationToken)
            .ConfigureAwait(false);
        stopwatch.Stop();

        return new GxPAuthorityMutationResult(result.Value.GrantId.Value, effectiveNow, stopwatch.Elapsed.TotalMilliseconds);
    }

    /// <inheritdoc />
    public async Task<GxPAuthorityMutationResult> RevokeAsync(
        GxPAuthorityRevokeRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        if (request.TenantId.IsEmpty)
        {
            throw new ArgumentException("TenantId must be non-empty.", nameof(request));
        }

        if (request.KernelGrantId is not { } kernelGrantId || kernelGrantId == Guid.Empty)
        {
            throw new KeyNotFoundException("An active canonical KernelGrantId is required before revoking authority.");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(request.AssigneeActorId);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Capability);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ReasonForChange);

        var tenantId = new TenantId(request.TenantId.Value);
        var grantId = GrantId.FromGuid(kernelGrantId);
        string idempotencyKey = string.IsNullOrWhiteSpace(request.IdempotencyKey)
            ? $"atlas-doa-revoke:{kernelGrantId:D}"
            : request.IdempotencyKey.Trim();
        DateTimeOffset now = _clock.UtcNow;

        Stopwatch stopwatch = Stopwatch.StartNew();
        CommandResult<GrantState> result = await _commandSender
            .SendAsync(
                new RevokeGrant(
                    tenantId,
                    grantId,
                    now,
                    idempotencyKey,
                    request.ReasonForChange.Trim()),
                cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        if (!result.IsSuccess)
        {
            throw MapKernelError(result.Error ?? KernelErrors.AuthorizationDenied);
        }

        GxPCallerContext probe = CreateProbeCaller(request.AssigneeActorId.Trim(), request.TenantId);
        string? probeScope = string.IsNullOrWhiteSpace(request.ScopeKey) ? null : request.ScopeKey.Trim();
        bool stillAuthorized = await _authorityEvaluator
            .IsAuthorizedAsync(probe, request.Capability.Trim(), probeScope, cancellationToken)
            .ConfigureAwait(false);
        stopwatch.Stop();

        return new GxPAuthorityMutationResult(kernelGrantId, !stillAuthorized, stopwatch.Elapsed.TotalMilliseconds);
    }

    private async Task<CommandResult<GrantState>> DispatchGrantAsync(
        TenantId tenantId,
        GrantId grantId,
        GrantId? parentGrantId,
        Actor grantee,
        string capability,
        AuthorityScope scope,
        DateTimeOffset validFrom,
        bool withGrantOption,
        string idempotencyKey,
        string reason,
        CancellationToken cancellationToken) =>
        parentGrantId is { } parent
            ? await _commandSender.SendAsync(
                new DelegateGrant(
                    tenantId,
                    grantId,
                    parent,
                    grantee,
                    capability,
                    RoleId: null,
                    scope,
                    validFrom,
                    ValidTo: null,
                    withGrantOption,
                    idempotencyKey,
                    reason),
                cancellationToken: cancellationToken).ConfigureAwait(false)
            : await _commandSender.SendAsync(
                new IssueGrant(
                    tenantId,
                    grantId,
                    grantee,
                    capability,
                    RoleId: null,
                    scope,
                    validFrom,
                    ValidTo: null,
                    withGrantOption,
                    idempotencyKey,
                    reason),
                cancellationToken: cancellationToken).ConfigureAwait(false);

    private async Task<AuthorityScope> ResolveTargetScopeAsync(
        TenantId tenantId,
        ClinicalStudyId? studyId,
        ClinicalSiteId? siteId,
        CancellationToken cancellationToken)
    {
        if (siteId is { IsEmpty: false } s)
        {
            StudySiteDirectoryEntry? byStudySite = await _studyDirectory
                .FindStudySiteAsync(tenantId, StudySiteId.FromGuid(s.Value), cancellationToken)
                .ConfigureAwait(false);
            if (byStudySite is not null)
            {
                if (studyId is { IsEmpty: false } requestedStudy && byStudySite.StudyId.Value != requestedStudy.Value)
                {
                    throw MapKernelError(AuthorityErrors.ScopeUnknown);
                }

                return AuthorityScope.StudySite(byStudySite.StudySiteId);
            }

            if (studyId is { IsEmpty: false } st)
            {
                StudySiteDirectoryEntry? bySite = await _studyDirectory
                    .FindStudySiteBySiteAsync(
                        tenantId,
                        StudyId.FromGuid(st.Value),
                        SiteId.FromGuid(s.Value),
                        cancellationToken)
                    .ConfigureAwait(false);
                if (bySite is not null)
                {
                    return AuthorityScope.StudySite(bySite.StudySiteId);
                }
            }

            // Never widen a site-scoped delegation to Study or Tenant scope on unresolved site keys.
            throw MapKernelError(AuthorityErrors.ScopeUnknown);
        }

        if (studyId is { IsEmpty: false } studyOnly)
        {
            return AuthorityScope.Study(StudyId.FromGuid(studyOnly.Value));
        }

        return AuthorityScope.Tenant();
    }

    private static bool IsGrantMatching(
        KernelGrantReadModel grant,
        string capability,
        ClinicalStudyId? studyId,
        ClinicalSiteId? siteId,
        string? scopeKey)
    {
        if (!grant.InEffect || grant.Revoked)
        {
            return false;
        }

        bool capabilityMatches = string.Equals(grant.Capability, capability, StringComparison.OrdinalIgnoreCase)
            || string.Equals(grant.Capability, "*", StringComparison.Ordinal)
            || grant.Capabilities.Any(c =>
                string.Equals(c, capability, StringComparison.OrdinalIgnoreCase)
                || string.Equals(c, "*", StringComparison.Ordinal));
        if (!capabilityMatches)
        {
            return false;
        }

        if (grant.ScopeLevel == ScopeLevel.Tenant)
        {
            return true;
        }

        if (studyId is { IsEmpty: false } st && grant.ScopeLevel == ScopeLevel.Study)
        {
            return grant.StudyId?.Value == st.Value || grant.ScopeTargetId == st.Value;
        }

        if (grant.ScopeLevel == ScopeLevel.StudySite)
        {
            // A site can serve several studies, so a site-level grant covers the request only for its own study.
            // A grant that names no study cannot be shown to cover a study-bound request, so it fails closed.
            if (siteId is not { IsEmpty: false } s)
            {
                return false;
            }

            if (studyId is { IsEmpty: false } requestedStudy && grant.StudyId?.Value != requestedStudy.Value)
            {
                return false;
            }

            return grant.StudySiteId?.Value == s.Value
                || grant.SiteId?.Value == s.Value
                || grant.ScopeTargetId == s.Value;
        }

        if (grant.ScopeLevel == ScopeLevel.StudyCountry)
        {
            // The bridge does not know the target site's country, so a country-limited grant never covers a
            // site or study request here; matching it on the study id or code would widen it to the whole study.
            return false;
        }

        if (!string.IsNullOrWhiteSpace(scopeKey))
        {
            string expected = scopeKey.Trim();
            return MatchesToken(grant.StudyCode, expected)
                || MatchesToken(grant.SiteCode, expected)
                || MatchesToken(grant.StudyId?.Value.ToString("D"), expected)
                || MatchesToken(grant.SiteId?.Value.ToString("D"), expected)
                || MatchesToken(grant.StudySiteId?.Value.ToString("D"), expected)
                || MatchesToken(grant.ScopeTargetId?.ToString("D"), expected);
        }

        return false;
    }

    private static bool MatchesToken(string? candidate, string expected) =>
        !string.IsNullOrWhiteSpace(candidate)
        && string.Equals(candidate.Trim(), expected, StringComparison.OrdinalIgnoreCase);

    private static string? ResolveProbeScope(
        string? scopeKey,
        AuthorityScope resolvedScope,
        ClinicalSiteId? siteId,
        ClinicalStudyId? studyId)
    {
        if (!string.IsNullOrWhiteSpace(scopeKey))
        {
            return scopeKey.Trim();
        }

        if (resolvedScope.TargetId is { } targetId)
        {
            return targetId.ToString("D");
        }

        if (siteId is { IsEmpty: false } s)
        {
            return s.Value.ToString("D");
        }

        return studyId is { IsEmpty: false } st ? st.Value.ToString("D") : null;
    }

    private static Exception MapKernelError(KernelError error) =>
        error.HttpStatus switch
        {
            403 => new UnauthorizedAccessException(error.Message),
            404 => new KeyNotFoundException(error.Message),
            409 => new InvalidOperationException(error.Message),
            _ => new InvalidOperationException($"Kernel authority mutation failed ({error.Code}): {error.Message}"),
        };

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
