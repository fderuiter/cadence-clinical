using System;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json;

namespace Cadence.Apps.Payments.Domain;

public class ParticipantExpenseClaim
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string WalletId { get; set; } = string.Empty;
    public string SubjectId { get; set; } = string.Empty;
    public string StudyId { get; set; } = string.Empty;
    public string SiteId { get; set; } = string.Empty;
    public string ExpenseDate { get; set; } = string.Empty;
    public string Category { get; set; } = "TRANSIT";
    public string MerchantName { get; set; } = string.Empty;
    public decimal GrossAmount { get; set; }
    public decimal TaxDeduction { get; set; }
    public decimal NetAmount { get; set; }

    private string _status = ParticipantExpenseClaimStatus.PENDING_REVIEW.ToString();
    public string Status
    {
        get => _status;
        init
        {
            if (!PaymentStatusExtensions.IsValidExpenseClaimStatus(value))
            {
                throw new InvalidStateTransitionException(
                    nameof(ParticipantExpenseClaim),
                    _status,
                    value,
                    $"'{value}' is not a valid declared status for {nameof(ParticipantExpenseClaim)}.");
            }
            _status = value.ToUpperInvariant();
        }
    }

    public string? ReceiptImageName { get; set; }
    public string? ReceiptOcrDataJson { get; set; }
    public string? IdempotencyKey { get; set; }
    public string? ReviewedBy { get; set; }
    public DateTimeOffset? ReviewedAt { get; set; }
    public string? ReviewNotes { get; set; }
    public string? DisbursementReference { get; set; }
    public required DateTimeOffset CreatedAt { get; set; }
    public required string CreatedBy { get; set; }
    public required DateTimeOffset UpdatedAt { get; set; }
    public string? ReasonForChange { get; set; }
    public int VersionIndex { get; set; } = 1;

    private bool _walletCredited;
    /// <summary>
    /// Indicates whether a wallet credit operation has already been applied for this claim.
    /// </summary>
    [NotMapped]
    public bool IsWalletCredited => _walletCredited || (!string.IsNullOrEmpty(DisbursementReference) && string.Equals(_status, ParticipantExpenseClaimStatus.APPROVED.ToString(), StringComparison.OrdinalIgnoreCase));

    public const decimal ServerMealPerDiemCap = 75.00m;
    public const decimal MealExcessTaxRate = 0.15m;

    public static decimal ComputeMealTaxDeduction(decimal grossAmount, bool isMeal) =>
        isMeal && grossAmount > ServerMealPerDiemCap
            ? Math.Round((grossAmount - ServerMealPerDiemCap) * MealExcessTaxRate, 2)
            : 0m;

    public bool IsMealExpenseClaim()
    {
        if (string.Equals(Category, "MEAL", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (string.IsNullOrWhiteSpace(ReceiptOcrDataJson))
        {
            return false;
        }

        try
        {
            using var doc = JsonDocument.Parse(ReceiptOcrDataJson);
            if (doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("is_meal_allowance", out var prop)
                && prop.ValueKind is JsonValueKind.True or JsonValueKind.False)
            {
                return prop.GetBoolean();
            }
        }
        catch (JsonException)
        {
            // Legacy unstructured OCR metadata does not flag meal allowance.
        }

        return false;
    }

    /// <summary>
    /// Approves this expense claim, authorizing reimbursement.
    /// Rejects self-approvals, out-of-bounds adjustments, multiple approvals, or reviews from non-pending states.
    /// </summary>
    public void Approve(string reviewerId, DateTimeOffset reviewedAt, string? reviewNotes = null, decimal? adjustedGrossAmount = null)
    {
        if (string.IsNullOrWhiteSpace(reviewerId))
        {
            throw new ArgumentException("Reviewer user identifier is required.", nameof(reviewerId));
        }

        if (!string.Equals(_status, ParticipantExpenseClaimStatus.PENDING_REVIEW.ToString(), StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidStateTransitionException(
                nameof(ParticipantExpenseClaim),
                _status,
                ParticipantExpenseClaimStatus.APPROVED.ToString(),
                $"Expense claim '{Id}' cannot be approved because it is in status '{_status}', but '{ParticipantExpenseClaimStatus.PENDING_REVIEW}' is required.");
        }

        if (!string.IsNullOrWhiteSpace(CreatedBy) && string.Equals(CreatedBy, reviewerId, StringComparison.Ordinal))
        {
            throw new PaymentDomainException("The user who submitted this expense claim cannot also approve it.");
        }

        if (adjustedGrossAmount.HasValue)
        {
            decimal adjusted = Math.Round(adjustedGrossAmount.Value, 2);
            if (adjusted < 0.01m || adjusted > GrossAmount)
            {
                throw new PaymentDomainException(
                    $"Adjusted amount (${adjusted:F2}) must be between $0.01 and the claimed gross amount (${GrossAmount:F2}).");
            }

            GrossAmount = adjusted;
        }

        if (IsMealExpenseClaim())
        {
            TaxDeduction = ComputeMealTaxDeduction(GrossAmount, isMeal: true);
        }
        else
        {
            TaxDeduction = Math.Clamp(TaxDeduction, 0m, GrossAmount);
        }

        NetAmount = Math.Round(GrossAmount - TaxDeduction, 2);

        _status = ParticipantExpenseClaimStatus.APPROVED.ToString();
        ReviewedBy = reviewerId;
        ReviewedAt = reviewedAt;
        ReviewNotes = reviewNotes;
        UpdatedAt = reviewedAt;
        VersionIndex += 1;
    }

    /// <summary>
    /// Rejects this expense claim. Permits review action only from PENDING_REVIEW.
    /// </summary>
    public void Reject(string reviewerId, DateTimeOffset reviewedAt, string? reviewNotes = null)
    {
        if (string.IsNullOrWhiteSpace(reviewerId))
        {
            throw new ArgumentException("Reviewer user identifier is required.", nameof(reviewerId));
        }

        if (!string.Equals(_status, ParticipantExpenseClaimStatus.PENDING_REVIEW.ToString(), StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidStateTransitionException(
                nameof(ParticipantExpenseClaim),
                _status,
                ParticipantExpenseClaimStatus.REJECTED.ToString(),
                $"Expense claim '{Id}' cannot be rejected because it is in status '{_status}', but '{ParticipantExpenseClaimStatus.PENDING_REVIEW}' is required.");
        }

        _status = ParticipantExpenseClaimStatus.REJECTED.ToString();
        ReviewedBy = reviewerId;
        ReviewedAt = reviewedAt;
        ReviewNotes = reviewNotes;
        UpdatedAt = reviewedAt;
        VersionIndex += 1;
    }

    /// <summary>
    /// Records that the participant wallet was credited for this approved claim.
    /// Forbids multiple wallet credit operations.
    /// </summary>
    public void RecordWalletCredit()
    {
        if (!string.Equals(_status, ParticipantExpenseClaimStatus.APPROVED.ToString(), StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidStateTransitionException(
                nameof(ParticipantExpenseClaim),
                _status,
                "CREDITED",
                $"Expense claim '{Id}' must be approved before crediting wallet, but is currently in '{_status}'.");
        }

        if (_walletCredited)
        {
            throw new InvalidStateTransitionException(
                nameof(ParticipantExpenseClaim),
                _status,
                "CREDITED",
                $"Wallet credit has already been processed for expense claim '{Id}'. Duplicate wallet credits are prohibited.");
        }

        _walletCredited = true;
    }

    /// <summary>
    /// Records a disbursement dispatch reference for this approved claim.
    /// Forbids duplicate disbursement assignment.
    /// </summary>
    public void RecordDisbursement(string disbursementReference)
    {
        if (string.IsNullOrWhiteSpace(disbursementReference))
        {
            throw new ArgumentException("Disbursement reference cannot be empty.", nameof(disbursementReference));
        }

        if (!string.Equals(_status, ParticipantExpenseClaimStatus.APPROVED.ToString(), StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidStateTransitionException(
                nameof(ParticipantExpenseClaim),
                _status,
                "DISBURSED",
                $"Expense claim '{Id}' must be approved before disbursement, but is currently in '{_status}'.");
        }

        if (!string.IsNullOrEmpty(DisbursementReference))
        {
            throw new InvalidStateTransitionException(
                nameof(ParticipantExpenseClaim),
                _status,
                "DISBURSED",
                $"Expense claim '{Id}' already has a disbursement reference '{DisbursementReference}'. Duplicate disbursement is prohibited.");
        }

        DisbursementReference = disbursementReference;
    }
}
