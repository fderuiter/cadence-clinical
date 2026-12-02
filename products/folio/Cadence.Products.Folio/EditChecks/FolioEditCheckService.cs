using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Time;
using Cadence.Products.Folio.Contracts;

namespace Cadence.Products.Folio.EditChecks;

/// <summary>Executes deterministic edit-check rules against Folio eCRF form observations.</summary>
public sealed class FolioEditCheckService(
    IFolioFormService formService,
    IGxPClock clock,
    IGxPMerkleAuditService auditService) : IFolioEditCheckService
{
    private readonly IFolioFormService _formService = formService ?? throw new ArgumentNullException(nameof(formService));
    private readonly IGxPClock _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    private readonly IGxPMerkleAuditService _auditService = auditService ?? throw new ArgumentNullException(nameof(auditService));
    private readonly ConcurrentDictionary<string, List<FolioEditCheckSummary>> _resultsByStudy = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, object> _gates = new(StringComparer.Ordinal);

    /// <inheritdoc />
    public async Task<FolioEditCheckSummary> EvaluateAsync(
        GxPCallerContext caller,
        FolioEvaluateEditCheckRequest request,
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

        ArgumentException.ThrowIfNullOrWhiteSpace(request.RuleCode);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.FieldCode);

        FolioFormSummary? form = await _formService
            .GetFormAsync(request.TenantKey, request.FormId, cancellationToken)
            .ConfigureAwait(false);
        if (form is null || form.StudyKey != request.StudyKey)
        {
            throw new KeyNotFoundException($"Form '{request.FormId:D}' was not found in study '{request.StudyKey}'.");
        }

        string fieldCode = request.FieldCode.Trim();
        form.Observations.TryGetValue(fieldCode, out string? rawValue);
        (bool passed, string severity, string message) = EvaluateRule(request, fieldCode, rawValue);

        Guid checkId = Guid.CreateVersion7();
        DateTimeOffset nowUtc = _clock.UtcNow;
        string ruleCode = request.RuleCode.Trim();

        string payloadJson = JsonSerializer.Serialize(new
        {
            check_result_id = checkId,
            form_id = request.FormId,
            rule_code = ruleCode,
            field_code = fieldCode,
            passed,
            severity,
            message,
        });

        GxPAuditChainEntry auditEntry = _auditService.Append(new GxPAuditEntryInput(
            request.TenantKey,
            caller.ActorId.Trim(),
            "EVALUATE_EDIT_CHECK",
            "FolioEditCheckResult",
            checkId.ToString("D"),
            request.ReasonForChange.Trim(),
            payloadJson,
            nowUtc));

        var summary = new FolioEditCheckSummary(
            checkId,
            request.TenantKey,
            request.StudyKey,
            request.FormId,
            ruleCode,
            fieldCode,
            passed,
            severity,
            message,
            auditEntry.BlockHash,
            nowUtc);

        string studyKey = $"{request.TenantKey.Value:D}:{request.StudyKey.Value:D}";
        lock (_gates.GetOrAdd(studyKey, static _ => new object()))
        {
            List<FolioEditCheckSummary> list = _resultsByStudy.GetOrAdd(studyKey, static _ => []);
            list.Add(summary);
        }

        return summary;
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<FolioEditCheckSummary>> ListResultsAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (tenantKey.IsEmpty || studyKey.IsEmpty)
        {
            return Task.FromResult<IReadOnlyList<FolioEditCheckSummary>>([]);
        }

        string key = $"{tenantKey.Value:D}:{studyKey.Value:D}";
        lock (_gates.GetOrAdd(key, static _ => new object()))
        {
            return Task.FromResult<IReadOnlyList<FolioEditCheckSummary>>(
                _resultsByStudy.TryGetValue(key, out List<FolioEditCheckSummary>? items) ? items.ToList() : []);
        }
    }

    private static (bool Passed, string Severity, string Message) EvaluateRule(
        FolioEvaluateEditCheckRequest request,
        string fieldCode,
        string? rawValue)
    {
        if (request.RequireNonEmpty && string.IsNullOrWhiteSpace(rawValue))
        {
            return (false, "Error", $"Required field '{fieldCode}' is missing or blank.");
        }

        if ((request.MinNumericValue.HasValue || request.MaxNumericValue.HasValue) && !string.IsNullOrWhiteSpace(rawValue))
        {
            if (!decimal.TryParse(rawValue, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal numeric))
            {
                return (false, "Error", $"Field '{fieldCode}' value '{rawValue}' is not a valid number.");
            }

            if (request.MinNumericValue.HasValue && numeric < request.MinNumericValue.Value)
            {
                return (false, "Error", $"Field '{fieldCode}' value {numeric} is below minimum {request.MinNumericValue.Value}.");
            }

            if (request.MaxNumericValue.HasValue && numeric > request.MaxNumericValue.Value)
            {
                return (false, "Error", $"Field '{fieldCode}' value {numeric} exceeds maximum {request.MaxNumericValue.Value}.");
            }
        }

        return (true, "Info", $"Edit check '{request.RuleCode.Trim()}' passed for field '{fieldCode}'.");
    }
}
