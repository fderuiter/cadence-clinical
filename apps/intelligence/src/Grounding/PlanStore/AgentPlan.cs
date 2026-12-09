using System;

using Cadence.Core.Domain;
using Cadence.Kernel;
using Cadence.Modules.Intelligence.Domain;

namespace Cadence.Modules.Intelligence.Grounding.PlanStore;

/// <summary>
/// The stored bytes of an agent's plan (ADR-2633 §4.7, ADR-2489): exactly the canonical JSON the run wrote, kept in the
/// module's schema under the id of the kernel artifact version that names it. The kernel records only the artifact's
/// hash, size, media type and storage reference; this row is where the bytes live, so a reviewer can read the plan an
/// approval signs. Written once by <see cref="StoreAgentPlan"/> through the kernel command pipeline and never changed.
/// </summary>
public sealed class AgentPlan : AggregateRoot<Guid>
{
    /// <summary>The largest plan stored, in bytes.</summary>
    public const int MaxBytes = 1024 * 1024;

    private AgentPlan()
    {
    }

    private AgentPlan(
        TenantId tenantId, ArtifactVersionId version, StudyId study, Guid runId, byte[] content, string contentHash, string mediaType, DateTimeOffset storedAt)
        : base(version.Value)
    {
        TenantId = tenantId;
        StudyId = study;
        RunId = runId;
        Content = content;
        SizeBytes = content.LongLength;
        ContentHash = contentHash;
        MediaType = mediaType;
        StoredAt = AgentRun.ToStoredPrecision(storedAt);
    }

    /// <summary>The tenant the plan belongs to.</summary>
    public TenantId TenantId { get; private set; }

    /// <summary>The study the plan's proposal belongs to.</summary>
    public StudyId StudyId { get; private set; }

    /// <summary>The agent run that wrote the plan.</summary>
    public Guid RunId { get; private set; }

    /// <summary>The plan's bytes, exactly as hashed.</summary>
    public byte[] Content { get; private set; } = [];

    /// <summary>The number of bytes in <see cref="Content"/>.</summary>
    public long SizeBytes { get; private set; }

    /// <summary>The kernel content hash (<c>sha256:</c>) of <see cref="Content"/> when it was stored.</summary>
    public string ContentHash { get; private set; } = string.Empty;

    /// <summary>The plan's media type.</summary>
    public string MediaType { get; private set; } = string.Empty;

    /// <summary>When the plan was stored, from the command's recorded time.</summary>
    public DateTimeOffset StoredAt { get; private set; }

    /// <summary>The kernel artifact version that names this plan.</summary>
    public ArtifactVersionId ArtifactVersionId => ArtifactVersionId.FromGuid(Id);

    /// <summary>The storage reference the kernel artifact version records for a plan stored here.</summary>
    /// <param name="version">The artifact version.</param>
    public static string StorageRefFor(ArtifactVersionId version) => $"intelligence-plan:{version.Value:D}";

    /// <summary>Stores <paramref name="content"/>, which the caller has checked against <paramref name="contentHash"/>.</summary>
    public static AgentPlan Store(
        TenantId tenantId, ArtifactVersionId version, StudyId study, Guid runId, byte[] content, string contentHash, string mediaType, DateTimeOffset storedAt)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentException.ThrowIfNullOrWhiteSpace(contentHash);
        ArgumentException.ThrowIfNullOrWhiteSpace(mediaType);
        return new AgentPlan(tenantId, version, study, runId, [.. content], contentHash, mediaType, storedAt);
    }

    /// <summary>True when the stored bytes still hash to <see cref="ContentHash"/>.</summary>
    public bool HashVerifies() =>
        string.Equals(Cadence.Kernel.Trust.ContentHash.OfBytes(Content), ContentHash, StringComparison.Ordinal);
}
