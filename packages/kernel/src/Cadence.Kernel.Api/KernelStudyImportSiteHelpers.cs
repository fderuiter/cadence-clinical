using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Application.Authorization;
using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Application.Execution;
using Cadence.Kernel.Application.Simulation;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Execution;
using Cadence.Kernel.Knowledge;
using Cadence.Kernel.Modules;
using Cadence.Kernel.Protocol;
using Cadence.Kernel.Protocol.Design;
using Cadence.Kernel.Protocol.Import;
using Cadence.Kernel.References;
using Cadence.Kernel.Standards;
using Cadence.Kernel.Time;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Cadence.Kernel.Api;

public static partial class KernelStudyImportEndpoints
{
    private static async Task<(SiteDirectoryEntry? Site, ProblemHttpResult? Problem)> ResolveTargetSiteAsync(
        TenantId tenant,
        string? siteRef,
        string? siteCode,
        string? institutionRef,
        string? institutionCode,
        IStudyDirectory directory,
        CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(siteRef))
        {
            var trimmedRef = siteRef.Trim();
            if (!NodeRef.TryParse(trimmedRef, out var siteNode))
            {
                return (null, KernelProblems.InvalidNodeRef(trimmedRef));
            }

            if (siteNode.Kind != NodeKinds.Site)
            {
                return (null, KernelProblems.WrongKind(siteNode, NodeKinds.Site));
            }

            var foundById = await directory.FindSiteAsync(tenant, SiteId.FromGuid(siteNode.Id), cancellationToken).ConfigureAwait(false);
            return foundById is not null
                ? (foundById, null)
                : (null, KernelErrorEndpoints.Problem(StudyErrors.SiteUnknown));
        }

        var rawSiteCode = (siteCode ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(rawSiteCode))
        {
            return (null, KernelProblems.BadRequest("Site required", "Provide site_ref or site_code to link a site to the study."));
        }

        OrganizationId? institutionFilter = null;
        if (!string.IsNullOrWhiteSpace(institutionRef))
        {
            if (!NodeRef.TryParse(institutionRef.Trim(), out var instNode))
            {
                return (null, KernelProblems.InvalidNodeRef(institutionRef));
            }

            if (instNode.Kind != NodeKinds.Organization)
            {
                return (null, KernelProblems.WrongKind(instNode, NodeKinds.Organization));
            }

            institutionFilter = OrganizationId.FromGuid(instNode.Id);
        }
        else if (!string.IsNullOrWhiteSpace(institutionCode))
        {
            var inst = await directory.FindOrganizationByCodeAsync(tenant, institutionCode.Trim(), cancellationToken).ConfigureAwait(false);
            if (inst is null)
            {
                return (null, KernelErrorEndpoints.Problem(StudyErrors.InstitutionUnknown));
            }

            institutionFilter = inst.OrganizationId;
        }

        var foundByCode = await directory.FindSiteByCodeAsync(tenant, rawSiteCode, institutionFilter, cancellationToken).ConfigureAwait(false);
        return foundByCode is not null
            ? (foundByCode, null)
            : (null, KernelErrorEndpoints.Problem(StudyErrors.SiteUnknown));
    }

    private static async Task<(SiteDirectoryEntry? Site, ProblemHttpResult? Problem)> RegisterInlineSiteAsync(
        TenantId tenant,
        StudyDirectoryEntry study,
        KernelLinkSiteToStudyRequest request,
        string idempotencyKey,
        string reason,
        IStudyDirectory directory,
        IKernelCommandSender sender,
        IAuthorizationProbe probe,
        KernelCommandCatalog catalog,
        CancellationToken cancellationToken)
    {
        if (!await IsPermittedAsync(tenant, typeof(RegisterSite), NodeRef.For(tenant), probe, catalog, cancellationToken).ConfigureAwait(false))
        {
            return (null, KernelErrorEndpoints.Problem(KernelErrors.AuthorizationDenied));
        }

        OrganizationDirectoryEntry institution;
        if (!string.IsNullOrWhiteSpace(request.InstitutionRef))
        {
            var rawOrg = request.InstitutionRef.Trim();
            OrganizationId orgId;
            if (NodeRef.TryParse(rawOrg, out var orgNode))
            {
                if (orgNode.Kind != NodeKinds.Organization)
                {
                    return (null, KernelProblems.WrongKind(orgNode, NodeKinds.Organization));
                }

                orgId = OrganizationId.FromGuid(orgNode.Id);
            }
            else if (Guid.TryParse(rawOrg, out var orgGuid) && orgGuid != Guid.Empty)
            {
                orgId = OrganizationId.FromGuid(orgGuid);
            }
            else
            {
                return (null, KernelProblems.InvalidNodeRef(rawOrg));
            }

            var foundOrg = await directory.FindOrganizationAsync(tenant, orgId, cancellationToken).ConfigureAwait(false);
            if (foundOrg is null)
            {
                return (null, KernelErrorEndpoints.Problem(StudyErrors.InstitutionUnknown));
            }

            institution = foundOrg;
        }
        else
        {
            institution = await directory.FindOrganizationAsync(tenant, study.SponsorId, cancellationToken).ConfigureAwait(false)
                ?? new OrganizationDirectoryEntry(study.SponsorId, study.SponsorVersionIndex, study.SponsorCode, study.SponsorName, OrganizationKind.Sponsor);
        }

        var siteCode = request.SiteCode!.Trim();
        var siteName = string.IsNullOrWhiteSpace(request.SiteName) ? siteCode : request.SiteName.Trim();
        var country = string.IsNullOrWhiteSpace(request.Country) ? "US" : request.Country.Trim().ToUpperInvariant();
        var siteId = request.SiteId is { } givenSite && givenSite != Guid.Empty
            ? SiteId.FromGuid(givenSite)
            : SiteId.FromGuid(DeriveGuid(tenant, "register-site", $"{siteCode.ToUpperInvariant()}:{idempotencyKey}"));

        var registerSiteResult = await sender.SendAsync(
            new RegisterSite(tenant, siteId, institution.OrganizationId, siteCode, siteName, country, $"{idempotencyKey}:site", reason, request.SiteTimeZone),
            cancellationToken: cancellationToken).ConfigureAwait(false);
        if (!registerSiteResult.IsSuccess && registerSiteResult.Error?.Code != KernelErrors.AlreadyExists.Code)
        {
            return (null, KernelErrorEndpoints.Problem(registerSiteResult.Error!));
        }

        var createdSite = await directory.FindSiteAsync(tenant, siteId, cancellationToken).ConfigureAwait(false)
            ?? new SiteDirectoryEntry(
                siteId,
                1,
                institution.OrganizationId,
                institution.VersionIndex,
                institution.Code,
                institution.Name,
                siteCode,
                siteName,
                country);
        return (createdSite, null);
    }


    private static async Task<(KernelStudySiteSummaryResponse? LinkedSite, ProblemHttpResult? Problem)> LinkInitialSiteToStudyAsync(
        TenantId tenant,
        StudyId studyId,
        KernelCreateStudyRequest request,
        string idempotencyKey,
        string reason,
        IStudyDirectory directory,
        IKernelCommandSender sender,
        IAuthorizationProbe probe,
        KernelCommandCatalog catalog,
        CancellationToken cancellationToken)
    {
        SiteDirectoryEntry? targetSite;
        if (!string.IsNullOrWhiteSpace(request.InitialSiteRef) || !string.IsNullOrWhiteSpace(request.InitialSiteCode))
        {
            var lookup = await ResolveTargetSiteAsync(
                tenant,
                request.InitialSiteRef,
                request.InitialSiteCode,
                null,
                null,
                directory,
                cancellationToken).ConfigureAwait(false);
            if (lookup.Problem is { } lookupProblem)
            {
                return (null, lookupProblem);
            }

            targetSite = lookup.Site;
        }
        else
        {
            var sites = await directory.ListSitesAsync(tenant, cancellationToken).ConfigureAwait(false);
            targetSite = sites.FirstOrDefault();
            if (targetSite is null)
            {
                return (null, KernelErrorEndpoints.Problem(StudyErrors.SiteUnknown));
            }
        }

        if (!await IsPermittedAsync(tenant, typeof(LinkSiteToStudy), NodeRef.For(studyId), probe, catalog, cancellationToken).ConfigureAwait(false))
        {
            return (null, KernelErrorEndpoints.Problem(KernelErrors.AuthorizationDenied));
        }

        var derivedStudySiteId = StudySiteId.FromGuid(DeriveGuid(tenant, "study-site", $"{studyId}:{targetSite!.SiteId}:{idempotencyKey}"));
        var linkResult = await sender.SendAsync(
            new LinkSiteToStudy(tenant, derivedStudySiteId, studyId, targetSite.SiteId, $"{idempotencyKey}:study-site", reason, request.InitialStudySiteTimeZone),
            cancellationToken: cancellationToken).ConfigureAwait(false);
        if (!linkResult.IsSuccess && linkResult.Error?.Code != StudyErrors.AlreadyLinked.Code && linkResult.Error?.Code != KernelErrors.AlreadyExists.Code)
        {
            return (null, KernelErrorEndpoints.Problem(linkResult.Error!));
        }

        var existingStudySites = await directory.ListStudySitesAsync(tenant, studyId, cancellationToken).ConfigureAwait(false);
        var matched = existingStudySites.FirstOrDefault(ss => ss.SiteId == targetSite.SiteId)
            ?? new StudySiteDirectoryEntry(
                linkResult.IsSuccess ? linkResult.Value : derivedStudySiteId,
                1,
                studyId,
                targetSite.SiteId,
                targetSite.VersionIndex,
                targetSite.SiteCode,
                targetSite.Name,
                targetSite.Country,
                targetSite.InstitutionId,
                targetSite.InstitutionVersionIndex,
                targetSite.InstitutionCode,
                targetSite.InstitutionName,
                "Selected");

        return (KernelStudySiteSummaryResponse.From(matched), null);
    }

}
