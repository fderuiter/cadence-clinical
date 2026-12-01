using System;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json;

namespace Cadence.Apps.Payments.Domain;

public class ParticipantWallet
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string SubjectId { get; set; } = string.Empty;
    public string StudyId { get; set; } = string.Empty;
    public string SiteId { get; set; } = string.Empty;
    public decimal CurrentBalance { get; set; }
    public decimal LifetimeStipends { get; set; }
    public decimal LifetimeReimbursements { get; set; }
    public decimal LifetimeDisbursements { get; set; }
    public string Currency { get; set; } = "USD";
    public string Status { get; set; } = "ACTIVE";
    public decimal TaxableYtd { get; set; }
    public bool Is1099ThresholdExceeded { get; set; }
    public string W9Status { get; set; } = "NOT_REQUIRED";
    public DateTimeOffset? W9SubmittedAt { get; set; }
    public DateTimeOffset? W9VerifiedAt { get; set; }
    public string? TaxIdLastFour { get; set; }
    public string CardType { get; set; } = "RELOADABLE_DEBIT";
    public string CardStatus { get; set; } = "ACTIVE";
    /// <summary>
    /// The card processor's opaque reference for the participant's virtual card (never the card number or a raw
    /// card token). Encrypted at rest (#4770).
    /// </summary>
    public string? VirtualCardProcessorReference { get; set; }
    public string? VirtualCardMask { get; set; }
    public string? VirtualCardExpiry { get; set; }
    public decimal? AntiCoercionCap { get; set; }
    public decimal? AutoDisbursementThreshold { get; set; }
    /// <summary>
    /// The payment processor's opaque reference for the participant's bank account. Routing and account numbers
    /// are held by the processor and are not stored here; only their masks are (#4770). Encrypted at rest.
    /// </summary>
    public string? AchProcessorReference { get; set; }
    /// <summary>Masked routing number for display (last four digits only, for example <c>*****6789</c>).</summary>
    public string? AchRoutingMask { get; set; }
    public string? AchAccountMask { get; set; }
    public string? AchAccountHolder { get; set; }
    public required DateTimeOffset CreatedAt { get; set; }
    public required string CreatedBy { get; set; }
    public required DateTimeOffset UpdatedAt { get; set; }
    public string? ReasonForChange { get; set; }
    public int VersionIndex { get; set; } = 1;
}
