using System;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json;

namespace Cadence.Apps.Payments.Domain;

public class Payable
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string StudyId { get; set; } = string.Empty;
    public string SiteId { get; set; } = string.Empty;
    public string ContractId { get; set; } = string.Empty;
    public string SubjectId { get; set; } = string.Empty;
    public string VisitCode { get; set; } = string.Empty;
    public string? FormId { get; set; }
    public string? ProcedureCode { get; set; }
    public string? ProcedureName { get; set; }
    public string TriggerType { get; set; } = string.Empty;
    public string TriggerEventId { get; set; } = string.Empty;
    public string TriggerSource { get; set; } = "EDC_SERVICE";
    public decimal BaseAmount { get; set; }
    public decimal OverheadAmount { get; set; }
    public decimal PatientStipendAmount { get; set; }
    public decimal TravelReimbursementAmount { get; set; }
    public decimal GrossAmount { get; set; }
    public decimal WithholdingRate { get; set; } = 10.0m;
    public decimal WithholdingAmount { get; set; }
    public decimal NetAmount { get; set; }
    public string Currency { get; set; } = "USD";

    private string _status = PayableStatus.TRIGGERED.ToString();
    public string Status
    {
        get => _status;
        init
        {
            if (!PaymentStatusExtensions.IsValidPayableStatus(value))
            {
                throw new InvalidStateTransitionException(
                    nameof(Payable),
                    _status,
                    value,
                    $"'{value}' is not a valid declared status for {nameof(Payable)}.");
            }
            _status = value.ToUpperInvariant();
        }
    }

    public bool IsSdvGated { get; set; }
    public DateTimeOffset? SdvVerifiedAt { get; set; }
    public string? SdvVerifiedBy { get; set; }
    public required DateTimeOffset CreatedAt { get; set; }
    public required string CreatedBy { get; set; }
    public required DateTimeOffset UpdatedAt { get; set; }
    public string? ReasonForChange { get; set; }
    public int VersionIndex { get; set; } = 1;

    /// <summary>
    /// Verifies source data (SDV) for this payable.
    /// </summary>
    public void VerifySourceData(string verifiedBy, DateTimeOffset verifiedAt)
    {
        if (string.IsNullOrWhiteSpace(verifiedBy))
        {
            throw new ArgumentException("Verifier user identifier is required.", nameof(verifiedBy));
        }

        if (string.Equals(_status, PayableStatus.INVOICED.ToString(), StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidStateTransitionException(
                nameof(Payable),
                _status,
                PayableStatus.VERIFIED.ToString(),
                $"Cannot verify source data for payable '{Id}' because it has already been invoiced.");
        }

        if (string.Equals(_status, PayableStatus.CANCELLED.ToString(), StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidStateTransitionException(
                nameof(Payable),
                _status,
                PayableStatus.VERIFIED.ToString(),
                $"Cannot verify source data for payable '{Id}' because it is cancelled.");
        }

        SdvVerifiedBy = verifiedBy;
        SdvVerifiedAt = verifiedAt;
        _status = PayableStatus.VERIFIED.ToString();
        UpdatedAt = verifiedAt;
        VersionIndex += 1;
    }

    /// <summary>
    /// Transitions this payable to INVOICED status, verifying that source data verification
    /// rules are satisfied if SDV is gated.
    /// </summary>
    public void MarkInvoiced(DateTimeOffset invoicedAt)
    {
        if (string.Equals(_status, PayableStatus.INVOICED.ToString(), StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidStateTransitionException(
                nameof(Payable),
                _status,
                PayableStatus.INVOICED.ToString(),
                $"Payable '{Id}' is already invoiced. Duplicate invoicing is prohibited.");
        }

        if (string.Equals(_status, PayableStatus.CANCELLED.ToString(), StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidStateTransitionException(
                nameof(Payable),
                _status,
                PayableStatus.INVOICED.ToString(),
                $"Cannot invoice payable '{Id}' because it has been cancelled.");
        }

        if (IsSdvGated && (!SdvVerifiedAt.HasValue || string.IsNullOrWhiteSpace(SdvVerifiedBy)))
        {
            throw new InvalidStateTransitionException(
                nameof(Payable),
                _status,
                PayableStatus.INVOICED.ToString(),
                $"Payable '{Id}' cannot be invoiced because source data verification (SDV) is pending.");
        }

        _status = PayableStatus.INVOICED.ToString();
        UpdatedAt = invoicedAt;
        VersionIndex += 1;
    }

    /// <summary>
    /// Cancels this payable, preventing subsequent invoicing.
    /// </summary>
    public void Cancel(DateTimeOffset cancelledAt, string? reason = null)
    {
        if (string.Equals(_status, PayableStatus.INVOICED.ToString(), StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidStateTransitionException(
                nameof(Payable),
                _status,
                PayableStatus.CANCELLED.ToString(),
                $"Cannot cancel payable '{Id}' because it has already been invoiced.");
        }

        _status = PayableStatus.CANCELLED.ToString();
        if (!string.IsNullOrWhiteSpace(reason))
        {
            ReasonForChange = reason;
        }
        UpdatedAt = cancelledAt;
        VersionIndex += 1;
    }
}
