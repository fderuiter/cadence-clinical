using System;

using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;

namespace Cadence.Kernel.Governance;

/// <summary>Errors raised by legal-hold management and guarded disposition paths (<c>PLAT-FEAT-703</c> Req 8).</summary>
public static class LegalHoldErrors
{
    /// <summary>Disposition is blocked by an active legal hold.</summary>
    public static readonly KernelError DispositionBlocked = new(
        "K.LegalHold.DispositionBlocked",
        409,
        "Disposition is blocked because an active legal hold applies to the requested scope.");

    /// <summary>Disposition is blocked fail-closed because hold state could not be positively confirmed.</summary>
    public static readonly KernelError HoldStateUnconfirmed = new(
        "K.LegalHold.StateUnconfirmed",
        503,
        "Disposition is blocked fail-closed because legal-hold state could not be positively confirmed.");

    /// <summary>The referenced legal hold does not exist in this tenant.</summary>
    public static readonly KernelError HoldNotFound = new(
        "K.LegalHold.NotFound",
        404,
        "The requested legal hold was not found in this tenant.");

    /// <summary>The legal hold has already been released.</summary>
    public static readonly KernelError HoldAlreadyReleased = new(
        "K.LegalHold.AlreadyReleased",
        409,
        "The legal hold has already been released.");

    /// <summary>A non-empty scope key is required for the requested legal-hold scope.</summary>
    public static readonly KernelError ScopeKeyRequired = new(
        "K.LegalHold.ScopeKeyRequired",
        422,
        "A valid scope key is required for the legal hold.");

    /// <summary>The study targeted by a study-scoped legal hold does not exist in this tenant.</summary>
    public static readonly KernelError StudyNotFound = new(
        "K.LegalHold.StudyNotFound",
        404,
        "The study targeted by the legal hold was not found in this tenant.");
}

/// <summary>
/// Places an audited legal hold over a tenant, study, subject, or record class (<c>PLAT-FEAT-703</c> Req 8).
/// Study-scoped holds synchronize <c>kernel.studies.legal_hold_active</c> directly without duplicating study hold state.
/// </summary>
[KernelCapability("governance.legal_hold.place", VerbClass.Approve, InCatalogue = false)]
[RaisesKernelErrors(
    typeof(LegalHoldErrors),
    nameof(LegalHoldErrors.ScopeKeyRequired),
    nameof(LegalHoldErrors.StudyNotFound))]
[NoValidator(NoValidatorAttribute.HandlerChecksInputs)]
public sealed record PlaceLegalHold(
    TenantId TenantId,
    Guid HoldId,
    LegalHoldScope Scope,
    string ScopeKey,
    string IdempotencyKey,
    string ReasonForChange) : ICommand<LegalHoldRecord>;

/// <summary>
/// Releases an active legal hold by appending an immutable release event (<c>PLAT-FEAT-703</c> Req 8).
/// Study-scoped releases clear <c>kernel.studies.legal_hold_active</c> only when no other active hold targets the study.
/// </summary>
[KernelCapability("governance.legal_hold.release", VerbClass.Approve, InCatalogue = false)]
[RaisesKernelErrors(
    typeof(LegalHoldErrors),
    nameof(LegalHoldErrors.HoldNotFound),
    nameof(LegalHoldErrors.HoldAlreadyReleased))]
[NoValidator(NoValidatorAttribute.HandlerChecksInputs)]
public sealed record ReleaseLegalHold(
    TenantId TenantId,
    Guid HoldId,
    string IdempotencyKey,
    string ReasonForChange) : ICommand<LegalHoldRecord>;
