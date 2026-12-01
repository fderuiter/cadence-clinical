using System;

using Cadence.Core.Domain;

namespace Cadence.Apps.Safety.Domain;

/// <summary>
/// A periodic safety report (DSUR). It is <see cref="IGxPAuditable"/>, so each compile, update and approval writes an
/// audit entry carrying the record's own <see cref="VersionIndex"/> (#5573).
/// </summary>
public class PeriodicSafetyReportRecord : IGxPAuditable
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string ReportType { get; set; } = "DSUR";
    public string StudyId { get; set; } = string.Empty;
    public string CompoundName { get; set; } = string.Empty;
    public DateTimeOffset PeriodStart { get; set; }
    public DateTimeOffset PeriodEnd { get; set; }
    public string Status { get; set; } = "DRAFT";

    /// <summary>Patient-years of exposure in the reporting period, unrounded (formerly the rounded TotalSubjectExposure).</summary>
    public double TotalPatientYearsExposure { get; set; }

    /// <summary>The serious adverse events among the cases compiled.</summary>
    public int TotalSaes { get; set; }
    public string ReportPayloadJson { get; set; } = "{}";
    public string? ApprovedByUserId { get; set; }
    public DateTimeOffset? ApprovedAt { get; set; }
    public string? EsignatureManifestId { get; set; }
    public required DateTimeOffset CreatedAt { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public string ReasonForChange { get; set; } = string.Empty;
    public int VersionIndex { get; set; } = 1;

    DateTime IGxPAuditable.CreatedAt => CreatedAt.UtcDateTime;

    long IGxPAuditable.VersionIndex => VersionIndex;
}
