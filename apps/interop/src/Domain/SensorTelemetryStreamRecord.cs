using System;

namespace Cadence.Apps.Interop.Domain;

public class SensorTelemetryStreamRecord
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string StudyId { get; set; } = string.Empty;
    public string? SiteId { get; set; }
    public string SubjectId { get; set; } = string.Empty;
    /// <summary>Keyed HMAC-SHA256 of the device token (computed by DeviceTokenHasher); the raw token is never stored (#4770).</summary>
    public string DeviceTokenHash { get; set; } = string.Empty;
    public string DeviceType { get; set; } = string.Empty;
    public string BatchId { get; set; } = string.Empty;
    public required DateTimeOffset ReceivedAt { get; set; }
    public double ClockDriftOffsetMs { get; set; }
    public int ReadingCount { get; set; }
    public DateTimeOffset StartTimestamp { get; set; }
    public DateTimeOffset EndTimestamp { get; set; }
    public string OmhPayloadJson { get; set; } = "[]";
    public string FhirObservationsJson { get; set; } = "[]";
    public string RawDataHash { get; set; } = string.Empty;
    public string FeedLakehouseRecordIdsJson { get; set; } = "[]";
    public required DateTimeOffset CreatedAt { get; set; }
}
