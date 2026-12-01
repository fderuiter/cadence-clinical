using System;

using Cadence.Core.Domain;
using Cadence.Database.Temporal;

using NpgsqlTypes;

namespace Cadence.Apps.Ctms.Domain;

public sealed class CtmsInvestigatorGrant : AggregateRoot<string>
{
    public string StudyId { get; set; } = string.Empty;
    public string SiteId { get; set; } = string.Empty;
    public double TotalBudget { get; set; }
    public string Currency { get; set; } = "USD";
    public CtmsInvestigatorGrantStatus Status { get; private set; } = CtmsInvestigatorGrantStatus.Draft;

    public CtmsInvestigatorGrant() : base(Guid.NewGuid().ToString()) { }
    public CtmsInvestigatorGrant(string id, CtmsInvestigatorGrantStatus initialStatus = CtmsInvestigatorGrantStatus.Draft) : base(id)
    {
        Status = initialStatus;
    }
}
