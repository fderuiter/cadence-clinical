using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Signatures;
using Cadence.Core.GxP.Time;
using Cadence.Products.Folio.Contracts;

namespace Cadence.Products.Folio.ESource;

/// <summary>Attests electronic source (eSource) captures with SHA-256 digests and 21 CFR Part 11 e-signatures.</summary>
public sealed class FolioESourceService(
    IFolioFormService formService,
    IGxPClock clock,
    IGxPMerkleAuditService auditService,
    IGxPESignatureService signatureService) : IFolioESourceService
{
    private readonly IFolioFormService _formService = formService ?? throw new ArgumentNullException(nameof(formService));
    private readonly IGxPClock _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    private readonly IGxPMerkleAuditService _auditService = auditService ?? throw new ArgumentNullException(nameof(auditService));
    private readonly IGxPESignatureService _signatureService = signatureService ?? throw new ArgumentNullException(nameof(signatureService));
    private readonly ConcurrentDictionary<string, List<FolioESourceSummary>> _attestationsByStudy = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, object> _gates = new(StringComparer.Ordinal);

    /// <inheritdoc />
    public async Task<FolioESourceSummary> AttestSourceAsync(
        GxPCallerContext caller,
        FolioESourceAttestationRequest request,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(request);
        FolioGuard.ValidateCallerAndTenant(caller, request.TenantKey, request.ReasonForChange);

        if (request.StudyKey.IsEmpty)
        {
            throw new ArgumentException("StudyKey must be non-empty.", nameof(request));
        }

        if (request.FormId == Guid.Empty)
        {
            throw new ArgumentException("FormId must be non-empty.", nameof(request));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(request.SourceSystem);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ExternalRecordId);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.PayloadCanonicalJson);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.SignerDisplayName);

        FolioFormSummary? form = await _formService
            .GetFormAsync(request.TenantKey, request.FormId, cancellationToken)
            .ConfigureAwait(false);
        if (form is null || form.StudyKey != request.StudyKey)
        {
            throw new KeyNotFoundException($"Form '{request.FormId:D}' was not found in study '{request.StudyKey}'.");
        }

        Guid attestationId = Guid.CreateVersion7();
        DateTimeOffset nowUtc = _clock.UtcNow;
        string sourceSystem = request.SourceSystem.Trim();
        string externalRecordId = request.ExternalRecordId.Trim();
        string payloadSha256 = FolioGuard.ComputeSha256(request.PayloadCanonicalJson);

        GxPSignatureReceipt receipt = _signatureService.Sign(new GxPSignatureRequest(
            request.TenantKey,
            caller.ActorId.Trim(),
            request.SignerDisplayName.Trim(),
            "ATTEST_ESOURCE_ORIGIN",
            "FolioESourceAttestation",
            attestationId.ToString("D"),
            1,
            payloadSha256,
            request.ReasonForChange.Trim()));

        string payloadJson = JsonSerializer.Serialize(new
        {
            attestation_id = attestationId,
            form_id = request.FormId,
            source_system = sourceSystem,
            external_record_id = externalRecordId,
            payload_sha256 = payloadSha256,
            signature_receipt_id = receipt.SignatureId,
        });

        GxPAuditChainEntry auditEntry = _auditService.Append(new GxPAuditEntryInput(
            request.TenantKey,
            caller.ActorId.Trim(),
            "ATTEST_ESOURCE",
            "FolioESourceAttestation",
            attestationId.ToString("D"),
            request.ReasonForChange.Trim(),
            payloadJson,
            nowUtc));

        var summary = new FolioESourceSummary(
            attestationId,
            request.TenantKey,
            request.StudyKey,
            request.FormId,
            sourceSystem,
            externalRecordId,
            payloadSha256,
            receipt.SignatureId.ToString("D"),
            auditEntry.BlockHash,
            nowUtc);

        string studyKey = $"{request.TenantKey.Value:D}:{request.StudyKey.Value:D}";
        lock (_gates.GetOrAdd(studyKey, static _ => new object()))
        {
            List<FolioESourceSummary> list = _attestationsByStudy.GetOrAdd(studyKey, static _ => []);
            list.Add(summary);
        }

        return summary;
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<FolioESourceSummary>> ListAttestationsAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (tenantKey.IsEmpty || studyKey.IsEmpty)
        {
            return Task.FromResult<IReadOnlyList<FolioESourceSummary>>([]);
        }

        string key = $"{tenantKey.Value:D}:{studyKey.Value:D}";
        lock (_gates.GetOrAdd(key, static _ => new object()))
        {
            return Task.FromResult<IReadOnlyList<FolioESourceSummary>>(
                _attestationsByStudy.TryGetValue(key, out List<FolioESourceSummary>? items) ? items.ToList() : []);
        }
    }
}
