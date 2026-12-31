using System;

namespace Cadence.Kernel.Persistence.Evidence;

/// <summary>
/// Durable, insert-only detached export signature sidecar row in <c>kernel.export_signature_sidecars</c>
/// (<c>CORE-NFR-710</c>, <c>PLAT-NFR-702</c>). Protected by forced PostgreSQL tenant RLS and insert-only triggers.
/// </summary>
internal sealed class ExportSignatureSidecarRecord
{
    public Guid Id { get; init; }
    public TenantId TenantId { get; init; }
    public StudyId StudyId { get; init; }
    public ArtifactVersionId ArtifactVersionId { get; init; }
    public string PayloadSha256 { get; init; } = string.Empty;
    public string ContentType { get; init; } = string.Empty;
    public string SubjectRef { get; init; } = string.Empty;
    public DateTimeOffset GeneratedAtUtc { get; init; }
    public DateTimeOffset ValidAtUtc { get; init; }
    public DateTimeOffset KnownAtUtc { get; init; }
    public string Disclosure { get; init; } = string.Empty;
    public bool HiddenMoreExist { get; init; }
    public string KeyId { get; init; } = string.Empty;
    public string Algorithm { get; init; } = string.Empty;
    public string EnvelopeVersion { get; init; } = string.Empty;
    public string SignatureBase64 { get; init; } = string.Empty;
    public DateTimeOffset CreatedAtUtc { get; init; }
}
