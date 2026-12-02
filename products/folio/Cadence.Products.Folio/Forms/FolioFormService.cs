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

namespace Cadence.Products.Folio.Forms;

/// <summary>
/// Manages eCRF form opening, observation capture with optimistic concurrency, and 21 CFR Part 11 signing.
/// </summary>
public sealed class FolioFormService(
    IGxPClock clock,
    IGxPMerkleAuditService auditService,
    IGxPESignatureService signatureService) : IFolioFormService
{
    private readonly IGxPClock _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    private readonly IGxPMerkleAuditService _auditService = auditService ?? throw new ArgumentNullException(nameof(auditService));
    private readonly IGxPESignatureService _signatureService = signatureService ?? throw new ArgumentNullException(nameof(signatureService));
    private readonly ConcurrentDictionary<string, object> _gates = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, FolioFormSummary> _forms = new(StringComparer.Ordinal);

    /// <inheritdoc />
    public Task<FolioFormSummary> OpenFormAsync(
        GxPCallerContext caller,
        FolioOpenFormRequest request,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(request);
        FolioGuard.ValidateCallerAndTenant(caller, request.TenantKey, request.ReasonForChange);

        if (request.StudyKey.IsEmpty)
        {
            throw new ArgumentException("StudyKey must be non-empty.", nameof(request));
        }

        if (request.SiteKey.IsEmpty)
        {
            throw new ArgumentException("SiteKey must be non-empty.", nameof(request));
        }

        if (request.ParticipantKey.IsEmpty)
        {
            throw new ArgumentException("ParticipantKey must be non-empty.", nameof(request));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(request.VisitCode);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.FormCode);

        string studyKey = StudyKey(request.TenantKey, request.StudyKey);
        lock (_gates.GetOrAdd(studyKey, static _ => new object()))
        {
            Guid formId = Guid.CreateVersion7();
            DateTimeOffset nowUtc = _clock.UtcNow;
            string visitCode = request.VisitCode.Trim();
            string formCode = request.FormCode.Trim();

            string payloadJson = JsonSerializer.Serialize(new
            {
                form_id = formId,
                study_key = request.StudyKey.Value,
                site_key = request.SiteKey.Value,
                participant_key = request.ParticipantKey.Value,
                visit_code = visitCode,
                form_code = formCode,
                status = "Draft",
            });

            GxPAuditChainEntry auditEntry = _auditService.Append(new GxPAuditEntryInput(
                request.TenantKey,
                caller.ActorId.Trim(),
                "OPEN_FORM",
                "FolioFormRecord",
                formId.ToString("D"),
                request.ReasonForChange.Trim(),
                payloadJson,
                nowUtc));

            var summary = new FolioFormSummary(
                formId,
                request.TenantKey,
                request.StudyKey,
                request.SiteKey,
                request.ParticipantKey,
                visitCode,
                formCode,
                "Draft",
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
                SignatureReceiptId: null,
                auditEntry.BlockHash,
                VersionIndex: 1,
                nowUtc);

            _forms[FormKey(request.TenantKey, formId)] = summary;
            return Task.FromResult(summary);
        }
    }

    /// <inheritdoc />
    public Task<FolioFormSummary> RecordObservationAsync(
        GxPCallerContext caller,
        FolioRecordObservationRequest request,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(request);
        FolioGuard.ValidateCallerAndTenant(caller, request.TenantKey, request.ReasonForChange);

        if (request.FormId == Guid.Empty)
        {
            throw new ArgumentException("FormId must be non-empty.", nameof(request));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(request.FieldCode);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.FieldValue);

        string formKey = FormKey(request.TenantKey, request.FormId);
        if (!_forms.TryGetValue(formKey, out FolioFormSummary? current))
        {
            throw new KeyNotFoundException($"Form '{request.FormId:D}' was not found.");
        }

        string studyKey = StudyKey(current.TenantKey, current.StudyKey);
        lock (_gates.GetOrAdd(studyKey, static _ => new object()))
        {
            if (!_forms.TryGetValue(formKey, out current))
            {
                throw new KeyNotFoundException($"Form '{request.FormId:D}' was not found.");
            }

            if (current.VersionIndex != request.ExpectedVersionIndex)
            {
                throw new InvalidOperationException(
                    $"Optimistic concurrency conflict on form '{current.FormId:D}': expected version {request.ExpectedVersionIndex}, actual {current.VersionIndex}.");
            }

            var updatedObservations = new Dictionary<string, string>(current.Observations, StringComparer.OrdinalIgnoreCase)
            {
                [request.FieldCode.Trim()] = request.FieldValue.Trim(),
            };

            long nextVersion = current.VersionIndex + 1;
            DateTimeOffset nowUtc = _clock.UtcNow;
            string payloadJson = JsonSerializer.Serialize(new
            {
                form_id = current.FormId,
                field_code = request.FieldCode.Trim(),
                field_value = request.FieldValue.Trim(),
                version_index = nextVersion,
            });

            GxPAuditChainEntry auditEntry = _auditService.Append(new GxPAuditEntryInput(
                current.TenantKey,
                caller.ActorId.Trim(),
                "RECORD_OBSERVATION",
                "FolioFormRecord",
                current.FormId.ToString("D"),
                request.ReasonForChange.Trim(),
                payloadJson,
                nowUtc));

            FolioFormSummary updated = current with
            {
                Status = "Completed",
                Observations = updatedObservations,
                SignatureReceiptId = null,
                AuditBlockHash = auditEntry.BlockHash,
                VersionIndex = nextVersion,
                UpdatedAtUtc = nowUtc,
            };

            _forms[formKey] = updated;
            return Task.FromResult(updated);
        }
    }

    /// <inheritdoc />
    public Task<FolioFormSummary> SignFormAsync(
        GxPCallerContext caller,
        FolioSignFormRequest request,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(request);
        FolioGuard.ValidateCallerAndTenant(caller, request.TenantKey, request.ReasonForChange);

        if (request.FormId == Guid.Empty)
        {
            throw new ArgumentException("FormId must be non-empty.", nameof(request));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(request.SignerDisplayName);

        string formKey = FormKey(request.TenantKey, request.FormId);
        if (!_forms.TryGetValue(formKey, out FolioFormSummary? current))
        {
            throw new KeyNotFoundException($"Form '{request.FormId:D}' was not found.");
        }

        string studyKey = StudyKey(current.TenantKey, current.StudyKey);
        lock (_gates.GetOrAdd(studyKey, static _ => new object()))
        {
            if (!_forms.TryGetValue(formKey, out current))
            {
                throw new KeyNotFoundException($"Form '{request.FormId:D}' was not found.");
            }

            string canonicalObservations = JsonSerializer.Serialize(
                current.Observations.OrderBy(static kv => kv.Key, StringComparer.OrdinalIgnoreCase).ToDictionary(static kv => kv.Key, static kv => kv.Value));
            string digest = FolioGuard.ComputeSha256(
                $"{current.TenantKey.Value:D}|{current.FormId:D}|v{current.VersionIndex}|{canonicalObservations}");

            GxPSignatureReceipt receipt = _signatureService.Sign(new GxPSignatureRequest(
                current.TenantKey,
                caller.ActorId.Trim(),
                request.SignerDisplayName.Trim(),
                "SIGN_ECRF_FORM",
                "FolioFormRecord",
                current.FormId.ToString("D"),
                checked((int)current.VersionIndex),
                digest,
                request.ReasonForChange.Trim()));

            long nextVersion = current.VersionIndex + 1;
            DateTimeOffset nowUtc = _clock.UtcNow;
            string payloadJson = JsonSerializer.Serialize(new
            {
                form_id = current.FormId,
                signature_receipt_id = receipt.SignatureId,
                signature_hash = receipt.SignatureHash,
                version_index = nextVersion,
            });

            GxPAuditChainEntry auditEntry = _auditService.Append(new GxPAuditEntryInput(
                current.TenantKey,
                caller.ActorId.Trim(),
                "SIGN_FORM",
                "FolioFormRecord",
                current.FormId.ToString("D"),
                request.ReasonForChange.Trim(),
                payloadJson,
                nowUtc));

            FolioFormSummary signed = current with
            {
                Status = "Signed",
                SignatureReceiptId = receipt.SignatureId.ToString("D"),
                AuditBlockHash = auditEntry.BlockHash,
                VersionIndex = nextVersion,
                UpdatedAtUtc = nowUtc,
            };

            _forms[formKey] = signed;
            return Task.FromResult(signed);
        }
    }

    /// <inheritdoc />
    public Task<FolioFormSummary?> GetFormAsync(
        ClinicalTenantId tenantKey,
        Guid formId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (tenantKey.IsEmpty || formId == Guid.Empty)
        {
            return Task.FromResult<FolioFormSummary?>(null);
        }

        _forms.TryGetValue(FormKey(tenantKey, formId), out FolioFormSummary? form);
        return Task.FromResult(form);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<FolioFormSummary>> ListFormsAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (tenantKey.IsEmpty || studyKey.IsEmpty)
        {
            return Task.FromResult<IReadOnlyList<FolioFormSummary>>([]);
        }

        List<FolioFormSummary> items = _forms.Values
            .Where(f => f.TenantKey == tenantKey && f.StudyKey == studyKey)
            .OrderBy(static f => f.VisitCode, StringComparer.Ordinal)
            .ThenBy(static f => f.FormCode, StringComparer.Ordinal)
            .ToList();
        return Task.FromResult<IReadOnlyList<FolioFormSummary>>(items);
    }

    private static string StudyKey(ClinicalTenantId tenantKey, ClinicalStudyId studyKey) =>
        $"{tenantKey.Value:D}:{studyKey.Value:D}";

    private static string FormKey(ClinicalTenantId tenantKey, Guid formId) =>
        $"{tenantKey.Value:D}:{formId:D}";
}
