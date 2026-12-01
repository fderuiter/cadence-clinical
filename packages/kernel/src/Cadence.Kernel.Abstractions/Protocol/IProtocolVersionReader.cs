using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Protocol.Design;
using Cadence.Kernel.References;

namespace Cadence.Kernel.Protocol;

/// <summary>
/// Read-only access to a study's protocol versions (spec §6.2) for hosts that show them, such as the Canvas. Reads
/// run under the tenant's Row-Level Security, so another tenant's version is never returned. The reader does not
/// authorize the actor: the host checks the read with <c>CanI</c> first. Content is not returned, only its Schedule of
/// Activities rendering (ADR-2475).
/// </summary>
public interface IProtocolVersionReader
{
    private static readonly IReadOnlyDictionary<string, NodeRef> EmptyNodeRefs =
        new ReadOnlyDictionary<string, NodeRef>(new Dictionary<string, NodeRef>(StringComparer.Ordinal));

    /// <summary>The study's protocol versions, newest (highest number) first; empty when the study has none.</summary>
    Task<IReadOnlyList<ProtocolVersionSummary>> ListForStudyAsync(TenantId tenant, StudyId study, CancellationToken cancellationToken);

    /// <summary>One protocol version, or null when the tenant has no such version.</summary>
    Task<ProtocolVersionSummary?> GetAsync(TenantId tenant, ProtocolVersionId version, CancellationToken cancellationToken);

    /// <summary>
    /// The Schedule of Activities compiled from one version's design (ADR-2475), or null when the tenant has no such
    /// version or its content is not a typed protocol design (ADR-2472).
    /// </summary>
    Task<SoaMatrix?> GetScheduleOfActivitiesAsync(TenantId tenant, ProtocolVersionId version, CancellationToken cancellationToken);

    /// <summary>
    /// The typed <see cref="ProtocolDesign"/> stored on one version, or null when the tenant has no such version or its
    /// content is not a typed protocol design.
    /// </summary>
    Task<ProtocolDesign?> GetDesignAsync(TenantId tenant, ProtocolVersionId version, CancellationToken cancellationToken) =>
        Task.FromResult<ProtocolDesign?>(null);

    /// <summary>
    /// Every typed <see cref="ProtocolDesign"/> stored across <paramref name="study"/>'s protocol versions in
    /// <paramref name="tenant"/>, keyed by <see cref="ProtocolVersionId"/> (newest version first). Versions whose content
    /// is not a typed protocol design are omitted.
    /// </summary>
    async Task<IReadOnlyDictionary<ProtocolVersionId, ProtocolDesign>> GetDesignsForStudyAsync(
        TenantId tenant,
        StudyId study,
        CancellationToken cancellationToken)
    {
        var summaries = await ListForStudyAsync(tenant, study, cancellationToken).ConfigureAwait(false);
        if (summaries.Count == 0)
        {
            return new Dictionary<ProtocolVersionId, ProtocolDesign>();
        }

        var designs = new Dictionary<ProtocolVersionId, ProtocolDesign>(summaries.Count);
        foreach (var summary in summaries)
        {
            if (await GetDesignAsync(tenant, summary.Id, cancellationToken).ConfigureAwait(false) is { } design)
            {
                designs[summary.Id] = design;
            }
        }

        return designs;
    }

    /// <summary>
    /// The raw serialized content stored on one version, or null when the tenant has no such version.
    /// </summary>
    Task<string?> GetContentAsync(TenantId tenant, ProtocolVersionId version, CancellationToken cancellationToken) =>
        Task.FromResult<string?>(null);

    /// <summary>
    /// The full <see cref="ProtocolAmendment"/> metadata stored on one forked version, or null when none is set.
    /// </summary>
    Task<ProtocolAmendment?> GetAmendmentAsync(TenantId tenant, ProtocolVersionId version, CancellationToken cancellationToken) =>
        Task.FromResult<ProtocolAmendment?>(null);

    /// <summary>
    /// Immutable <c>form_version_snapshot</c> NodeRefs bound to <paramref name="version"/> on approval (ADR-2809),
    /// keyed by <c>FormId</c> (<see cref="CollectionSpec.Id"/>); empty when no snapshots exist for the version.
    /// </summary>
    Task<IReadOnlyDictionary<string, NodeRef>> GetFormVersionSnapshotsAsync(
        TenantId tenant,
        ProtocolVersionId version,
        CancellationToken cancellationToken) =>
        Task.FromResult(EmptyNodeRefs);

    /// <summary>
    /// Governed <c>protocol_element</c> NodeRefs (ADR-2474, ADR-2481) keyed by design element id for
    /// <paramref name="version"/> when approved, or for its nearest approved ancestor when
    /// <paramref name="includeApprovedAncestorWhenUnapproved"/> is true; empty when no approved governing lineage exists.
    /// </summary>
    Task<IReadOnlyDictionary<string, NodeRef>> GetGovernedProtocolElementsAsync(
        TenantId tenant,
        ProtocolVersionId version,
        bool includeApprovedAncestorWhenUnapproved,
        CancellationToken cancellationToken) =>
        Task.FromResult(EmptyNodeRefs);

    /// <summary>
    /// Reads the compiled Schedule of Activities matrix alongside governed <c>protocol_element</c> lineage nodes and
    /// <c>form_version_snapshot</c> references for <paramref name="version"/> without redundant content transfers.
    /// </summary>
    async Task<ProtocolScheduleOfActivitiesBundle> ReadScheduleOfActivitiesBundleAsync(
        TenantId tenant,
        ProtocolVersionSummary version,
        bool includeApprovedAncestorWhenUnapproved,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(version);
        var matrix = await GetScheduleOfActivitiesAsync(tenant, version.Id, cancellationToken).ConfigureAwait(false);
        if (matrix is null)
        {
            return new ProtocolScheduleOfActivitiesBundle(null, EmptyNodeRefs, EmptyNodeRefs);
        }

        var governed = await GetGovernedProtocolElementsAsync(
            tenant,
            version.Id,
            includeApprovedAncestorWhenUnapproved,
            cancellationToken).ConfigureAwait(false);
        var snapshots = await GetFormVersionSnapshotsAsync(tenant, version.Id, cancellationToken).ConfigureAwait(false);
        return new ProtocolScheduleOfActivitiesBundle(matrix, governed, snapshots);
    }
}

/// <summary>
/// Bundled Schedule of Activities matrix, governed <c>protocol_element</c> lineage nodes, and published
/// <c>form_version_snapshot</c> nodes read for one protocol version.
/// </summary>
/// <param name="Matrix">Compiled Schedule of Activities matrix, or null when content is not a typed protocol design.</param>
/// <param name="GovernedElements">Governed <c>protocol_element</c> NodeRefs keyed by design element identifier.</param>
/// <param name="FormSnapshots">Published <c>form_version_snapshot</c> NodeRefs keyed by form identifier.</param>
public sealed record ProtocolScheduleOfActivitiesBundle(
    SoaMatrix? Matrix,
    IReadOnlyDictionary<string, NodeRef> GovernedElements,
    IReadOnlyDictionary<string, NodeRef> FormSnapshots);

/// <summary>A protocol version without its content.</summary>
/// <param name="Id">The version.</param>
/// <param name="StudyId">The study it belongs to.</param>
/// <param name="Number">Its number in the study, from 1.</param>
/// <param name="ParentVersionId">The version it was forked from, or null for the first.</param>
/// <param name="Status">Its lifecycle status.</param>
/// <param name="ContentHash">The content hash, set once the version is submitted for review.</param>
/// <param name="AmendmentIntent">What the amendment sets out to change, or null for the first version.</param>
/// <param name="ApprovalAttestationId">The attestation that approved it, once approved.</param>
/// <param name="WithdrawalReason">Why it was withdrawn, once withdrawn.</param>
public sealed record ProtocolVersionSummary(
    ProtocolVersionId Id,
    StudyId StudyId,
    int Number,
    ProtocolVersionId? ParentVersionId,
    ProtocolVersionStatus Status,
    string? ContentHash,
    string? AmendmentIntent,
    AttestationId? ApprovalAttestationId,
    string? WithdrawalReason);
