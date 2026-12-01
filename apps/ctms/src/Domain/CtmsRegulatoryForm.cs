using System;

using Cadence.Core.Domain;
using Cadence.Database.Temporal;

using NpgsqlTypes;

namespace Cadence.Apps.Ctms.Domain;

public sealed class CtmsRegulatoryForm : AggregateRoot<string>
{
    public string StudyId { get; set; } = string.Empty;
    public string? SiteId { get; set; }
    public string FormType { get; set; } = string.Empty;
    public string RenderedContent { get; set; } = string.Empty;
    public CtmsRegulatoryFormStatus ApprovalStatus { get; private set; } = CtmsRegulatoryFormStatus.Draft;
    public string? SignatureManifestation { get; set; }
    public string? Signer { get; set; }
    public DateTimeOffset? SigningTimestamp { get; set; }

    public CtmsRegulatoryForm() : base(Guid.NewGuid().ToString()) { }
    public CtmsRegulatoryForm(string id, CtmsRegulatoryFormStatus initialStatus = CtmsRegulatoryFormStatus.Draft) : base(id)
    {
        ApprovalStatus = initialStatus;
    }
}
