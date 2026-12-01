using System;

using Cadence.Core.Domain;
using Cadence.Database.Temporal;

using NpgsqlTypes;

namespace Cadence.Apps.Ctms.Domain;

public enum CtmsInvestigatorGrantStatus
{
    Draft,
    Active,
    Suspended,
    Closed
}
