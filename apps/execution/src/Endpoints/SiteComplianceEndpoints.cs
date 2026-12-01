using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Apps.Execution.Application;
using Cadence.Apps.Execution.Application.Abstractions;
using Cadence.Apps.Execution.Application.Compliance;
using Cadence.Apps.Execution.Domain.Subjects;
using Cadence.Apps.Execution.Endpoints.Filters;
using Cadence.Apps.Execution.Infrastructure.Security;
using Cadence.Kernel.Tenancy;
using Cadence.Security.Authentication;
using Cadence.Security.DependencyInjection;
using Cadence.Security.Rbac;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Cadence.Apps.Execution.Endpoints;

/// <summary>
/// `MapSiteComplianceEndpoints` wires the three site-compliance routes (eTMF-completeness webhook,
/// site-activation gate, compliance-status query) to <see cref="ISiteComplianceApplicationService"/>, per
/// `02_technical_design.md` §3.3. Handler bodies are named `public static` methods (per `AGENTS.md`'s own
/// "Minimal API Route Definition" convention, and matching <c>SubjectEndpoints</c>'s own established
/// precedent from `MIG-SUBJ-023`) rather than the design doc's illustrative inline lambdas, so each handler
/// remains independently unit-testable without changing any wire-visible behavior.
/// <para>
/// <b>Deliberate divergence from `02_technical_design.md` §3.3's literal code sample:</b> that sample's
/// <c>GetSiteComplianceStatusAsync</c>-equivalent lambda declares its query-string parameters as plain
/// <c>string studyId</c> and <c>string? milestone</c> with no binding-source override. Left as-is, ASP.NET
/// Core's minimal-API query binder would only ever populate those from literal query keys
/// <c>?studyId=</c>/<c>?milestone=</c> (the C# parameter name, verbatim) — but `01_spec.md` §1.2 is explicit
/// and authoritative that this route's actual wire contract is <c>study_id</c>/<c>milestone</c>
/// (snake_case, matching every other query/body field in this API). Reproducing the design sample verbatim
/// would silently break every real caller sending the documented <c>?study_id=...</c> query key: a missing
/// required <c>study_id</c> would bind to a JSON <see langword="null"/> and throw inside
/// <c>StudyCode</c>'s constructor deep in the application service, well past this route's own "always 200,
/// never a failure path" contract (this ticket's own AC #4). <see cref="Microsoft.AspNetCore.Mvc.FromQueryAttribute"/>'s
/// <c>Name</c> override closes that gap explicitly — this is the first query-parameter-taking endpoint
/// anywhere in this .NET solution, so there is no established prior-art convention this diverges from.
/// </para>
/// Legacy Python source being replaced: `apps/execution/presentation/routers/subjects.py`
/// (<c>etmf_completeness_webhook</c>, <c>activate_site_endpoint</c>, <c>get_site_compliance_status</c>).
/// @req:PRD-SUB-001
/// </summary>
public static class SiteComplianceEndpoints
{
    public static IEndpointRouteBuilder MapSiteComplianceEndpoints(this IEndpointRouteBuilder app)
    {
        // `.WithOpenApi()` is deliberately omitted -- see SubjectEndpoints.MapSubjectEndpoints's own remarks:
        // it is obsolete (ASPDEPR002) under this repo's pinned ASP.NET Core version, and this solution treats
        // every warning (deprecation diagnostics included) as a build error under <TreatWarningsAsErrors>.
        app.MapPost("/api/v1/execution/webhooks/etmf", ApplyEtmfWebhookAsync)
            .WithTags("SiteCompliance")
            .WithName("EtmfCompletenessWebhook")
            .Produces<OperationEnvelopeResponse>(StatusCodes.Status200OK)
            .ProducesValidationProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            // Called service to service by eTMF, signed as its service account holding the etmf_service role.
            .RequirePermission("site_compliance:etmf_sync").RequireCallerStudyScope()
            .RequireChangeReasonHeader()
            .AddEndpointFilter<ValidationFilter<EtmfCompletenessWebhookPayload>>();

        app.MapPost("/api/v1/execution/webhooks/etmf/batch", ApplyEtmfWebhookBatchAsync)
            .WithTags("SiteCompliance")
            .WithName("EtmfCompletenessBatchWebhook")
            .Produces<OperationEnvelopeResponse>(StatusCodes.Status200OK)
            .ProducesValidationProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            // Called service to service by eTMF for study-wide startup snapshots, signed as etmf_service.
            .RequirePermission("site_compliance:etmf_sync").RequireCallerStudyScope()
            .RequireChangeReasonHeader()
            .AddEndpointFilter<ValidationFilter<EtmfCompletenessBatchWebhookPayload>>();

        var siteActivationRoutes = app.MapGroup("/api/v1/execution/sites/{siteId}")
            .WithTags("SiteCompliance")
            .RequirePermission("site_compliance:activate")
            .RequireSiteScope("siteId");

        siteActivationRoutes.MapPost("/activate", ActivateSiteAsync)
            .WithName("ActivateSite")
            .Produces<OperationEnvelopeResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .RequireChangeReasonHeader();

        siteActivationRoutes.MapPost("/attest-readiness", AttestSiteReadinessAsync)
            .WithName("AttestSiteReadiness")
            .Produces<OperationEnvelopeResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .RequireChangeReasonHeader();

        app.MapGet("/api/v1/execution/sites/{siteId}/compliance-status", GetSiteComplianceStatusAsync)
            .WithTags("SiteCompliance")
            .WithName("GetSiteComplianceStatus")
            .Produces<ComplianceStatusResponse>(StatusCodes.Status200OK) // always 200 per §1.2 -- never 404
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .RequirePermission("site_compliance:read")
            .RequireSiteScope("siteId");

        return app;
    }

    /// <summary>
    /// <c>POST /api/v1/execution/webhooks/etmf</c>. <see cref="ValidationFilter{TRequest}"/> guarantees
    /// <paramref name="payload"/> already passed <see cref="EtmfCompletenessWebhookPayloadValidator"/> by the
    /// time this runs. <see cref="ISiteComplianceApplicationService.ApplyEtmfWebhookAsync"/> has no
    /// documented failure path (it always upserts), but this still routes through <c>.Match(...)</c> rather
    /// than assuming success unconditionally, so a future failure path added to that method is handled
    /// correctly here without this handler needing a second look.
    /// </summary>
    public static async Task<IResult> ApplyEtmfWebhookAsync(
        EtmfCompletenessWebhookPayload payload,
        ISiteComplianceApplicationService svc,
        CancellationToken ct,
        HttpContext? http = null,
        [FromServices] IKernelLockGuard? lockGuard = null)
    {
        ct.ThrowIfCancellationRequested();

        if (ClinicalScopeGuard.RequireStudyAndOptionalSite(http, payload.StudyId, payload.SiteId, code: ClinicalScopeGuard.ForbiddenCode, requireVerifiedTenant: true) is { } denied)
        {
            return denied;
        }

        if (await ExecutionLockGuard.EnsureUnlockedAsync(lockGuard, payload.StudyId, payload.SiteId, cancellationToken: ct).ConfigureAwait(false) is { } locked)
        {
            return locked;
        }

        var result = await svc.ApplyEtmfWebhookAsync(payload, ct).ConfigureAwait(false);
        return result.Match(
            onSuccess: _ => Results.Ok(new OperationEnvelopeResponse("success", "Compliance cache updated successfully.")),
            onFailure: e => e.ToProblemResult());
    }

    /// <summary>
    /// <c>POST /api/v1/execution/webhooks/etmf/batch</c>. Enforces verified workspace tenant, study, and per-site
    /// caller scopes across all target sites, checks Clinical Kernel write locks for the study and target sites in a
    /// single batch request, and commits only newly created or changed <c>SiteComplianceCache</c> rows in one save.
    /// </summary>
    public static async Task<IResult> ApplyEtmfWebhookBatchAsync(
        EtmfCompletenessBatchWebhookPayload payload,
        ISiteComplianceApplicationService svc,
        CancellationToken ct,
        HttpContext? http = null,
        [FromServices] IKernelLockGuard? lockGuard = null)
    {
        ct.ThrowIfCancellationRequested();

        IReadOnlyList<EtmfSiteCompletenessItem> sites = payload.Sites ?? [];
        string studyCode = payload.StudyId.Value;
        if (sites.Count == 0)
        {
            if (ClinicalScopeGuard.RequireStudyAndOptionalSite(
                http,
                studyCode,
                siteId: null,
                code: ClinicalScopeGuard.ForbiddenCode,
                requireVerifiedTenant: true) is { } studyDenied)
            {
                return studyDenied;
            }
        }
        else
        {
            foreach (var item in sites)
            {
                if (ClinicalScopeGuard.RequireStudyAndSite(
                    http,
                    studyCode,
                    item.SiteId.Value,
                    ClinicalScopeGuard.ForbiddenCode,
                    requireVerifiedTenant: true) is { } siteDenied)
                {
                    return siteDenied;
                }
            }
        }

        List<string> siteIds = sites.Select(s => s.SiteId.Value).ToList();
        if (await ExecutionLockGuard.EnsureUnlockedBatchAsync(lockGuard, studyCode, siteIds, cancellationToken: ct)
            .ConfigureAwait(false) is { } locked)
        {
            return locked;
        }

        var result = await svc.ApplyEtmfWebhookBatchAsync(payload, ct).ConfigureAwait(false);
        return result.Match(
            onSuccess: _ => Results.Ok(new OperationEnvelopeResponse("success", "Compliance cache updated successfully.")),
            onFailure: e => e.ToProblemResult());
    }

    /// <summary>
    /// <c>POST /api/v1/execution/sites/{siteId}/activate</c>. No <see cref="ValidationFilter{TRequest}"/> is
    /// applied, per <see cref="SiteActivationRequest"/>'s own doc comment: its one field is non-nullable, so
    /// ASP.NET Core's JSON body binder already rejects a request missing it before this delegate ever runs.
    /// A non-compliant site's blocked-activation failure surfaces via
    /// <see cref="SubjectErrors.BlockedActivation"/>'s <c>400</c> mapping (this ticket's own AC #3).
    /// </summary>
    public static async Task<IResult> ActivateSiteAsync(
        string siteId,
        SiteActivationRequest request,
        ISiteComplianceApplicationService svc,
        CancellationToken ct,
        HttpContext? http = null,
        [FromServices] IKernelLockGuard? lockGuard = null)
    {
        ct.ThrowIfCancellationRequested();

        if (ClinicalScopeGuard.RequireStudyAndSite(http, request.StudyId, siteId, ClinicalScopeGuard.ForbiddenCode, requireVerifiedTenant: true) is { } denied)
        {
            return denied;
        }

        if (await ExecutionLockGuard.EnsureUnlockedAsync(lockGuard, request.StudyId, siteId, cancellationToken: ct).ConfigureAwait(false) is { } locked)
        {
            return locked;
        }

        var result = await svc.ActivateSiteAsync(siteId, request, ct).ConfigureAwait(false);
        return result.Match(
            onSuccess: _ => Results.Ok(new OperationEnvelopeResponse("success", $"Site {siteId} activated successfully.")),
            onFailure: e => e.ToProblemResult());
    }

    /// <summary>
    /// <c>POST /api/v1/execution/sites/{siteId}/attest-readiness</c>. Records self-attested external regulatory
    /// readiness for <c>SITE_ACTIVATION</c> and activates <paramref name="siteId"/> when the signed gateway posture
    /// does not include <see cref="ProductFamily.Orbit"/>; rejects <c>Orbit</c> workspaces with <c>409 Conflict</c>
    /// so automated eTMF completeness cannot be bypassed.
    /// </summary>
    public static async Task<IResult> AttestSiteReadinessAsync(
        string siteId,
        SiteReadinessAttestationRequest request,
        ISiteComplianceApplicationService svc,
        CancellationToken ct,
        HttpContext? http = null,
        [FromServices] IKernelLockGuard? lockGuard = null)
    {
        ct.ThrowIfCancellationRequested();

        string studyCode = request.StudyId.Value;
        if (ClinicalScopeGuard.RequireStudyAndSite(http, studyCode, siteId, ClinicalScopeGuard.ForbiddenCode, requireVerifiedTenant: true) is { } denied)
        {
            return denied;
        }

        bool workspaceHasOrbit = http?.Items[GatewayAuthenticationHandler.PrincipalItemKey] is Principal principal
            && principal.HasProductFamily(ProductFamily.Orbit);

        if (!workspaceHasOrbit
            && await ExecutionLockGuard.EnsureUnlockedAsync(lockGuard, studyCode, siteId, cancellationToken: ct).ConfigureAwait(false) is { } locked)
        {
            return locked;
        }

        var result = await svc.AttestSiteReadinessAsync(siteId, request, workspaceHasOrbit, ct).ConfigureAwait(false);
        return result.Match(
            onSuccess: _ => Results.Ok(new OperationEnvelopeResponse("success", $"Site {siteId} readiness attested and activated successfully.")),
            onFailure: e => e.ToProblemResult());
    }

    /// <summary>
    /// <c>GET /api/v1/execution/sites/{siteId}/compliance-status</c>. <paramref name="studyId"/> and
    /// <paramref name="milestone"/> are explicitly bound from the snake_case query keys `01_spec.md` §1.2
    /// documents (<c>study_id</c>/<c>milestone</c>) via <see cref="FromQueryAttribute.Name"/> -- see this
    /// class's own remarks for why the design doc's un-annotated sample cannot be reproduced verbatim here.
    /// <paramref name="milestone"/> defaults to <c>"SITE_ACTIVATION"</c> when absent, matching the spec's
    /// documented default exactly. <see cref="ISiteComplianceApplicationService.GetComplianceStatusAsync"/>
    /// has no failure path at all (unlike every other handler in this file/slice) -- always
    /// <see cref="Results.Ok(object?)"/>, never <c>.Match(...)</c>/<c>ToProblemResult()</c>, per this
    /// ticket's own AC #4 and MIG-SUBJ-020's design.
    /// </summary>
    public static async Task<IResult> GetSiteComplianceStatusAsync(
        string siteId,
        [FromQuery(Name = "study_id")] string studyId,
        [FromQuery(Name = "milestone")] string? milestone,
        ISiteComplianceApplicationService svc,
        CancellationToken ct,
        HttpContext? http = null,
        [FromQuery(Name = "valid_at")] DateTimeOffset? validAt = null,
        [FromQuery(Name = "known_at")] DateTimeOffset? knownAt = null)
    {
        ct.ThrowIfCancellationRequested();

        if (ClinicalScopeGuard.RequireStudyAndSite(http, studyId, siteId, ClinicalScopeGuard.ForbiddenCode, requireVerifiedTenant: true) is { } denied)
        {
            return denied;
        }

        string resolvedMilestone = milestone ?? "SITE_ACTIVATION";
        var response = validAt.HasValue || knownAt.HasValue
            ? await svc.GetComplianceStatusAsOfAsync(
                siteId,
                studyId,
                resolvedMilestone,
                validAt ?? knownAt!.Value,
                knownAt ?? validAt!.Value,
                ct).ConfigureAwait(false)
            : await svc.GetComplianceStatusAsync(siteId, studyId, resolvedMilestone, ct).ConfigureAwait(false);
        return Results.Ok(response);
    }
}
