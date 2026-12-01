using System;

namespace Cadence.Apps.Interop.Domain;

public class SensorSafetyAlertRecord
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string AlertId { get; set; } = string.Empty;
    public string StudyId { get; set; } = string.Empty;
    public string? SiteId { get; set; }
    public string SubjectId { get; set; } = string.Empty;
    public string DeviceType { get; set; } = string.Empty;
    /// <summary>Keyed HMAC-SHA256 of the device token (computed by DeviceTokenHasher); the raw token is never stored (#4770).</summary>
    public string DeviceTokenHash { get; set; } = string.Empty;
    public string AlertType { get; set; } = string.Empty;
    public string Severity { get; set; } = string.Empty;
    public string ParameterName { get; set; } = string.Empty;
    public double ObservedValue { get; set; }
    public double ThresholdValue { get; set; }
    public string Unit { get; set; } = string.Empty;
    public DateTimeOffset TriggeredAt { get; set; }
    public bool IsAcknowledged { get; set; }
    public string? AcknowledgedBy { get; set; }
    public DateTimeOffset? AcknowledgedAt { get; set; }
    public string? AcknowledgmentNotes { get; set; }
    public string? AuditSignature { get; set; }
    public required DateTimeOffset CreatedAt { get; set; }
}
