using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Cadence.Core.Domain;

namespace Cadence.Apps.Etmf.Domain;

public sealed class TmfDocumentExpirationAlertState : AggregateRoot<string>
{
    public string DocumentId { get; set; } = string.Empty;
    public string WarningWindow { get; set; } = string.Empty;
    public required DateTimeOffset AlertedAt { get; set; }
    public bool Dispatched { get; set; }
    public string? NotificationId { get; set; }
    public int Attempts { get; set; }
    public string? LastError { get; set; }

    public TmfDocumentExpirationAlertState() : base(Guid.NewGuid().ToString()) { }
    public TmfDocumentExpirationAlertState(string id) : base(id) { }
}
