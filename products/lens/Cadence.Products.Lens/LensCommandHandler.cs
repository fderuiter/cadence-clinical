using System;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Commands;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Time;
using Cadence.Products.Lens.CentralLabs;
using Cadence.Products.Lens.Contracts;
using Cadence.Products.Lens.Imaging;
using Cadence.Products.Lens.Persistence;
using Cadence.Products.Lens.ReferenceRanges;
using Cadence.Products.Lens.Telemetry;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Cadence.Products.Lens;

internal sealed class LensCommands(
    LensDbContext db,
    IGxPClock clock,
    IGxPScopeGuard scope,
    IGxPClinicalWriteLock writeLock,
    IServiceProvider services)
    : IGxPCommandHandler<LensCreateReferenceRange, LensWriteResult>,
      IGxPCommandHandler<LensFlagLabObservation, LensWriteResult>,
      IGxPCommandHandler<LensRecordImagingReview, LensWriteResult>,
      IGxPCommandHandler<LensRecordTelemetry, LensWriteResult>
{
    public async Task<GxPCommandResult<LensWriteResult>> HandleAsync(
        LensCreateReferenceRange command,
        CancellationToken cancellationToken)
    {
        LensReferenceRangeRequest request = command.Request;
        if (!IsInScope(command, request.StudyKey, request.SiteKey))
        {
            return OutsideScope();
        }

        if (!LensReferenceRange.IsValid(request))
        {
            return InvalidRequest("Reference bounds, demographic constraints, test code, and units must be valid.");
        }

        if (!await writeLock.IsWritableAsync(request.StudyKey.ToString(), request.SiteKey?.ToString(), null, cancellationToken).ConfigureAwait(false))
        {
            return ScopeNotWritable();
        }

        return await AppendAsync<LensReferenceRange>(
            command, request.StudyKey, request.SiteKey, request, cancellationToken).ConfigureAwait(false);
    }

    public async Task<GxPCommandResult<LensWriteResult>> HandleAsync(
        LensFlagLabObservation command,
        CancellationToken cancellationToken)
    {
        LensLabFlagRequest request = command.Request;
        if (!IsInScope(command, request.StudyKey, request.SiteKey))
        {
            return OutsideScope();
        }

        if (request.ParticipantKey.IsEmpty || request.ObservationRevisionId == Guid.Empty || request.ReferenceRangeId == Guid.Empty
            || string.IsNullOrWhiteSpace(request.TestCode) || string.IsNullOrWhiteSpace(request.Unit) || request.AgeYears < 0)
        {
            return InvalidRequest("Provide an observation revision, participant, reference range, test code, units, and a valid age.");
        }

        if (!await writeLock.IsWritableAsync(request.StudyKey.ToString(), request.SiteKey.ToString(), request.ParticipantKey.ToString(), cancellationToken).ConfigureAwait(false))
        {
            return ScopeNotWritable();
        }

        LensReferenceRange? row = await db.ReferenceRanges.AsNoTracking()
            .SingleOrDefaultAsync(range => range.Id == request.ReferenceRangeId && range.TenantId == command.TenantId && range.IsActive
                && range.StudyKey == request.StudyKey && (range.SiteKey == null || range.SiteKey == request.SiteKey),
                cancellationToken)
            .ConfigureAwait(false);
        if (row is null)
        {
            return GxPCommandResult<LensWriteResult>.Failure("LENS.EVIDENCE_NOT_FOUND", "The reference range was not found in this scope.");
        }

        LensReferenceRangeRequest range = JsonSerializer.Deserialize<LensReferenceRangeRequest>(row.PayloadJson)!;
        if (!LensReferenceRange.AppliesTo(range, request))
        {
            return InvalidRequest("The reference range does not apply to this test, site, unit, age, or sex.");
        }

        var flag = new LensLabFlag(request.ObservationRevisionId, row.Id, LensLabFlagEvidence.Classify(request.Value, range), row.VersionIndex);
        return await AppendAsync<LensLabFlagEvidence>(command, request.StudyKey, request.SiteKey,
            new { request, range, flag }, cancellationToken, labFlag: flag).ConfigureAwait(false);
    }

    public async Task<GxPCommandResult<LensWriteResult>> HandleAsync(
        LensRecordImagingReview command,
        CancellationToken cancellationToken)
    {
        LensImagingReviewRequest request = command.Request;
        if (!IsInScope(command, request.StudyKey, request.SiteKey))
        {
            return OutsideScope();
        }

        if (request.ParticipantKey.IsEmpty || request.ArtifactRevisionId == Guid.Empty || request.DeidentificationCertificateId == Guid.Empty
            || request.AdjudicationSessionId == Guid.Empty)
        {
            return InvalidRequest("Provide the participant, artifact revision, de-identification certificate, and adjudication session.");
        }

        if (!await writeLock.IsWritableAsync(request.StudyKey.ToString(), request.SiteKey.ToString(), request.ParticipantKey.ToString(), cancellationToken).ConfigureAwait(false))
        {
            return ScopeNotWritable();
        }

        ILensImagingEvidenceSource? source = services.GetService<ILensImagingEvidenceSource>();
        if (source is null)
        {
            return ImagingUnavailable();
        }

        LensImagingEvidence? evidence;
        try
        {
            evidence = await source.FindEvidenceAsync(command.TenantId, request, cancellationToken).ConfigureAwait(false);
        }
        catch (HttpRequestException)
        {
            return ImagingUnavailable();
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return ImagingUnavailable();
        }
        catch (JsonException)
        {
            return ImagingUnavailable();
        }
        if (evidence is null)
        {
            return GxPCommandResult<LensWriteResult>.Failure("LENS.EVIDENCE_NOT_FOUND", "Verified imaging evidence was not found in this scope.");
        }

        LensImagingReview? review = LensImagingReviewEvidence.Review(Guid.CreateVersion7(), evidence);
        if (review is null)
        {
            return InvalidRequest("Imaging evidence must include a SHA-256 digest and valid assessments from distinct readers.");
        }

        return await AppendAsync<LensImagingReviewEvidence>(command, request.StudyKey, request.SiteKey,
            new { request, evidence, review }, cancellationToken, imagingReview: review).ConfigureAwait(false);
    }

    public async Task<GxPCommandResult<LensWriteResult>> HandleAsync(
        LensRecordTelemetry command,
        CancellationToken cancellationToken)
    {
        LensTelemetryRequest request = command.Request;
        if (!IsInScope(command, request.StudyKey, request.SiteKey))
        {
            return OutsideScope();
        }

        if (request.ParticipantKey.IsEmpty || request.ObservationRevisionId == Guid.Empty
            || string.IsNullOrWhiteSpace(request.DeviceIdentifier) || string.IsNullOrWhiteSpace(request.Channel)
            || request.RecordedAt == default || request.RecordedAt > clock.UtcNow)
        {
            return InvalidRequest("Provide the observation revision, device, channel, participant, and recorded time.");
        }

        if (!await writeLock.IsWritableAsync(request.StudyKey.ToString(), request.SiteKey.ToString(), request.ParticipantKey.ToString(), cancellationToken).ConfigureAwait(false))
        {
            return ScopeNotWritable();
        }

        return await AppendAsync<LensTelemetryEvidence>(command, request.StudyKey, request.SiteKey, request, cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task<GxPCommandResult<LensWriteResult>> AppendAsync<TEntity>(
        LensCommand command,
        ClinicalStudyId study,
        ClinicalSiteId? site,
        object payload,
        CancellationToken cancellationToken,
        LensLabFlag? labFlag = null,
        LensImagingReview? imagingReview = null)
        where TEntity : class, ILensRecord, new()
    {
        Guid id = imagingReview?.ReviewId ?? Guid.CreateVersion7();
        DateTimeOffset now = clock.UtcNow;
        return await db.ExecuteGxPProductWriteAsync<GxPCommandResult<LensWriteResult>>(
            _ =>
            {
                db.Set<TEntity>().Add(new TEntity
                {
                    Id = id,
                    TenantId = command.TenantId,
                    StudyKey = study,
                    SiteKey = site,
                    PayloadJson = JsonSerializer.Serialize(payload),
                    CreatedAt = now.UtcDateTime,
                    CreatedBy = command.ActorId,
                    ReasonForChange = command.ReasonForChange.Trim(),
                    VersionIndex = 1,
                });

                return Task.FromResult(GxPCommandResult<LensWriteResult>.Success(new LensWriteResult(id, now, labFlag, imagingReview)));
            },
            cancellationToken).ConfigureAwait(false);
    }

    private bool IsInScope(LensCommand command, ClinicalStudyId study, ClinicalSiteId? site) =>
        LensScope.CanAccess(scope, command.Caller, study, site);

    private static GxPCommandResult<LensWriteResult> InvalidRequest(string detail) =>
        GxPCommandResult<LensWriteResult>.Failure("LENS.INVALID_REQUEST", detail);

    private static GxPCommandResult<LensWriteResult> OutsideScope() =>
        GxPCommandResult<LensWriteResult>.Failure("LENS.OUTSIDE_SCOPE", "The requested operation is outside the caller's study or site scope.");

    private static GxPCommandResult<LensWriteResult> ImagingUnavailable() =>
        GxPCommandResult<LensWriteResult>.Failure("LENS.IMAGING_UNAVAILABLE", "Imaging evidence resolution is unavailable.");

    private static GxPCommandResult<LensWriteResult> ScopeNotWritable() =>
        GxPCommandResult<LensWriteResult>.Failure("LENS.SCOPE_NOT_WRITABLE", "The kernel did not confirm write access to the clinical scope.");
}
