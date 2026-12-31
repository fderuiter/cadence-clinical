using System;

namespace Cadence.Products.Atlas.Monitoring;

/// <summary>
/// Thrown when an attempt is made to overwrite a monitoring visit whose report has already been filed
/// (<c>409 Conflict</c>, <c>ATLAS.MONITORING_REPORT_ALREADY_FILED</c>).
/// </summary>
public sealed class AtlasMonitoringReportAlreadyFiledException(string message) : InvalidOperationException(message);

/// <summary>
/// Thrown when a monitoring report request specifies an <c>ExpectedVersionIndex</c> that does not match
/// the persisted visit version (<c>409 Conflict</c>, <c>ATLAS.MONITORING_VISIT_VERSION_CONFLICT</c>).
/// </summary>
public sealed class AtlasMonitoringVisitVersionConflictException(string message) : InvalidOperationException(message);
