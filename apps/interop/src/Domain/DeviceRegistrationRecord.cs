using System;

namespace Cadence.Apps.Interop.Domain;

public class DeviceRegistrationRecord
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string StudyId { get; set; } = string.Empty;
    public string? SiteId { get; set; }
    public string SubjectId { get; set; } = string.Empty;
    public string DeviceType { get; set; } = string.Empty;
    public string Vendor { get; set; } = string.Empty;
    public string ModelName { get; set; } = string.Empty;
    public string UdiDi { get; set; } = string.Empty;
    public string? UdiPiSerial { get; set; }
    public string? UdiPiLot { get; set; }
    public string? MacAddressMasked { get; set; }
    /// <summary>Keyed HMAC-SHA256 of the device token (computed by DeviceTokenHasher); the raw token is never stored (#4770).</summary>
    public string DeviceTokenHash { get; set; } = string.Empty;
    public string? FirmwareVersion { get; set; }
    public string CalibrationStatus { get; set; } = "CALIBRATED";
    public DateTimeOffset? CalibrationDate { get; set; }
    public bool IsActive { get; set; } = true;
    public required DateTimeOffset CreatedAt { get; set; }
    public required string CreatedBy { get; set; }
    public string ReasonForChange { get; set; } = "Initial device registration";
    public int VersionIndex { get; set; } = 1;
}
