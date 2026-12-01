using System;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json;

namespace Cadence.Apps.Payments.Domain;

public class SelfBillingInvoice
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string InvoiceNumber { get; set; } = string.Empty;
    public string StudyId { get; set; } = string.Empty;
    public string SiteId { get; set; } = string.Empty;
    public string ContractId { get; set; } = string.Empty;
    public string BillingCycle { get; set; } = "MONTHLY";
    public string PeriodStart { get; set; } = string.Empty;
    public string PeriodEnd { get; set; } = string.Empty;
    public string Currency { get; set; } = "USD";
    public decimal TotalBaseAmount { get; set; }
    public decimal TotalOverheadAmount { get; set; }
    public decimal TotalPatientStipend { get; set; }
    public decimal TotalTravelReimbursement { get; set; }
    public decimal TotalGrossAmount { get; set; }
    public decimal TotalHoldbackAmount { get; set; }
    public decimal TotalNetAmount { get; set; }
    public int PayableCount { get; set; }

    private string _status = SelfBillingInvoiceStatus.DRAFT.ToString();
    public string Status
    {
        get => _status;
        init
        {
            if (!PaymentStatusExtensions.IsValidInvoiceStatus(value))
            {
                throw new InvalidStateTransitionException(
                    nameof(SelfBillingInvoice),
                    _status,
                    value,
                    $"'{value}' is not a valid declared status for {nameof(SelfBillingInvoice)}.");
            }
            _status = value.ToUpperInvariant();
        }
    }

    public string? ApprovedBy { get; set; }
    public DateTimeOffset? ApprovedAt { get; set; }
    public string? ErpSystem { get; set; } = "SAP";
    public string? ErpReferenceId { get; set; }
    public string ErpSyncStatus { get; set; } = "PENDING";
    public DateTimeOffset? ErpSyncedAt { get; set; }
    public string? ReconciledBy { get; set; }
    public DateTimeOffset? ReconciledAt { get; set; }
    public string? ReconciliationReference { get; set; }
    public string? ReconciliationNotes { get; set; }
    public required DateTimeOffset CreatedAt { get; set; }
    public required string CreatedBy { get; set; }
    public required DateTimeOffset UpdatedAt { get; set; }
    public string? ReasonForChange { get; set; }
    public int VersionIndex { get; set; } = 1;

    /// <summary>
    /// Approves this draft invoice, authorizing it for ERP export and settlement.
    /// </summary>
    public void Approve(string approvedBy, DateTimeOffset approvedAt)
    {
        if (string.IsNullOrWhiteSpace(approvedBy))
        {
            throw new ArgumentException("Approver user identifier is required.", nameof(approvedBy));
        }

        if (!string.Equals(_status, SelfBillingInvoiceStatus.DRAFT.ToString(), StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidStateTransitionException(
                nameof(SelfBillingInvoice),
                _status,
                SelfBillingInvoiceStatus.APPROVED.ToString(),
                $"Invoice '{InvoiceNumber}' cannot be approved because it is in status '{_status}', but '{SelfBillingInvoiceStatus.DRAFT}' is required.");
        }

        _status = SelfBillingInvoiceStatus.APPROVED.ToString();
        ApprovedBy = approvedBy;
        ApprovedAt = approvedAt;
        UpdatedAt = approvedAt;
        VersionIndex += 1;
    }

    /// <summary>
    /// Records export to an external ERP system. Requires APPROVED or RECONCILED status.
    /// Blocks export if the invoice is in DRAFT, CANCELLED, or any unapproved status.
    /// </summary>
    public void ExportToErp(string erpSystem, string erpReferenceId, DateTimeOffset exportedAt)
    {
        if (string.IsNullOrWhiteSpace(erpSystem))
        {
            throw new ArgumentException("ERP system identifier is required.", nameof(erpSystem));
        }

        if (string.IsNullOrWhiteSpace(erpReferenceId))
        {
            throw new ArgumentException("ERP reference identifier is required.", nameof(erpReferenceId));
        }

        if (!string.Equals(_status, SelfBillingInvoiceStatus.APPROVED.ToString(), StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(_status, SelfBillingInvoiceStatus.RECONCILED.ToString(), StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidStateTransitionException(
                nameof(SelfBillingInvoice),
                _status,
                "EXPORTED",
                $"Invoice '{InvoiceNumber}' must be in '{SelfBillingInvoiceStatus.APPROVED}' status before ERP export, but is currently in '{_status}'.");
        }

        ErpSystem = erpSystem;
        ErpReferenceId = erpReferenceId;
        ErpSyncStatus = "EXPORTED";
        ErpSyncedAt = exportedAt;
        UpdatedAt = exportedAt;
        VersionIndex += 1;
    }

    /// <summary>
    /// Reconciles settlement against bank wire or ERP clearing statement. Requires APPROVED status.
    /// </summary>
    public void Reconcile(
        string reconciledBy,
        DateTimeOffset reconciledAt,
        string? reconciliationReference,
        string? reconciliationNotes,
        string? erpSystem = null)
    {
        if (string.IsNullOrWhiteSpace(reconciledBy))
        {
            throw new ArgumentException("Reconciler user identifier is required.", nameof(reconciledBy));
        }

        if (!string.Equals(_status, SelfBillingInvoiceStatus.APPROVED.ToString(), StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidStateTransitionException(
                nameof(SelfBillingInvoice),
                _status,
                SelfBillingInvoiceStatus.RECONCILED.ToString(),
                $"Invoice '{InvoiceNumber}' must be in '{SelfBillingInvoiceStatus.APPROVED}' status before settlement reconciliation, but is currently in '{_status}'.");
        }

        _status = SelfBillingInvoiceStatus.RECONCILED.ToString();
        ReconciledBy = reconciledBy;
        ReconciledAt = reconciledAt;
        ReconciliationReference = reconciliationReference;
        ReconciliationNotes = reconciliationNotes;
        if (!string.IsNullOrWhiteSpace(erpSystem))
        {
            ErpSystem = erpSystem;
        }
        UpdatedAt = reconciledAt;
        VersionIndex += 1;
    }

    /// <summary>
    /// Cancels this invoice. Cannot cancel an already reconciled invoice.
    /// </summary>
    public void Cancel(DateTimeOffset cancelledAt, string? reason = null)
    {
        if (string.Equals(_status, SelfBillingInvoiceStatus.RECONCILED.ToString(), StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidStateTransitionException(
                nameof(SelfBillingInvoice),
                _status,
                SelfBillingInvoiceStatus.CANCELLED.ToString(),
                $"Cannot cancel invoice '{InvoiceNumber}' because it has already been reconciled.");
        }

        _status = SelfBillingInvoiceStatus.CANCELLED.ToString();
        if (!string.IsNullOrWhiteSpace(reason))
        {
            ReasonForChange = reason;
        }
        UpdatedAt = cancelledAt;
        VersionIndex += 1;
    }
}
