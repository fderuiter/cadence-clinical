using System;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Modules;
using Cadence.Kernel.References;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace Cadence.Kernel.Api;

/// <summary>
/// Sets the IANA time zone a site, or one study at a site, keeps clinical time in (<c>CORE-NFR-713</c>). The zone decides
/// the site-local dates of the visit schedule and the zone recorded with eCRF form times, so each change carries a
/// reason for change, is audited and raises an event; it is refused while a write-denying lock covers the study, and
/// once a visit is recorded at a study site whose effective zone would change.
/// </summary>
public static class KernelSiteTimeZoneEndpoints
{
    internal static void MapRoutes(RouteGroupBuilder group)
    {
        group.MapPut("/sites/{siteRef}/time-zone", SetSiteTimeZoneAsync)
            .WithName("KernelSetSiteTimeZone")
            .WithSummary("Sets or clears an investigational site's IANA time zone (site.set_time_zone, CORE-NFR-713).")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesKernelErrors(
            [
                .. KernelErrors.CommandPipeline,
                StudyErrors.SiteUnknown,
                StudyErrors.TimeZoneInvalid,
                StudyErrors.TimeZoneFixedByRecordedVisits,
                ObservationErrors.Locked,
            ]);

        group.MapPut("/study-sites/{studySiteRef}/time-zone", SetStudySiteTimeZoneAsync)
            .WithName("KernelSetStudySiteTimeZone")
            .WithSummary("Sets or clears one study's IANA time zone at a site, overriding the site's own zone (study_site.set_time_zone, CORE-NFR-713).")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesKernelErrors(
            [
                .. KernelErrors.CommandPipeline,
                EffectivityErrors.StudySiteUnknown,
                StudyErrors.TimeZoneInvalid,
                StudyErrors.TimeZoneFixedByRecordedVisits,
                ObservationErrors.Locked,
            ]);
    }

    internal static async Task<Results<Ok<KernelSiteTimeZoneResponse>, ProblemHttpResult>> SetSiteTimeZoneAsync(
        string siteRef,
        KernelSetTimeZoneRequest? request,
        HttpContext context,
        IKernelCommandSender sender,
        IKernelChangeReason changeReason,
        CancellationToken cancellationToken)
    {
        if (!TryParse(siteRef, out SiteId siteId))
        {
            return KernelProblems.BadRequest("Invalid NodeRef", $"'{siteRef}' is not a site NodeRef (site:<uuid>).");
        }

        if (request is null)
        {
            return KernelProblems.BadRequest("Invalid time zone request", "Provide time_zone (an IANA identifier, or null to clear it).");
        }

        var (idempotencyKey, reason, headerProblem) = KernelProtocolGovernanceEndpoints.ReadMutationHeaders(context, changeReason);
        if (headerProblem is not null)
        {
            return headerProblem;
        }

        var result = await sender.SendAsync(
            new SetSiteTimeZone(KernelRequestTenant.Get(context), siteId, request.TimeZone, idempotencyKey, reason),
            cancellationToken: cancellationToken).ConfigureAwait(false);
        if (!result.IsSuccess)
        {
            return KernelErrorEndpoints.Problem(result.Error!);
        }

        var state = result.Value!;
        return TypedResults.Ok(new KernelSiteTimeZoneResponse(NodeRef.For(state.SiteId).ToString(), state.TimeZone, state.Changed));
    }

    internal static async Task<Results<Ok<KernelStudySiteTimeZoneResponse>, ProblemHttpResult>> SetStudySiteTimeZoneAsync(
        string studySiteRef,
        KernelSetTimeZoneRequest? request,
        HttpContext context,
        IKernelCommandSender sender,
        IKernelChangeReason changeReason,
        CancellationToken cancellationToken)
    {
        if (!TryParse(studySiteRef, out StudySiteId studySiteId))
        {
            return KernelProblems.BadRequest("Invalid NodeRef", $"'{studySiteRef}' is not a study_site NodeRef (study_site:<uuid>).");
        }

        if (request is null)
        {
            return KernelProblems.BadRequest("Invalid time zone request", "Provide time_zone (an IANA identifier, or null to clear it).");
        }

        var (idempotencyKey, reason, headerProblem) = KernelProtocolGovernanceEndpoints.ReadMutationHeaders(context, changeReason);
        if (headerProblem is not null)
        {
            return headerProblem;
        }

        var result = await sender.SendAsync(
            new SetStudySiteTimeZone(KernelRequestTenant.Get(context), studySiteId, request.TimeZone, idempotencyKey, reason),
            cancellationToken: cancellationToken).ConfigureAwait(false);
        if (!result.IsSuccess)
        {
            return KernelErrorEndpoints.Problem(result.Error!);
        }

        var state = result.Value!;
        return TypedResults.Ok(new KernelStudySiteTimeZoneResponse(
            NodeRef.For(state.StudySiteId).ToString(), state.TimeZoneOverride, state.EffectiveTimeZone, state.Changed));
    }

    private static bool TryParse(string raw, out SiteId id)
    {
        if (NodeRef.TryParse(raw, out var parsed) && parsed is not null && parsed.TryGetId(out id))
        {
            return true;
        }

        id = Guid.TryParse(raw, out var guid) && guid != Guid.Empty ? SiteId.FromGuid(guid) : SiteId.Empty;
        return !id.IsEmpty;
    }

    private static bool TryParse(string raw, out StudySiteId id)
    {
        if (NodeRef.TryParse(raw, out var parsed) && parsed is not null && parsed.TryGetId(out id))
        {
            return true;
        }

        id = Guid.TryParse(raw, out var guid) && guid != Guid.Empty ? StudySiteId.FromGuid(guid) : StudySiteId.Empty;
        return !id.IsEmpty;
    }
}

/// <summary>Request body for <c>PUT /api/v1/kernel/sites/{siteRef}/time-zone</c> and <c>PUT /api/v1/kernel/study-sites/{studySiteRef}/time-zone</c>.</summary>
/// <param name="TimeZone">IANA time zone identifier (for example <c>America/New_York</c>), or null to clear it.</param>
public sealed record KernelSetTimeZoneRequest(string? TimeZone);

/// <summary>A site's time zone after <c>PUT /api/v1/kernel/sites/{siteRef}/time-zone</c>.</summary>
/// <param name="SiteRef">Site <c>NodeRef</c>.</param>
/// <param name="TimeZone">The site's IANA time zone, or null when cleared.</param>
/// <param name="Changed">False when the site already had this zone (no event was raised).</param>
public sealed record KernelSiteTimeZoneResponse(string SiteRef, string? TimeZone, bool Changed);

/// <summary>A study site's time zone after <c>PUT /api/v1/kernel/study-sites/{studySiteRef}/time-zone</c>.</summary>
/// <param name="StudySiteRef">Study site <c>NodeRef</c>.</param>
/// <param name="TimeZone">The study site's own zone, or null when it uses its site's.</param>
/// <param name="EffectiveTimeZone">The zone the study site keeps clinical time in: its own, else its site's, else null.</param>
/// <param name="Changed">False when the study site already had this zone (no event was raised).</param>
public sealed record KernelStudySiteTimeZoneResponse(string StudySiteRef, string? TimeZone, string? EffectiveTimeZone, bool Changed);
