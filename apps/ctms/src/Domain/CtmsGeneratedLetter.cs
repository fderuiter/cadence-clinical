using System;

using Cadence.Core.Domain;
using Cadence.Database.Temporal;

using NpgsqlTypes;

namespace Cadence.Apps.Ctms.Domain;

public sealed class CtmsGeneratedLetter : AggregateRoot<string>
{
    public string StudyId { get; set; } = string.Empty;
    public string SiteId { get; set; } = string.Empty;
    public string VisitId { get; set; } = string.Empty;
    public string LetterType { get; set; } = string.Empty;
    public string RenderedContent { get; set; } = string.Empty;
    public string? PdfObjectKey { get; set; }
    public string? PdfSha256Hash { get; set; }
    public CtmsGeneratedLetterStatus Status { get; private set; } = CtmsGeneratedLetterStatus.Draft;
    public bool IsSigned { get; set; }
    public string? SignatureManifestation { get; set; }
    public string? EtmfDocumentId { get; set; }
    public DateTimeOffset? DispatchedAt { get; set; }
    public string? RecipientEmail { get; set; }

    public CtmsGeneratedLetter() : base(Guid.NewGuid().ToString()) { }
    public CtmsGeneratedLetter(string id, CtmsGeneratedLetterStatus initialStatus = CtmsGeneratedLetterStatus.Draft) : base(id)
    {
        Status = initialStatus;
    }
}
