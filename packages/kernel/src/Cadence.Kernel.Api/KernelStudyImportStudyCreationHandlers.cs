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
    internal static async Task<Results<Created<KernelStudySiteSummaryResponse>, ProblemHttpResult>> LinkSiteToStudyAsync(
        string studyRef,
        KernelLinkSiteToStudyRequest? request,
        HttpContext context,
        IStudyDirectory directory,
        IKernelCommandSender sender,
        IAuthorizationProbe probe,
        KernelCommandCatalog catalog,
        INodeVisibility visibility,
        ICurrentActor actor,
        IKernelChangeReason changeReason,
        CancellationToken cancellationToken)
    {
        if (request is null)
        {
            return KernelProblems.BadRequest("Invalid study-site request", "Provide site_ref or site_code to link to the study.");
        }

        if ((TimeZoneProblem(request.SiteTimeZone) ?? TimeZoneProblem(request.StudySiteTimeZone)) is { } zoneProblem)
        {
            return zoneProblem;
        }

        var reason = (changeReason.Read(context) ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(reason))
        {
            return KernelErrorEndpoints.Problem(KernelErrors.ReasonForChangeRequired);
        }

        var idempotencyKey = IdempotencyKey(context);
        if (string.IsNullOrWhiteSpace(idempotencyKey))
        {
            return KernelErrorEndpoints.Problem(KernelErrors.IdempotencyKeyRequired);
        }

        var tenant = KernelRequestTenant.Get(context);
        var studyLookup = await ResolveTargetStudyAsync(tenant, studyRef, directory, cancellationToken).ConfigureAwait(false);
        if (studyLookup.Problem is { } studyProblem)
        {
            return studyProblem;
        }

        var study = studyLookup.Study!;
        var studyMasks = await KernelReadMasking.MaskAsync(visibility, actor, tenant, [NodeRef.For(study.StudyId)], cancellationToken).ConfigureAwait(false);
        if (studyMasks.For(NodeRef.For(study.StudyId)) is { } mask)
        {
            return KernelProblems.NotVisible($"You may not access study '{study.StudyCode}' ({mask}).");
        }

        if (!await IsPermittedAsync(tenant, typeof(LinkSiteToStudy), NodeRef.For(study.StudyId), probe, catalog, cancellationToken).ConfigureAwait(false))
        {
            return KernelErrorEndpoints.Problem(KernelErrors.AuthorizationDenied);
        }

        var siteLookup = await ResolveTargetSiteAsync(
            tenant,
            request.SiteRef,
            request.SiteCode,
            request.InstitutionRef,
            request.InstitutionCode,
            directory,
            cancellationToken).ConfigureAwait(false);
        SiteDirectoryEntry site;
        if (siteLookup.Site is { } existingSite)
        {
            var siteNode = NodeRef.For(existingSite.SiteId);
            var siteMasks = await KernelReadMasking.MaskAsync(visibility, actor, tenant, [siteNode], cancellationToken).ConfigureAwait(false);
            if (siteMasks.For(siteNode) is not null)
            {
                return KernelProblems.NotFound(siteNode);
            }

            site = existingSite;
        }
        else if (string.IsNullOrWhiteSpace(request.SiteRef)
            && !string.IsNullOrWhiteSpace(request.SiteCode)
            && (!string.IsNullOrWhiteSpace(request.SiteName)
                || !string.IsNullOrWhiteSpace(request.Country)
                || !string.IsNullOrWhiteSpace(request.InstitutionRef)
                || request.SiteId is not null))
        {
            var inlineSite = await RegisterInlineSiteAsync(
                tenant,
                study,
                request,
                idempotencyKey,
                reason,
                directory,
                sender,
                probe,
                catalog,
                cancellationToken).ConfigureAwait(false);
            if (inlineSite.Problem is { } inlineProblem)
            {
                return inlineProblem;
            }

            site = inlineSite.Site!;
        }
        else
        {
            return siteLookup.Problem!;
        }

        var derivedStudySiteId = request.StudySiteId is { } givenStudySite && givenStudySite != Guid.Empty
            ? StudySiteId.FromGuid(givenStudySite)
            : StudySiteId.FromGuid(DeriveGuid(tenant, "study-site", $"{study.StudyId}:{site.SiteId}:{idempotencyKey}"));
        var linkResult = await sender.SendAsync(
            new LinkSiteToStudy(tenant, derivedStudySiteId, study.StudyId, site.SiteId, idempotencyKey, reason, request.StudySiteTimeZone),
            cancellationToken: cancellationToken).ConfigureAwait(false);
        if (!linkResult.IsSuccess || linkResult.Value.IsEmpty)
        {
            return KernelErrorEndpoints.Problem(linkResult.Error!);
        }

        var persisted = await directory.FindStudySiteAsync(tenant, linkResult.Value, cancellationToken).ConfigureAwait(false)
            ?? new StudySiteDirectoryEntry(
                linkResult.Value,
                1,
                study.StudyId,
                site.SiteId,
                site.VersionIndex,
                site.SiteCode,
                site.Name,
                site.Country,
                site.InstitutionId,
                site.InstitutionVersionIndex,
                site.InstitutionCode,
                site.InstitutionName,
                "Selected",
                study.StudyCode,
                study.VersionIndex,
                true);

        await SynchronizeCallerSiteScopeAsync(context, tenant, persisted.SiteCode, cancellationToken).ConfigureAwait(false);

        StudySiteGovernanceSummary? governance = null;
        if (context.RequestServices.GetService<IStudyGovernanceReader>() is { } governanceReader)
        {
            var clock = context.RequestServices.GetService<IClock>() ?? SystemClock.Instance;
            var now = clock.UtcNow;
            governance = await governanceReader.FindStudySiteAsync(tenant, linkResult.Value, now, now, cancellationToken).ConfigureAwait(false);
        }

        return TypedResults.Created(
            $"{KernelApiEndpointRouteBuilderExtensions.RoutePrefix}/nodes/{NodeRef.For(persisted.StudySiteId)}",
            KernelStudySiteSummaryResponse.From(persisted, governance));
    }

    internal static async Task<Results<Created<KernelStudySummaryResponse>, ProblemHttpResult>> CreateStudyAsync(
        KernelCreateStudyRequest? request,
        HttpContext context,
        IStudyDirectory directory,
        IKernelCommandSender sender,
        IAuthorizationProbe probe,
        KernelCommandCatalog catalog,
        IKernelChangeReason changeReason,
        CancellationToken cancellationToken)
    {
        if (request is null)
        {
            return KernelProblems.BadRequest("Invalid study request", "Provide study_code, title, phase, and sponsor details.");
        }

        if (TimeZoneProblem(request.InitialStudySiteTimeZone) is { } zoneProblem)
        {
            return zoneProblem;
        }

        var reason = (changeReason.Read(context) ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(reason))
        {
            return KernelErrorEndpoints.Problem(KernelErrors.ReasonForChangeRequired);
        }

        var idempotencyKey = IdempotencyKey(context);
        if (string.IsNullOrWhiteSpace(idempotencyKey))
        {
            return KernelErrorEndpoints.Problem(KernelErrors.IdempotencyKeyRequired);
        }

        var studyCode = (request.StudyCode ?? string.Empty).Trim();
        var title = (request.Title ?? string.Empty).Trim();
        var phase = (request.Phase ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(studyCode))
        {
            return KernelErrorEndpoints.Problem(StudyErrors.CodeRequired);
        }

        if (string.IsNullOrWhiteSpace(title))
        {
            return KernelErrorEndpoints.Problem(StudyErrors.TitleRequired);
        }

        if (string.IsNullOrWhiteSpace(phase))
        {
            return TypedResults.Problem(
                title: "Phase required",
                detail: "A clinical phase (for example Phase 1, Phase 2, or Phase 3) is required.",
                statusCode: StatusCodes.Status422UnprocessableEntity);
        }

        var tenant = KernelRequestTenant.Get(context);
        var hasInitialProtocol = request.InitialProtocolContent is not null;
        if (catalog.Find(typeof(RegisterStudy)) is { } registerEntry)
        {
            var canRegister = await probe.CanIAsync(tenant, registerEntry.Capability, NodeRef.For(tenant), cancellationToken).ConfigureAwait(false);
            if (!canRegister.Permitted
                && hasInitialProtocol
                && catalog.Find(typeof(RegisterStudyWithInitialProtocol)) is { } atomicEntry)
            {
                canRegister = await probe.CanIAsync(tenant, atomicEntry.Capability, NodeRef.For(tenant), cancellationToken).ConfigureAwait(false);
            }

            if (!canRegister.Permitted)
            {
                return KernelErrorEndpoints.Problem(KernelErrors.AuthorizationDenied);
            }
        }

        var sponsorResult = await ResolveOrRegisterOrganizationAsync(
            tenant,
            request.SponsorRef,
            request.SponsorCode,
            request.SponsorName,
            OrganizationKind.Sponsor,
            idempotencyKey,
            reason,
            directory,
            sender,
            cancellationToken).ConfigureAwait(false);
        if (sponsorResult.Problem is { } sponsorProblem)
        {
            return sponsorProblem;
        }

        var sponsor = sponsorResult.Organization!;
        var derivedStudyId = StudyId.FromGuid(DeriveGuid(tenant, "study", idempotencyKey));
        var delegatedClientId = ReadDelegatedClientId(context);
        var metadata = new CommandMetadata(
            CorrelationId: Guid.NewGuid(),
            DelegatedClientId: delegatedClientId,
            SponsorId: sponsor.OrganizationId,
            StudyId: derivedStudyId);

        StudyId createdStudyId;
        string? initialVersionRef = null;
        DateTimeOffset? recordedAt;
        Guid? activityId;

        if (hasInitialProtocol)
        {
            var initialVersionId = request.InitialVersionId is { } givenVersion && givenVersion != Guid.Empty
                ? ProtocolVersionId.FromGuid(givenVersion)
                : ProtocolVersionId.FromGuid(DeriveGuid(tenant, "initial-protocol-version", idempotencyKey));
            var atomicResult = await sender.SendAsync(
                new RegisterStudyWithInitialProtocol(
                    tenant,
                    derivedStudyId,
                    sponsor.OrganizationId,
                    initialVersionId,
                    studyCode,
                    title,
                    phase,
                    request.InitialProtocolContent!,
                    idempotencyKey,
                    reason,
                    ReasonDetail: request.ReasonDetail,
                    HasReasonDetail: request.HasReasonDetail),
                metadata,
                cancellationToken).ConfigureAwait(false);
            if (!atomicResult.IsSuccess || atomicResult.Value is null || atomicResult.Value.StudyId.IsEmpty)
            {
                return KernelErrorEndpoints.Problem(atomicResult.Error!);
            }

            createdStudyId = atomicResult.Value.StudyId;
            initialVersionRef = NodeRef.For(atomicResult.Value.InitialVersionId).ToString();
            recordedAt = atomicResult.RecordedAt;
            activityId = atomicResult.ActivityId;
        }
        else
        {
            var registerResult = await sender.SendAsync(
                new RegisterStudy(tenant, derivedStudyId, sponsor.OrganizationId, studyCode, title, phase, idempotencyKey, reason),
                metadata,
                cancellationToken).ConfigureAwait(false);
            if (!registerResult.IsSuccess || registerResult.Value is var createdId && createdId.IsEmpty)
            {
                return KernelErrorEndpoints.Problem(registerResult.Error!);
            }

            createdStudyId = createdId;
            recordedAt = registerResult.RecordedAt;
            activityId = registerResult.ActivityId;
        }

        KernelStudySiteSummaryResponse? linkedSiteSummary = null;
        if (request.LinkSandboxSite
            || !string.IsNullOrWhiteSpace(request.InitialSiteRef)
            || !string.IsNullOrWhiteSpace(request.InitialSiteCode))
        {
            var initialLink = await LinkInitialSiteToStudyAsync(
                tenant,
                createdStudyId,
                request,
                idempotencyKey,
                reason,
                directory,
                sender,
                probe,
                catalog,
                cancellationToken).ConfigureAwait(false);
            if (initialLink.Problem is { } initialLinkProblem)
            {
                return initialLinkProblem;
            }

            linkedSiteSummary = initialLink.LinkedSite;
        }

        var persisted = await directory.FindStudyAsync(tenant, createdStudyId, cancellationToken).ConfigureAwait(false)
            ?? new StudyDirectoryEntry(
                createdStudyId,
                1,
                studyCode,
                title,
                phase,
                sponsor.OrganizationId,
                sponsor.VersionIndex,
                sponsor.Code,
                sponsor.Name,
                linkedSiteSummary is not null ? 1 : 0);

        await SynchronizeCallerStudyScopeAsync(context, tenant, persisted.StudyCode, cancellationToken).ConfigureAwait(false);
        if (linkedSiteSummary is not null)
        {
            await SynchronizeCallerSiteScopeAsync(context, tenant, linkedSiteSummary.SiteCode, cancellationToken).ConfigureAwait(false);
        }

        return TypedResults.Created(
            $"{KernelApiEndpointRouteBuilderExtensions.RoutePrefix}/nodes/{NodeRef.For(persisted.StudyId)}",
            KernelStudySummaryResponse.From(persisted, linkedSiteSummary, initialVersionRef, recordedAt, activityId));
    }


    private static async Task<(OrganizationDirectoryEntry? Organization, ProblemHttpResult? Problem)> ResolveOrRegisterOrganizationAsync(
        TenantId tenant,
        string? organizationRef,
        string? organizationCode,
        string? organizationName,
        OrganizationKind expectedKind,
        string idempotencyKey,
        string reason,
        IStudyDirectory directory,
        IKernelCommandSender sender,
        CancellationToken cancellationToken)
    {
        bool isSiteInstitution = expectedKind == OrganizationKind.SiteInstitution;
        var unknownError = isSiteInstitution ? StudyErrors.InstitutionUnknown : StudyErrors.SponsorUnknown;

        if (!string.IsNullOrWhiteSpace(organizationRef))
        {
            if (!NodeRef.TryParse(organizationRef.Trim(), out var orgNode))
            {
                return (null, KernelProblems.InvalidNodeRef(organizationRef));
            }

            if (orgNode.Kind != NodeKinds.Organization)
            {
                return (null, KernelProblems.WrongKind(orgNode, NodeKinds.Organization));
            }

            var foundById = await directory.FindOrganizationAsync(tenant, OrganizationId.FromGuid(orgNode.Id), cancellationToken).ConfigureAwait(false);
            if (foundById is null)
            {
                return (null, KernelErrorEndpoints.Problem(unknownError));
            }

            if (foundById.Kind != expectedKind)
            {
                return (null, TypedResults.Problem(
                    title: isSiteInstitution ? "Invalid site institution" : "Invalid sponsor organization",
                    detail: $"Organization '{foundById.Code}' has kind '{foundById.Kind}', expected '{expectedKind}'.",
                    statusCode: StatusCodes.Status422UnprocessableEntity));
            }

            return (foundById, null);
        }

        var rawCode = (organizationCode ?? string.Empty).Trim();
        var rawName = (organizationName ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(rawCode) && string.IsNullOrWhiteSpace(rawName))
        {
            return (null, TypedResults.Problem(
                title: isSiteInstitution ? "Site institution required" : "Sponsor required",
                detail: isSiteInstitution
                    ? "Select an existing site institution organization or provide an institution name/code."
                    : "Select an existing sponsor organization or provide a sponsor name/code.",
                statusCode: StatusCodes.Status422UnprocessableEntity));
        }

        var defaultFallbackCode = isSiteInstitution ? "SITE-INSTITUTION" : "SPONSOR";
        var normalizedCode = !string.IsNullOrWhiteSpace(rawCode)
            ? NormalizeOrganizationCode(rawCode, defaultFallbackCode)
            : NormalizeOrganizationCode(rawName, defaultFallbackCode);
        var displayName = !string.IsNullOrWhiteSpace(rawName) ? rawName : rawCode;

        var existingByCode = await directory.FindOrganizationByCodeAsync(tenant, normalizedCode, cancellationToken).ConfigureAwait(false);
        if (existingByCode is not null)
        {
            if (existingByCode.Kind == expectedKind)
            {
                return (existingByCode, null);
            }

            if (!string.IsNullOrWhiteSpace(rawCode))
            {
                return (null, TypedResults.Problem(
                    title: "Organization kind mismatch",
                    detail: $"Organization code '{existingByCode.Code}' is already registered as '{existingByCode.Kind}', expected '{expectedKind}'.",
                    statusCode: StatusCodes.Status409Conflict));
            }

            // When only a display name was given (e.g. trial founder enters the same institution name as their sponsor),
            // disambiguate the derived code so the site institution is registered with OrganizationKind.SiteInstitution.
            var suffix = isSiteInstitution ? "-SITE" : "-SPONSOR";
            var maxPrefix = 48 - suffix.Length;
            normalizedCode = $"{normalizedCode[..Math.Min(normalizedCode.Length, maxPrefix)].TrimEnd('-')}{suffix}";
            var disambiguatedExisting = await directory.FindOrganizationByCodeAsync(tenant, normalizedCode, cancellationToken).ConfigureAwait(false);
            if (disambiguatedExisting is not null && disambiguatedExisting.Kind == expectedKind)
            {
                return (disambiguatedExisting, null);
            }
        }

        var deriveSalt = isSiteInstitution ? "site-institution-org" : "sponsor-org";
        var derivedOrgId = OrganizationId.FromGuid(DeriveGuid(tenant, deriveSalt, normalizedCode));
        var regOrg = await sender.SendAsync(
            new RegisterOrganization(
                tenant,
                derivedOrgId,
                normalizedCode,
                displayName,
                expectedKind,
                $"{idempotencyKey}:org:{expectedKind}:{normalizedCode}",
                reason),
            cancellationToken: cancellationToken).ConfigureAwait(false);
        if (!regOrg.IsSuccess)
        {
            var recheck = await directory.FindOrganizationByCodeAsync(tenant, normalizedCode, cancellationToken).ConfigureAwait(false);
            if (recheck is not null && recheck.Kind == expectedKind)
            {
                return (recheck, null);
            }

            return (null, KernelErrorEndpoints.Problem(regOrg.Error!));
        }

        var createdOrg = await directory.FindOrganizationAsync(tenant, regOrg.Value, cancellationToken).ConfigureAwait(false)
            ?? new OrganizationDirectoryEntry(regOrg.Value, 1, normalizedCode, displayName, expectedKind);
        return (createdOrg, null);
    }


    private static async Task<(StudyDirectoryEntry? Study, ProblemHttpResult? Problem)> ResolveTargetStudyAsync(
        TenantId tenant,
        string studyRef,
        IStudyDirectory directory,
        CancellationToken cancellationToken)
    {
        var trimmed = (studyRef ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            return (null, KernelProblems.BadRequest("Invalid study reference", "Provide a study NodeRef or study code."));
        }

        if (trimmed.Contains(':', StringComparison.Ordinal))
        {
            if (!NodeRef.TryParse(trimmed, out var node))
            {
                return (null, KernelProblems.InvalidNodeRef(trimmed));
            }

            if (node.Kind != NodeKinds.Study)
            {
                return (null, KernelProblems.WrongKind(node, NodeKinds.Study));
            }

            var byId = await directory.FindStudyAsync(tenant, StudyId.FromGuid(node.Id), cancellationToken).ConfigureAwait(false);
            return byId is not null ? (byId, null) : (null, KernelProblems.NotFound(node));
        }

        var byCode = await directory.FindStudyByCodeAsync(tenant, trimmed, cancellationToken).ConfigureAwait(false);
        return byCode is not null
            ? (byCode, null)
            : (null, TypedResults.Problem(
                title: "Study not found",
                detail: $"Study '{trimmed}' does not exist in your tenant.",
                statusCode: StatusCodes.Status404NotFound));
    }

}
