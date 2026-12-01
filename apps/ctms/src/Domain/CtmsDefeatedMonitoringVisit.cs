using System;

using Cadence.Core.Domain;
using Cadence.Database.Temporal;

using NpgsqlTypes;

namespace Cadence.Apps.Ctms.Domain;

public sealed class CtmsDefeatedMonitoringVisit : AggregateRoot<string>
{
    public string VisitId { get; set; } = string.Empty;
    public DateTimeOffset? ActualDate { get; set; }
    public string? Findings { get; set; }
    public DateTimeOffset DeviceTimestamp { get; set; }
    public string OfflineSyncMarkers { get; set; } = "{}";
    public CtmsDefeatedMonitoringVisitStatus Status { get; private set; } = CtmsDefeatedMonitoringVisitStatus.Draft;

    public CtmsDefeatedMonitoringVisit() : base(Guid.NewGuid().ToString()) { }
    public CtmsDefeatedMonitoringVisit(string id, CtmsDefeatedMonitoringVisitStatus initialStatus = CtmsDefeatedMonitoringVisitStatus.Draft) : base(id)
    {
        Status = initialStatus;
    }
}
