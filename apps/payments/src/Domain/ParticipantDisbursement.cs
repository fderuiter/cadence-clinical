using System;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json;

namespace Cadence.Apps.Payments.Domain;

public class ParticipantDisbursement
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string WalletId { get; set; } = string.Empty;
    public string SubjectId { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public string DisbursementType { get; set; } = "VIRTUAL_CARD";
    public string ReferenceNumber { get; set; } = string.Empty;
    public string? IdempotencyKey { get; set; }

    private string _status = ParticipantDisbursementStatus.DISPATCHED.ToString();
    public string Status
    {
        get => _status;
        init
        {
            if (!PaymentStatusExtensions.IsValidDisbursementStatus(value))
            {
                throw new InvalidStateTransitionException(
                    nameof(ParticipantDisbursement),
                    _status,
                    value,
                    $"'{value}' is not a valid declared status for {nameof(ParticipantDisbursement)}.");
            }
            _status = value.ToUpperInvariant();
        }
    }

    public required DateTimeOffset CreatedAt { get; set; }
    public required string CreatedBy { get; set; }
    public int VersionIndex { get; set; } = 1;

    /// <summary>
    /// Progresses lifecycle from DISPATCHED to SETTLED upon network confirmation.
    /// Forbids duplicate settlement or settling from non-dispatched status.
    /// </summary>
    public void Settle(DateTimeOffset settledAt)
    {
        if (string.Equals(_status, ParticipantDisbursementStatus.SETTLED.ToString(), StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidStateTransitionException(
                nameof(ParticipantDisbursement),
                _status,
                ParticipantDisbursementStatus.SETTLED.ToString(),
                $"Disbursement '{Id}' (ref: {ReferenceNumber}) is already settled. Duplicate settlement is prohibited.");
        }

        if (!string.Equals(_status, ParticipantDisbursementStatus.DISPATCHED.ToString(), StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidStateTransitionException(
                nameof(ParticipantDisbursement),
                _status,
                ParticipantDisbursementStatus.SETTLED.ToString(),
                $"Disbursement '{Id}' (ref: {ReferenceNumber}) in status '{_status}' cannot be settled. Only dispatched disbursements can be settled.");
        }

        _status = ParticipantDisbursementStatus.SETTLED.ToString();
        VersionIndex += 1;
    }

    /// <summary>
    /// Marks disbursement as failed. Only permissible from DISPATCHED status.
    /// </summary>
    public void Fail(DateTimeOffset failedAt, string? reason = null)
    {
        if (!string.Equals(_status, ParticipantDisbursementStatus.DISPATCHED.ToString(), StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidStateTransitionException(
                nameof(ParticipantDisbursement),
                _status,
                ParticipantDisbursementStatus.FAILED.ToString(),
                $"Disbursement '{Id}' in status '{_status}' cannot be marked failed. Only dispatched disbursements can fail.");
        }

        _status = ParticipantDisbursementStatus.FAILED.ToString();
        VersionIndex += 1;
    }

    /// <summary>
    /// Cancels disbursement. Only permissible from DISPATCHED status.
    /// </summary>
    public void Cancel(DateTimeOffset cancelledAt, string? reason = null)
    {
        if (!string.Equals(_status, ParticipantDisbursementStatus.DISPATCHED.ToString(), StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidStateTransitionException(
                nameof(ParticipantDisbursement),
                _status,
                ParticipantDisbursementStatus.CANCELLED.ToString(),
                $"Disbursement '{Id}' in status '{_status}' cannot be cancelled. Only dispatched disbursements can be cancelled.");
        }

        _status = ParticipantDisbursementStatus.CANCELLED.ToString();
        VersionIndex += 1;
    }
}
