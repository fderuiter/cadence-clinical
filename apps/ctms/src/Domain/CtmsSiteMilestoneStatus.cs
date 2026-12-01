using System;

using Cadence.Core.Domain;
using Cadence.Database.Temporal;

using NpgsqlTypes;

namespace Cadence.Apps.Ctms.Domain;

public enum CtmsSiteMilestoneStatus
{
    Planned,
    Active,
    Achieved,
    Completed,
    Delayed,
    Cancelled
}
