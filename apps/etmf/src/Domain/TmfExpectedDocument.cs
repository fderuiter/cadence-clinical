using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Cadence.Core.Domain;

namespace Cadence.Apps.Etmf.Domain;

public sealed class TmfExpectedDocument : AggregateRoot<string>
{
    public string StudyId { get; set; } = string.Empty;
    public string? SiteId { get; set; }
    public string Milestone { get; set; } = string.Empty;
    public string ArtifactType { get; set; } = string.Empty;
    public int? Zone { get; set; }
    public string? Section { get; set; }
    public string? MetadataJson { get; set; }

    public TmfExpectedDocument() : base(Guid.NewGuid().ToString()) { }
    public TmfExpectedDocument(string id) : base(id) { }
}
