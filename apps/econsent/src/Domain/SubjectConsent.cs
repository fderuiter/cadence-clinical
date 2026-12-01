using System;
using System.Security.Cryptography;
using System.Text;

namespace Cadence.Apps.Econsent.Domain;

public class SubjectConsent
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string SubjectPseudonym { get; set; } = string.Empty;
    public string StudyId { get; set; } = string.Empty;
    public string SiteId { get; set; } = string.Empty;
    public string TemplateId { get; set; } = string.Empty;
    public int VersionIndex { get; set; }
    public string ProtocolVersion { get; set; } = string.Empty;
    public string SourceContentIdentity { get; set; } = string.Empty;
    public string Status { get; set; } = "ACTIVE";
    public required DateTimeOffset ServerTimestamp { get; set; }
    public DateTimeOffset? DeviceTimestamp { get; set; }
    public string SignatureManifestJson { get; set; } = "{}";
    public required DateTimeOffset CreatedAt { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public string ReasonForChange { get; set; } = string.Empty;
}
