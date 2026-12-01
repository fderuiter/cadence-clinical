using System;

using Cadence.Core.Domain;
using Cadence.Database.Temporal;

using NpgsqlTypes;

namespace Cadence.Apps.Ctms.Domain;

public enum CtmsMonitoringVisitStatus
{
    Scheduled,
    InProgress,
    Completed,
    Signed_Off,
    Cancelled
}
