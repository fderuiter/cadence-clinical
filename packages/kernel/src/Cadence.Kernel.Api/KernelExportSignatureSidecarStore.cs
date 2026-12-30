using System;
using System.Collections.Concurrent;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Application.Authorization;
using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Exports;
using Cadence.Kernel.Modules;
using Cadence.Kernel.Navigation;
using Cadence.Kernel.References;
using Cadence.Kernel.Trust;

using Microsoft.AspNetCore.Http;

namespace Cadence.Kernel.Api;

/// <summary>
/// Bounded thread-safe store retaining detached <see cref="ProtectedExportSignatureEnvelope"/> sidecar documents
/// keyed by <c>(TenantId, StudyId, ArtifactVersionId)</c> so callers can retrieve <c>.sig.json</c> independently
/// of byte-reproducible study ZIP archives (<c>CORE-NFR-710</c>).
/// </summary>
internal sealed class KernelExportSignatureSidecarStore
{
    private const int MaxEntries = 2048;

    private static readonly Capability StudyExportCapability = new("study.export", VerbClass.Execute);

    private static readonly JsonSerializerOptions SidecarJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        WriteIndented = true,
    };

    private readonly ConcurrentDictionary<(TenantId Tenant, StudyId Study, ArtifactVersionId Version), ProtectedExportSignatureEnvelope> _entries = new();
    private readonly ConcurrentQueue<(TenantId Tenant, StudyId Study, ArtifactVersionId Version)> _order = new();

    public static KernelExportSignatureSidecarStore Shared { get; } = new();

    public void Store(
        TenantId tenant,
        StudyId studyId,
        ArtifactVersionId versionId,
        ProtectedExportSignatureEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        var key = (tenant, studyId, versionId);
        if (_entries.TryAdd(key, envelope))
        {
            _order.Enqueue(key);
            while (_entries.Count > MaxEntries && _order.TryDequeue(out var evicted))
            {
                _entries.TryRemove(evicted, out _);
            }
        }
        else
        {
            _entries[key] = envelope;
        }
    }

    public bool TryGet(
        TenantId tenant,
        StudyId studyId,
        ArtifactVersionId versionId,
        out ProtectedExportSignatureEnvelope? envelope) =>
        _entries.TryGetValue((tenant, studyId, versionId), out envelope);

    internal static async Task<IResult> GetStudyExportSignatureAsync(
        string studyRef,
        string versionId,
        HttpContext context,
        IKernelNavigator navigator,
        INodeVisibility visibility,
        IAuthorizationProbe probe,
        ICurrentActor actor,
        CancellationToken cancellationToken)
    {
        if (!NodeRef.TryParse(studyRef, out var studyNode))
        {
            return KernelProblems.InvalidNodeRef(studyRef);
        }

        if (studyNode.Kind != NodeKinds.Study || studyNode.Version is not null)
        {
            return KernelProblems.WrongKind(studyNode, NodeKinds.Study);
        }

        if (!Guid.TryParse(versionId, out var versionGuid) || versionGuid == Guid.Empty)
        {
            return KernelProblems.BadRequest(
                "Invalid export version_id",
                "versionId must be a valid non-empty UUID.");
        }

        var tenant = KernelRequestTenant.Get(context);
        using var authReadScope = AuthorityReadScope.Begin(tenant);
        var exportDecision = await probe.CanIAsync(tenant, StudyExportCapability, studyNode, cancellationToken).ConfigureAwait(false);
        if (!exportDecision.Permitted)
        {
            if (await navigator.ResolveAsync(tenant, studyNode, cancellationToken).ConfigureAwait(false) is null)
            {
                return KernelProblems.NotFound(studyNode);
            }

            var deniedStudyMasks = await KernelReadMasking.MaskAsync(visibility, actor, tenant, [studyNode], cancellationToken).ConfigureAwait(false);
            if (deniedStudyMasks.For(studyNode) == MaskReason.NotPermitted)
            {
                return KernelProblems.NotFound(studyNode);
            }

            return KernelProblems.NotVisible("You are not permitted to retrieve export signatures for this study.");
        }

        var studyId = StudyId.FromGuid(studyNode.Id);
        var artifactVersionId = ArtifactVersionId.FromGuid(versionGuid);
        if (!Shared.TryGet(tenant, studyId, artifactVersionId, out ProtectedExportSignatureEnvelope? envelope)
            || envelope is null)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: "EXPORT_SIGNATURE_NOT_FOUND",
                detail: $"No detached export signature sidecar was found for study '{studyNode}' version '{versionGuid:D}'.");
        }

        byte[] payload = JsonSerializer.SerializeToUtf8Bytes(envelope, SidecarJsonOptions); // deid-ignore
        context.Response.StatusCode = StatusCodes.Status200OK;
        context.Response.ContentType = "application/json; charset=utf-8";
        context.Response.Headers.ContentDisposition = $"attachment; filename=\"export-{versionGuid:D}.sig.json\"";
        await context.Response.Body.WriteAsync(payload, cancellationToken).ConfigureAwait(false);
        return Results.Empty;
    }
}
