using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Cadence.Core.Domain;

namespace Cadence.Apps.Etmf.Domain;

public sealed class TmfDocumentQcTransition
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string DocumentId { get; set; } = string.Empty;
    public int TransitionSequence { get; set; }
    public string FromStatus { get; set; } = string.Empty;
    public string ToStatus { get; set; } = string.Empty;
    public string ActorId { get; set; } = string.Empty;
    public string ActorRole { get; set; } = string.Empty;
    public string ReasonForChange { get; set; } = string.Empty;
    public required DateTimeOffset Timestamp { get; set; }
}
