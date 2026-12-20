using System;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Execution;
using Cadence.Kernel.References;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Cadence.Kernel.Api;

internal readonly record struct ResolvedGrantScope(
    AuthorityScope? Scope,
    StudyId? StudyId,
    string? StudyCode,
    SiteId? SiteId,
    string? SiteCode,
    StudySiteId? StudySiteId,
    KernelError? Error);

/// <summary>
/// Server-side scope resolution for Kernel trust mutations, including fail-closed
/// <see cref="IStudyDirectory"/> resolution of <see cref="ScopeLevel.StudySite"/> targets
/// from either <see cref="StudySiteId"/> or <c>(StudyId, SiteId)</c> pairs.
/// </summary>
internal static class KernelTrustScopeResolver
{
    internal static async Task<ResolvedGrantScope> ResolveScopeAsync(
        TenantId tenant,
        string? scopeLevelRaw,
        string? scopeTargetRef,
        Guid? scopeTargetId,
        string? scopeCountry,
        string? studyCode,
        string? siteCode,
        StudyId? studyId,
        SiteId? siteId,
        HttpContext context,
        CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(studyCode) || !string.IsNullOrWhiteSpace(siteCode))
        {
            return await ResolveByCodesAsync(tenant, scopeCountry, studyCode, siteCode, context, cancellationToken)
                .ConfigureAwait(false);
        }

        Guid? resolvedTargetId = scopeTargetId;
        ScopeLevel parsedLevel = ScopeLevel.Tenant;
        if (!string.IsNullOrWhiteSpace(scopeTargetRef))
        {
            if (!NodeRef.TryParse(scopeTargetRef.Trim(), out var targetNode))
            {
                return Failed(AuthorityErrors.ScopeInvalid);
            }

            resolvedTargetId = targetNode.Id;
            if (string.IsNullOrWhiteSpace(scopeLevelRaw))
            {
                parsedLevel = targetNode.Kind switch
                {
                    NodeKinds.Tenant => ScopeLevel.Tenant,
                    NodeKinds.Organization => ScopeLevel.Organization,
                    NodeKinds.Study => string.IsNullOrWhiteSpace(scopeCountry) ? ScopeLevel.Study : ScopeLevel.StudyCountry,
                    NodeKinds.StudySite => ScopeLevel.StudySite,
                    _ => (ScopeLevel)(-1),
                };
                if (!Enum.IsDefined(parsedLevel))
                {
                    return Failed(AuthorityErrors.ScopeInvalid);
                }

                if (parsedLevel == ScopeLevel.Tenant)
                {
                    resolvedTargetId = null;
                }
            }
        }
        else if (string.IsNullOrWhiteSpace(scopeLevelRaw))
        {
            if (siteId is { IsEmpty: false } inferredSite)
            {
                parsedLevel = ScopeLevel.StudySite;
                resolvedTargetId ??= inferredSite.Value;
            }
            else if (studyId is { IsEmpty: false } inferredStudy)
            {
                parsedLevel = string.IsNullOrWhiteSpace(scopeCountry) ? ScopeLevel.Study : ScopeLevel.StudyCountry;
                resolvedTargetId ??= inferredStudy.Value;
            }
        }

        if (!string.IsNullOrWhiteSpace(scopeLevelRaw)
            && (!Enum.TryParse(scopeLevelRaw.Trim(), ignoreCase: true, out parsedLevel) || !Enum.IsDefined(parsedLevel)))
        {
            return Failed(AuthorityErrors.ScopeInvalid);
        }

        if (parsedLevel == ScopeLevel.StudySite)
        {
            return await ResolveStudySiteAsync(tenant, resolvedTargetId, studyId, siteId, context, cancellationToken)
                .ConfigureAwait(false);
        }

        if ((parsedLevel is ScopeLevel.Study or ScopeLevel.StudyCountry)
            && resolvedTargetId is null
            && studyId is { IsEmpty: false } explicitStudy)
        {
            resolvedTargetId = explicitStudy.Value;
        }

        var scope = new AuthorityScope(
            parsedLevel,
            parsedLevel == ScopeLevel.Tenant ? null : resolvedTargetId,
            string.IsNullOrWhiteSpace(scopeCountry) ? null : scopeCountry.Trim());

        StudyId? resolvedStudyId = parsedLevel is ScopeLevel.Study or ScopeLevel.StudyCountry && resolvedTargetId is { } stGuid && stGuid != Guid.Empty
            ? StudyId.FromGuid(stGuid)
            : null;
        return new ResolvedGrantScope(scope, resolvedStudyId, null, null, null, null, null);
    }

    private static async Task<ResolvedGrantScope> ResolveStudySiteAsync(
        TenantId tenant,
        Guid? resolvedTargetId,
        StudyId? studyId,
        SiteId? siteId,
        HttpContext context,
        CancellationToken cancellationToken)
    {
        Guid? candidateId = resolvedTargetId ?? (siteId is { IsEmpty: false } s ? s.Value : null);
        if (candidateId is not { } targetGuid || targetGuid == Guid.Empty)
        {
            return Failed(AuthorityErrors.ScopeInvalid);
        }

        var directory = context.RequestServices.GetService<IStudyDirectory>();
        if (directory is null)
        {
            return Failed(AuthorityErrors.ScopeUnknown);
        }

        StudySiteDirectoryEntry? byStudySite = await directory
            .FindStudySiteAsync(tenant, StudySiteId.FromGuid(targetGuid), cancellationToken)
            .ConfigureAwait(false);
        if (byStudySite is not null)
        {
            if (studyId is { IsEmpty: false } requestedStudy && byStudySite.StudyId != requestedStudy)
            {
                return Failed(AuthorityErrors.ScopeUnknown);
            }

            if (siteId is { IsEmpty: false } requestedSite
                && byStudySite.SiteId != requestedSite
                && byStudySite.StudySiteId.Value != requestedSite.Value)
            {
                return Failed(AuthorityErrors.ScopeUnknown);
            }

            return new ResolvedGrantScope(
                AuthorityScope.StudySite(byStudySite.StudySiteId),
                byStudySite.StudyId,
                byStudySite.StudyCode,
                byStudySite.SiteId,
                byStudySite.SiteCode,
                byStudySite.StudySiteId,
                null);
        }

        if (studyId is { IsEmpty: false } st)
        {
            SiteId lookupSiteId = siteId is { IsEmpty: false } explicitSite
                ? explicitSite
                : SiteId.FromGuid(targetGuid);
            StudySiteDirectoryEntry? bySite = await directory
                .FindStudySiteBySiteAsync(tenant, st, lookupSiteId, cancellationToken)
                .ConfigureAwait(false);
            if (bySite is not null)
            {
                return new ResolvedGrantScope(
                    AuthorityScope.StudySite(bySite.StudySiteId),
                    bySite.StudyId,
                    bySite.StudyCode,
                    bySite.SiteId,
                    bySite.SiteCode,
                    bySite.StudySiteId,
                    null);
            }
        }

        // Fail closed on unlinked or mismatched site keys; never widen StudySite to Study or Tenant.
        return Failed(AuthorityErrors.ScopeUnknown);
    }

    private static async Task<ResolvedGrantScope> ResolveByCodesAsync(
        TenantId tenant,
        string? scopeCountry,
        string? studyCode,
        string? siteCode,
        HttpContext context,
        CancellationToken cancellationToken)
    {
        var directory = context.RequestServices.GetService<IStudyDirectory>();
        if (directory is null)
        {
            return Failed(AuthorityErrors.ScopeUnknown);
        }

        StudyDirectoryEntry? study = null;
        if (!string.IsNullOrWhiteSpace(studyCode))
        {
            study = await directory.FindStudyByCodeAsync(tenant, studyCode.Trim(), cancellationToken).ConfigureAwait(false);
            if (study is null)
            {
                return Failed(AuthorityErrors.ScopeUnknown);
            }
        }

        if (!string.IsNullOrWhiteSpace(siteCode))
        {
            var site = await directory.FindSiteByCodeAsync(tenant, siteCode.Trim(), cancellationToken: cancellationToken).ConfigureAwait(false);
            if (site is null)
            {
                return Failed(AuthorityErrors.ScopeUnknown);
            }

            if (study is not null)
            {
                var studySite = await directory.FindStudySiteBySiteAsync(tenant, study.StudyId, site.SiteId, cancellationToken).ConfigureAwait(false);
                if (studySite is null)
                {
                    return Failed(AuthorityErrors.ScopeUnknown);
                }

                return new ResolvedGrantScope(
                    AuthorityScope.StudySite(studySite.StudySiteId),
                    study.StudyId,
                    study.StudyCode,
                    site.SiteId,
                    site.SiteCode,
                    studySite.StudySiteId,
                    null);
            }

            var allStudies = await directory.ListStudiesAsync(tenant, cancellationToken).ConfigureAwait(false);
            foreach (var candidateStudy in allStudies)
            {
                var linked = await directory.FindStudySiteBySiteAsync(tenant, candidateStudy.StudyId, site.SiteId, cancellationToken).ConfigureAwait(false);
                if (linked is not null)
                {
                    return new ResolvedGrantScope(
                        AuthorityScope.StudySite(linked.StudySiteId),
                        candidateStudy.StudyId,
                        candidateStudy.StudyCode,
                        site.SiteId,
                        site.SiteCode,
                        linked.StudySiteId,
                        null);
                }
            }

            return Failed(AuthorityErrors.ScopeUnknown);
        }

        if (!string.IsNullOrWhiteSpace(scopeCountry))
        {
            return new ResolvedGrantScope(
                AuthorityScope.StudyCountry(study!.StudyId, scopeCountry.Trim()),
                study.StudyId,
                study.StudyCode,
                null,
                null,
                null,
                null);
        }

        return new ResolvedGrantScope(
            AuthorityScope.Study(study!.StudyId),
            study.StudyId,
            study.StudyCode,
            null,
            null,
            null,
            null);
    }

    private static ResolvedGrantScope Failed(KernelError error) =>
        new(null, null, null, null, null, null, error);
}
