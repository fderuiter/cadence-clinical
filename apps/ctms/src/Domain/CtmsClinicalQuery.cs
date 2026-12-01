using System;

using Cadence.Core.Domain;
using Cadence.Database.Temporal;

using NpgsqlTypes;

namespace Cadence.Apps.Ctms.Domain;

public sealed class CtmsClinicalQuery : AggregateRoot<string>
{
    public string StudyId { get; set; } = string.Empty;
    public string SiteId { get; set; } = string.Empty;
    public string? VisitId { get; set; }
    public CtmsClinicalQueryStatus Status { get; private set; } = CtmsClinicalQueryStatus.Open;
    public string? Explanation { get; set; }

    public CtmsClinicalQuery() : base(Guid.NewGuid().ToString()) { }
    public CtmsClinicalQuery(string id, CtmsClinicalQueryStatus initialStatus = CtmsClinicalQueryStatus.Open) : base(id)
    {
        Status = initialStatus;
    }
}
