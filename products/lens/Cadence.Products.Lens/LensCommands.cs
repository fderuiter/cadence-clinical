using System;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Commands;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Products.Lens.Contracts;

namespace Cadence.Products.Lens;

internal abstract record LensCommand(GxPCallerContext Caller, string ReasonForChange) : IGxPCommand<LensWriteResult>
{
    public ClinicalTenantId TenantId => Caller.TenantId;

    public string ActorId => Caller.ActorId;

    public string? IdempotencyKey => null;
}

internal sealed record LensCreateReferenceRange(GxPCallerContext Caller, LensReferenceRangeRequest Request)
    : LensCommand(Caller, Request.ReasonForChange);

internal sealed record LensFlagLabObservation(GxPCallerContext Caller, LensLabFlagRequest Request)
    : LensCommand(Caller, Request.ReasonForChange);

internal sealed record LensRecordImagingReview(GxPCallerContext Caller, LensImagingReviewRequest Request)
    : LensCommand(Caller, Request.ReasonForChange);

internal sealed record LensRecordTelemetry(GxPCallerContext Caller, LensTelemetryRequest Request)
    : LensCommand(Caller, Request.ReasonForChange);

internal sealed record LensWriteResult(
    Guid Id,
    DateTimeOffset RecordedAt,
    LensLabFlag? LabFlag = null,
    LensImagingReview? ImagingReview = null,
    LensReferenceRangeSummary? ReferenceRange = null);
