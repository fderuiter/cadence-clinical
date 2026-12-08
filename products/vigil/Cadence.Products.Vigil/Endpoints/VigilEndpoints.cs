using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Time;
using Cadence.Products.Folio.Contracts;
using Cadence.Products.Vigil.CecAdjudication;
using Cadence.Products.Vigil.Contracts;
using Cadence.Products.Vigil.E2bExport;
using Cadence.Products.Vigil.Persistence;
using Cadence.Products.Vigil.SaeReconciliation;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Cadence.Products.Vigil.Endpoints;

internal static class VigilEndpoints
{
    internal const string CecSignatureAction = "vigil.cec.chair_adjudicate";

    internal static void MapVigilEndpoints(this IEndpointRouteBuilder endpoints, string prefix)
    {
        RouteGroupBuilder vigil = endpoints.MapGroup(prefix).WithTags("Vigil");
        RouteGroupBuilder site = vigil.MapGroup("/studies/{studyKey:guid}/sites/{siteKey:guid}")
            .AddEndpointFilter(new VigilSiteScopeFilter());

        site.MapPost("/safety-cases", RegisterCaseAsync)
            .WithName("VigilRegisterSafetyCase")
            .RequireGxPCapability("vigil.safety.manage")
            .Produces<SafetyCaseSummary>(StatusCodes.Status201Created)
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status409Conflict);

        site.MapGet("/safety-cases/{caseId:guid}", GetCaseAsync)
            .WithName("VigilGetSafetyCase")
            .RequireGxPCapability("vigil.safety.read")
            .Produces<SafetyCaseSummary>()
            .Produces(StatusCodes.Status404NotFound);

        site.MapPost("/safety-cases/{caseId:guid}/reconciliation", ReconcileCaseAsync)
            .WithName("VigilReconcileSae")
            .RequireGxPCapability("vigil.reconciliation.run")
            .Produces<SaeReconciliationSummary>(StatusCodes.Status201Created)
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status409Conflict);

        site.MapPost("/cec/dossiers", RegisterDossierAsync)
            .WithName("VigilRegisterCecDossier")
            .RequireGxPCapability("vigil.cec.manage")
            .Produces<CecDossierSummary>(StatusCodes.Status201Created)
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status409Conflict);

        site.MapGet("/cec/dossiers/{dossierId}", GetDossierAsync)
            .WithName("VigilGetCecDossier")
            .RequireGxPCapability("vigil.cec.read")
            .Produces<CecDossierSummary>()
            .Produces(StatusCodes.Status404NotFound);

        site.MapPost("/cec/dossiers/{dossierId}/chair-adjudicate", AdjudicateAsync)
            .WithName("VigilChairAdjudicateDossier")
            .RequireGxPCapability("vigil.cec.adjudicate")
            .RequireGxPProductSignature(CecSignatureAction, http => http.Request.Path.Value ?? string.Empty)
            .Produces<CecDossierSummary>()
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status423Locked);

        vigil.MapGet("/cec/dossiers/{id}", GetDirectDossierAsync)
            .WithName("VigilGetCecDossierDirect")
            .RequireGxPCapability("vigil.cec.read")
            .Produces<CecDossierSummary>()
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound);

        vigil.MapPost("/cec/dossiers/{id}/chair-adjudicate", AdjudicateDirectAsync)
            .WithName("VigilChairAdjudicateDossierDirect")
            .RequireGxPCapability("vigil.cec.adjudicate")
            .RequireGxPProductSignature(CecSignatureAction, http => http.Request.Path.Value ?? string.Empty)
            .Produces<CecDossierSummary>()
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status423Locked);

        vigil.MapPost("/icsr/render", VigilE2BExport.RenderAsync)
            .WithName("VigilRenderIcsrReport")
            .RequireGxPCapability("vigil.e2b.export")
            .Produces<string>(200, "application/xml")
            .ProducesValidationProblem()
            .ProducesProblem(403)
            .ProducesProblem(500);
    }

    private static async Task<IResult> RegisterCaseAsync(Guid studyKey, Guid siteKey, RegisterSafetyCase request,
        VigilDbContext db, IGxPScopeGuard scope, IGxPClock clock, HttpContext http, CancellationToken ct)
    {
        if (request.ParticipantKey.Value == Guid.Empty || request.OnsetDate == default || string.IsNullOrWhiteSpace(request.EventCode)
            || string.IsNullOrWhiteSpace(request.ReportedTerm) || string.IsNullOrWhiteSpace(request.Reason))
        {
            return TypedResults.BadRequest();
        }

        GxPCallerContext caller = scope.ResolveCaller(http);
        var record = new SafetyCase
        {
            Id = Guid.CreateVersion7(),
            TenantId = caller.TenantId,
            StudyKey = new ClinicalStudyId(studyKey),
            SiteKey = new ClinicalSiteId(siteKey),
            ParticipantKey = request.ParticipantKey,
            EventCode = request.EventCode.Trim(),
            ReportedTerm = request.ReportedTerm.Trim(),
            OnsetDate = request.OnsetDate,
            IsSerious = request.IsSerious,
            CreatedAt = clock.UtcNow.UtcDateTime,
            CreatedBy = caller.ActorId,
            ReasonForChange = request.Reason.Trim(),
        };
        return await db.ExecuteGxPProductWriteAsync<IResult>(async token =>
        {
            if (await db.SafetyCases.AnyAsync(row => row.TenantId == record.TenantId && row.StudyKey == record.StudyKey
                && row.SiteKey == record.SiteKey && row.EventCode == record.EventCode, token).ConfigureAwait(false))
            {
                return TypedResults.Conflict();
            }

            db.SafetyCases.Add(record);
            return TypedResults.Created($"/api/v1/vigil/studies/{studyKey:D}/sites/{siteKey:D}/safety-cases/{record.Id:D}", ToSummary(record));
        }, ct).ConfigureAwait(false);
    }

    private static async Task<IResult> GetCaseAsync(Guid studyKey, Guid siteKey, Guid caseId,
        IVigilSafetyCases cases, IGxPScopeGuard scope, HttpContext http, CancellationToken ct)
    {
        SafetyCaseSummary? record = await cases.FindAsync(scope.ResolveCaller(http), new(studyKey), new(siteKey), caseId, ct)
            .ConfigureAwait(false);
        return record is null ? TypedResults.NotFound() : TypedResults.Ok(record);
    }

    private static async Task<IResult> ReconcileCaseAsync(Guid studyKey, Guid siteKey, Guid caseId,
        ReconcileSae request, VigilDbContext db, IFolioFormService folio, IGxPScopeGuard scope, IGxPClock clock,
        HttpContext http, CancellationToken ct)
    {
        if (request.FolioFormId == Guid.Empty || request.ExpectedFolioRevision < 1 || string.IsNullOrWhiteSpace(request.Reason))
        {
            return TypedResults.BadRequest();
        }

        GxPCallerContext caller = scope.ResolveCaller(http);
        var study = new ClinicalStudyId(studyKey);
        var site = new ClinicalSiteId(siteKey);
        SafetyCase? record = await db.SafetyCases.AsNoTracking()
            .SingleOrDefaultAsync(row => row.Id == caseId && row.TenantId == caller.TenantId
                && row.StudyKey == study && row.SiteKey == site, ct).ConfigureAwait(false);
        if (record is null)
        {
            return TypedResults.NotFound();
        }

        FolioFormSummary? form = await folio.GetFormAsync(caller.TenantId, request.FolioFormId, ct).ConfigureAwait(false);
        if (form is null || form.TenantKey != caller.TenantId || form.StudyKey != study || form.SiteKey != site
            || form.ParticipantKey != record.ParticipantKey || !string.Equals(form.FormCode, "SAE", StringComparison.OrdinalIgnoreCase))
        {
            return TypedResults.NotFound();
        }

        if (form.VersionIndex != request.ExpectedFolioRevision || form.Status != "Signed"
            || string.IsNullOrWhiteSpace(form.SignatureReceiptId) || string.IsNullOrWhiteSpace(form.AuditBlockHash))
        {
            return TypedResults.Conflict();
        }

        IReadOnlyList<SaeDiscrepancy> discrepancies = SaeFieldComparison.Compare(form, ToSummary(record));
        var reconciliation = new Persistence.SaeReconciliation
        {
            Id = Guid.CreateVersion7(),
            TenantId = caller.TenantId,
            StudyKey = study,
            SiteKey = site,
            SafetyCaseId = caseId,
            FolioFormId = form.FormId,
            FolioRevision = form.VersionIndex,
            FolioAuditBlockHash = form.AuditBlockHash,
            CaseRevision = record.VersionIndex,
            ComparisonVersion = SaeFieldComparison.Version,
            DiscrepanciesJson = JsonSerializer.Serialize(discrepancies),
            CreatedAt = clock.UtcNow.UtcDateTime,
            CreatedBy = caller.ActorId,
            ReasonForChange = request.Reason.Trim(),
        };

        return await db.ExecuteGxPProductWriteAsync<IResult>(_ =>
        {
            db.SaeReconciliations.Add(reconciliation);
            var summary = new SaeReconciliationSummary(reconciliation.Id, caseId, form.FormId, form.VersionIndex,
                reconciliation.ComparisonVersion, discrepancies);
            return Task.FromResult<IResult>(TypedResults.Json(summary, statusCode: 201));
        }, ct).ConfigureAwait(false);
    }

    private static async Task<IResult> RegisterDossierAsync(Guid studyKey, Guid siteKey,
        RegisterCecDossier request, VigilDbContext db, IGxPScopeGuard scope, IGxPClock clock, HttpContext http, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.DossierId) || string.IsNullOrWhiteSpace(request.MaskedSubjectCode)
            || request.SafetyCaseId == Guid.Empty
            || string.IsNullOrWhiteSpace(request.ReaderOneClassification) || string.IsNullOrWhiteSpace(request.ReaderTwoClassification)
            || string.IsNullOrWhiteSpace(request.Reason)
            || string.Equals(request.ReaderOneClassification.Trim(), request.ReaderTwoClassification.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return TypedResults.BadRequest();
        }

        GxPCallerContext caller = scope.ResolveCaller(http);
        var study = new ClinicalStudyId(studyKey);
        var site = new ClinicalSiteId(siteKey);
        SafetyCase? source = await db.SafetyCases.AsNoTracking()
            .SingleOrDefaultAsync(row => row.Id == request.SafetyCaseId && row.TenantId == caller.TenantId
                && row.StudyKey == study && row.SiteKey == site, ct).ConfigureAwait(false);
        if (source is null)
        {
            return TypedResults.NotFound();
        }

        var dossier = new CecDossier
        {
            Id = Guid.CreateVersion7(),
            TenantId = caller.TenantId,
            StudyKey = study,
            SiteKey = site,
            SafetyCaseId = source.Id,
            DossierCode = request.DossierId.Trim(),
            MaskedSubjectCode = request.MaskedSubjectCode.Trim(),
            ReportedTerm = source.ReportedTerm,
            ReportedOnsetDate = source.OnsetDate,
            ReaderOneClassification = request.ReaderOneClassification.Trim(),
            ReaderTwoClassification = request.ReaderTwoClassification.Trim(),
            CreatedAt = clock.UtcNow.UtcDateTime,
            CreatedBy = caller.ActorId,
            ReasonForChange = request.Reason.Trim(),
        };

        return await db.ExecuteGxPProductWriteAsync<IResult>(async token =>
        {
            if (await db.CecDossiers.AnyAsync(row => row.TenantId == dossier.TenantId && row.StudyKey == dossier.StudyKey
                && row.SiteKey == dossier.SiteKey && row.DossierCode == dossier.DossierCode, token).ConfigureAwait(false))
            {
                return TypedResults.Conflict();
            }

            db.CecDossiers.Add(dossier);
            return TypedResults.Created($"/api/v1/vigil/studies/{studyKey:D}/sites/{siteKey:D}/cec/dossiers/{Uri.EscapeDataString(dossier.DossierCode)}",
                ToSummary(dossier));
        }, ct).ConfigureAwait(false);
    }

    private static async Task<IResult> GetDossierAsync(Guid studyKey, Guid siteKey, string dossierId,
        VigilDbContext db, IGxPScopeGuard scope, HttpContext http, CancellationToken ct)
    {
        ClinicalTenantId tenant = scope.ResolveCaller(http).TenantId;
        CecDossier? record = await FindDossierAsync(db.CecDossiers.AsNoTracking(), tenant, new(studyKey), new(siteKey), dossierId, ct)
            .ConfigureAwait(false);
        return record is null ? TypedResults.NotFound() : TypedResults.Ok(ToSummary(record));
    }

    private static async Task<IResult> GetDirectDossierAsync(string id,
        VigilDbContext db, IGxPScopeGuard scope, HttpContext http, CancellationToken ct)
    {
        GxPCallerContext caller = scope.ResolveCaller(http);
        CecDossier? record = await FindDirectDossierAsync(db.CecDossiers.AsNoTracking(), caller.TenantId, id, ct)
            .ConfigureAwait(false);
        if (record is null)
        {
            return TypedResults.NotFound();
        }

        return CanAccessDossierScope(scope, caller, record)
            ? TypedResults.Ok(ToSummary(record))
            : TypedResults.Forbid();
    }

    private static Task<IResult> AdjudicateAsync(Guid studyKey, Guid siteKey, string dossierId,
        ChairAdjudication request, VigilDbContext db, IGxPScopeGuard scope, IGxPClinicalWriteLock writeLock,
        IGxPClock clock, HttpContext http, CancellationToken ct) =>
        AdjudicateCoreAsync(
            request,
            db,
            scope,
            writeLock,
            clock,
            http,
            (rows, tenant, token) => FindDossierAsync(rows, tenant, new(studyKey), new(siteKey), dossierId, token),
            enforceScopeCheck: false,
            ct);

    private static Task<IResult> AdjudicateDirectAsync(string id,
        ChairAdjudication request, VigilDbContext db, IGxPScopeGuard scope, IGxPClinicalWriteLock writeLock,
        IGxPClock clock, HttpContext http, CancellationToken ct) =>
        AdjudicateCoreAsync(
            request,
            db,
            scope,
            writeLock,
            clock,
            http,
            (rows, tenant, token) => FindDirectDossierAsync(rows, tenant, id, token),
            enforceScopeCheck: true,
            ct);

    private static async Task<IResult> AdjudicateCoreAsync(
        ChairAdjudication request,
        VigilDbContext db,
        IGxPScopeGuard scope,
        IGxPClinicalWriteLock writeLock,
        IGxPClock clock,
        HttpContext http,
        Func<IQueryable<CecDossier>, ClinicalTenantId, CancellationToken, Task<CecDossier?>> findDossierAsync,
        bool enforceScopeCheck,
        CancellationToken ct)
    {
        if (request.ExpectedVersionIndex < 1 || request.FinalOnsetDate == default
            || string.IsNullOrWhiteSpace(request.FinalClassification) || string.IsNullOrWhiteSpace(request.Rationale)
            || string.IsNullOrWhiteSpace(request.SigningIntent))
        {
            return TypedResults.BadRequest();
        }

        GxPCallerContext caller = scope.ResolveCaller(http);
        try
        {
            return await db.ExecuteGxPProductWriteAsync<IResult>(async token =>
            {
                CecDossier? record = await findDossierAsync(db.CecDossiers, caller.TenantId, token).ConfigureAwait(false);
                if (record is null)
                {
                    return TypedResults.NotFound();
                }

                if (enforceScopeCheck && !CanAccessDossierScope(scope, caller, record))
                {
                    return TypedResults.Forbid();
                }

                if (record.VersionIndex != request.ExpectedVersionIndex || record.DeterminationJson is not null)
                {
                    return TypedResults.Conflict();
                }

                var subject = await db.SafetyCases.AsNoTracking().Where(row => row.Id == record.SafetyCaseId
                    && row.TenantId == record.TenantId && row.StudyKey == record.StudyKey && row.SiteKey == record.SiteKey)
                    .Select(row => new { row.ParticipantKey }).SingleOrDefaultAsync(token).ConfigureAwait(false);
                if (subject is null || !await writeLock.IsWritableAsync(record.StudyKey.ToString(), record.SiteKey.ToString(),
                    subject.ParticipantKey.ToString(), token).ConfigureAwait(false))
                {
                    return TypedResults.Problem(statusCode: StatusCodes.Status423Locked, title: "K.Observation.Locked");
                }

                CecDetermination determination = CecDecision.Sign(caller.TenantId, record.Id, request, caller.ActorId, clock.UtcNow);
                record.DeterminationJson = JsonSerializer.Serialize(determination);
                record.ReasonForChange = request.SigningIntent.Trim();
                record.VersionIndex++;
                return TypedResults.Ok(ToSummary(record));
            }, ct).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException)
        {
            return TypedResults.Conflict();
        }
    }

    private static bool CanAccessDossierScope(IGxPScopeGuard scope, GxPCallerContext caller, CecDossier record) =>
        !caller.IsParticipant
        && scope.CanAccessStudy(caller, record.StudyKey.ToString())
        && scope.CanAccessSite(caller, record.SiteKey.ToString());

    private static Task<CecDossier?> FindDossierAsync(IQueryable<CecDossier> rows, ClinicalTenantId tenant,
        ClinicalStudyId study, ClinicalSiteId site, string dossier, CancellationToken ct) =>
        rows.SingleOrDefaultAsync(row => row.TenantId == tenant && row.StudyKey == study && row.SiteKey == site
            && row.DossierCode == dossier, ct);

    private static Task<CecDossier?> FindDirectDossierAsync(IQueryable<CecDossier> rows, ClinicalTenantId tenant,
        string dossierIdOrCode, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(dossierIdOrCode))
        {
            return Task.FromResult<CecDossier?>(null);
        }

        string trimmed = dossierIdOrCode.Trim();
        return Guid.TryParse(trimmed, out Guid parsedId)
            ? rows.SingleOrDefaultAsync(row => row.TenantId == tenant && (row.Id == parsedId || row.DossierCode == trimmed), ct)
            : rows.SingleOrDefaultAsync(row => row.TenantId == tenant && row.DossierCode == trimmed, ct);
    }

    private static SafetyCaseSummary ToSummary(SafetyCase row) =>
        new(row.Id, row.EventCode, row.ReportedTerm, row.OnsetDate, row.IsSerious);

    private static CecDossierSummary ToSummary(CecDossier row) =>
        new(row.DossierCode, row.MaskedSubjectCode, row.ReportedTerm, row.ReportedOnsetDate,
            row.DeterminationJson is null ? "ESCALATED_TO_CHAIR" : "FINALIZED_BY_CHAIR", row.VersionIndex,
            row.DeterminationJson is null ? null : JsonSerializer.Deserialize<CecDetermination>(row.DeterminationJson));
}
