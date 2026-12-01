using System;

namespace Cadence.Apps.Interop.Domain;

public class SensorDailySummaryRecord
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string StudyId { get; set; } = string.Empty;
    public string? SiteId { get; set; }
    public string SubjectId { get; set; } = string.Empty;
    public DateTimeOffset SummaryDate { get; set; }
    public string DeviceType { get; set; } = string.Empty;
    /// <summary>Keyed HMAC-SHA256 of the device token (computed by DeviceTokenHasher); the raw token is never stored (#4770).</summary>
    public string DeviceTokenHash { get; set; } = string.Empty;
    public int ReadingsCount { get; set; }
    public double ActiveWearHours { get; set; }
    public double? TirPercentage { get; set; }
    public double? TbrLevel1Percentage { get; set; }
    public double? TbrLevel2Percentage { get; set; }
    public double? TarLevel1Percentage { get; set; }
    public double? TarLevel2Percentage { get; set; }
    public double? MeanGlucoseMgDl { get; set; }
    public double? GlucoseSd { get; set; }
    public double? GlucoseCvPercent { get; set; }
    public double? GlucoseManagementIndicator { get; set; }
    public int? TotalSteps { get; set; }
    public double? MeanCadenceSpm { get; set; }
    public double? PeakCadenceSpm { get; set; }
    public double? ActiveMinutes { get; set; }
    public double? SedentaryMinutes { get; set; }
    public double? SleepDurationMinutes { get; set; }
    public double? SleepEfficiencyPercent { get; set; }
    public double? RestingHeartRateBpm { get; set; }
    public double? BestFev1Liters { get; set; }
    public double? BestFvcLiters { get; set; }
    public double? Fev1FvcRatio { get; set; }
    public double? Fev1PercentPredicted { get; set; }
    public double? PeakExpiratoryFlowLMin { get; set; }
    public double? MeanSystolicMmhg { get; set; }
    public double? MeanDiastolicMmhg { get; set; }
    public double? MeanArterialPressureMmhg { get; set; }
    public string SummaryManifestJson { get; set; } = "{}";
    public string? LakehouseRecordId { get; set; }
    public string Sha256Hash { get; set; } = string.Empty;
    public required DateTimeOffset CreatedAt { get; set; }
}
