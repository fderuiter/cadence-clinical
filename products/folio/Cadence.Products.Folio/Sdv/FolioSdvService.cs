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
using Cadence.Core.GxP.Time;
using Cadence.Products.Folio.Contracts;

namespace Cadence.Products.Folio.Sdv;

/// <summary>Records Source Data Verification (SDV) attestations bound to specific Folio eCRF revisions.</summary>
public sealed class FolioSdvService(
    IFolioFormService formService,
    IGxPClock clock,
    IGxPMerkleAuditService auditService) : IFolioSdvService
{
    private readonly IFolioFormService _formService = formService ?? throw new ArgumentNullException(nameof(formService));
    private readonly IGxPClock _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    private readonly IGxPMerkleAuditService _auditService = auditService ?? throw new ArgumentNullException(nameof(auditService));
    private readonly ConcurrentDictionary<string, List<FolioSdvSummary>> _verificationsByStudy = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, object> _gates = new(StringComparer.Ordinal);

    /// <inheritdoc />
    public async Task<FolioSdvSummary> RecordVerificationAsync(
        GxPCallerContext caller,
        FolioRecordSdvRequest request,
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

        ArgumentException.ThrowIfNullOrWhiteSpace(request.SourceReference);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.VerificationOutcome);

        FolioFormSummary? form = await _formService
            .GetFormAsync(request.TenantKey, request.FormId, cancellationToken)
            .ConfigureAwait(false);
        if (form is null || form.StudyKey != request.StudyKey)
        {
            throw new KeyNotFoundException($"Form '{request.FormId:D}' was not found in study '{request.StudyKey}'.");
        }

        Guid verificationId = Guid.CreateVersion7();
        DateTimeOffset nowUtc = _clock.UtcNow;
        string sourceReference = request.SourceReference.Trim();
        string outcome = request.VerificationOutcome.Trim();

        string payloadJson = JsonSerializer.Serialize(new
        {
            verification_id = verificationId,
            form_id = form.FormId,
            form_version_index = form.VersionIndex,
            source_reference = sourceReference,
            verification_outcome = outcome,
            verified_by = caller.ActorId.Trim(),
        });

        GxPAuditChainEntry auditEntry = _auditService.Append(new GxPAuditEntryInput(
            request.TenantKey,
            caller.ActorId.Trim(),
            "RECORD_SDV",
            "FolioSdvVerification",
            verificationId.ToString("D"),
            request.ReasonForChange.Trim(),
            payloadJson,
            nowUtc));

        var summary = new FolioSdvSummary(
            verificationId,
            request.TenantKey,
            request.StudyKey,
            form.FormId,
            form.VersionIndex,
            sourceReference,
            outcome,
            caller.ActorId.Trim(),
            auditEntry.BlockHash,
            nowUtc);

        string studyKey = $"{request.TenantKey.Value:D}:{request.StudyKey.Value:D}";
        lock (_gates.GetOrAdd(studyKey, static _ => new object()))
        {
            List<FolioSdvSummary> list = _verificationsByStudy.GetOrAdd(studyKey, static _ => []);
            list.Add(summary);
        }

        return summary;
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<FolioSdvSummary>> ListVerificationsAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (tenantKey.IsEmpty || studyKey.IsEmpty)
        {
            return Task.FromResult<IReadOnlyList<FolioSdvSummary>>([]);
        }

        string key = $"{tenantKey.Value:D}:{studyKey.Value:D}";
        lock (_gates.GetOrAdd(key, static _ => new object()))
        {
            return Task.FromResult<IReadOnlyList<FolioSdvSummary>>(
                _verificationsByStudy.TryGetValue(key, out List<FolioSdvSummary>? items) ? items.ToList() : []);
        }
    }
}
