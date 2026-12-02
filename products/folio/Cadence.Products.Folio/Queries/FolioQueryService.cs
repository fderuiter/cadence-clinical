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

namespace Cadence.Products.Folio.Queries;

/// <summary>Manages discrepancy query raise, answer, and close lifecycle in Cadence Folio.</summary>
public sealed class FolioQueryService(
    IFolioFormService formService,
    IGxPClock clock,
    IGxPMerkleAuditService auditService) : IFolioQueryService
{
    private readonly IFolioFormService _formService = formService ?? throw new ArgumentNullException(nameof(formService));
    private readonly IGxPClock _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    private readonly IGxPMerkleAuditService _auditService = auditService ?? throw new ArgumentNullException(nameof(auditService));
    private readonly ConcurrentDictionary<string, FolioQuerySummary> _queries = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, object> _gates = new(StringComparer.Ordinal);

    /// <inheritdoc />
    public async Task<FolioQuerySummary> RaiseQueryAsync(
        GxPCallerContext caller,
        FolioRaiseQueryRequest request,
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

        ArgumentException.ThrowIfNullOrWhiteSpace(request.FieldCode);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.QuestionText);

        FolioFormSummary? form = await _formService
            .GetFormAsync(request.TenantKey, request.FormId, cancellationToken)
            .ConfigureAwait(false);
        if (form is null || form.StudyKey != request.StudyKey)
        {
            throw new KeyNotFoundException($"Form '{request.FormId:D}' was not found in study '{request.StudyKey}'.");
        }

        Guid queryId = Guid.CreateVersion7();
        DateTimeOffset nowUtc = _clock.UtcNow;
        string fieldCode = request.FieldCode.Trim();
        string question = request.QuestionText.Trim();

        string payloadJson = JsonSerializer.Serialize(new
        {
            query_id = queryId,
            form_id = request.FormId,
            field_code = fieldCode,
            status = "Open",
            question_text = question,
        });

        GxPAuditChainEntry auditEntry = _auditService.Append(new GxPAuditEntryInput(
            request.TenantKey,
            caller.ActorId.Trim(),
            "RAISE_QUERY",
            "FolioQueryRecord",
            queryId.ToString("D"),
            request.ReasonForChange.Trim(),
            payloadJson,
            nowUtc));

        var summary = new FolioQuerySummary(
            queryId,
            request.TenantKey,
            request.StudyKey,
            request.FormId,
            fieldCode,
            "Open",
            question,
            ResponseText: null,
            ResolutionNote: null,
            auditEntry.BlockHash,
            VersionIndex: 1,
            nowUtc);

        _queries[QueryKey(request.TenantKey, queryId)] = summary;
        return summary;
    }

    /// <inheritdoc />
    public Task<FolioQuerySummary> AnswerQueryAsync(
        GxPCallerContext caller,
        FolioAnswerQueryRequest request,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(request);
        FolioGuard.ValidateCallerAndTenant(caller, request.TenantKey, request.ReasonForChange);

        if (request.QueryId == Guid.Empty)
        {
            throw new ArgumentException("QueryId must be non-empty.", nameof(request));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(request.ResponseText);

        string key = QueryKey(request.TenantKey, request.QueryId);
        lock (_gates.GetOrAdd(key, static _ => new object()))
        {
            if (!_queries.TryGetValue(key, out FolioQuerySummary? current))
            {
                throw new KeyNotFoundException($"Query '{request.QueryId:D}' was not found.");
            }

            if (!string.Equals(current.Status, "Open", StringComparison.Ordinal))
            {
                throw new InvalidOperationException($"Query '{current.QueryId:D}' cannot be answered from status '{current.Status}'.");
            }

            long nextVersion = current.VersionIndex + 1;
            DateTimeOffset nowUtc = _clock.UtcNow;
            string responseText = request.ResponseText.Trim();

            string payloadJson = JsonSerializer.Serialize(new
            {
                query_id = current.QueryId,
                status = "Answered",
                response_text = responseText,
                version_index = nextVersion,
            });

            GxPAuditChainEntry auditEntry = _auditService.Append(new GxPAuditEntryInput(
                current.TenantKey,
                caller.ActorId.Trim(),
                "ANSWER_QUERY",
                "FolioQueryRecord",
                current.QueryId.ToString("D"),
                request.ReasonForChange.Trim(),
                payloadJson,
                nowUtc));

            FolioQuerySummary updated = current with
            {
                Status = "Answered",
                ResponseText = responseText,
                AuditBlockHash = auditEntry.BlockHash,
                VersionIndex = nextVersion,
                UpdatedAtUtc = nowUtc,
            };

            _queries[key] = updated;
            return Task.FromResult(updated);
        }
    }

    /// <inheritdoc />
    public Task<FolioQuerySummary> CloseQueryAsync(
        GxPCallerContext caller,
        FolioCloseQueryRequest request,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(request);
        FolioGuard.ValidateCallerAndTenant(caller, request.TenantKey, request.ReasonForChange);

        if (request.QueryId == Guid.Empty)
        {
            throw new ArgumentException("QueryId must be non-empty.", nameof(request));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(request.ResolutionNote);

        string key = QueryKey(request.TenantKey, request.QueryId);
        lock (_gates.GetOrAdd(key, static _ => new object()))
        {
            if (!_queries.TryGetValue(key, out FolioQuerySummary? current))
            {
                throw new KeyNotFoundException($"Query '{request.QueryId:D}' was not found.");
            }

            if (!string.Equals(current.Status, "Answered", StringComparison.Ordinal))
            {
                throw new InvalidOperationException($"Query '{current.QueryId:D}' must be Answered before closing (current: '{current.Status}').");
            }

            long nextVersion = current.VersionIndex + 1;
            DateTimeOffset nowUtc = _clock.UtcNow;
            string note = request.ResolutionNote.Trim();

            string payloadJson = JsonSerializer.Serialize(new
            {
                query_id = current.QueryId,
                status = "Closed",
                resolution_note = note,
                version_index = nextVersion,
            });

            GxPAuditChainEntry auditEntry = _auditService.Append(new GxPAuditEntryInput(
                current.TenantKey,
                caller.ActorId.Trim(),
                "CLOSE_QUERY",
                "FolioQueryRecord",
                current.QueryId.ToString("D"),
                request.ReasonForChange.Trim(),
                payloadJson,
                nowUtc));

            FolioQuerySummary updated = current with
            {
                Status = "Closed",
                ResolutionNote = note,
                AuditBlockHash = auditEntry.BlockHash,
                VersionIndex = nextVersion,
                UpdatedAtUtc = nowUtc,
            };

            _queries[key] = updated;
            return Task.FromResult(updated);
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<FolioQuerySummary>> ListQueriesAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (tenantKey.IsEmpty || studyKey.IsEmpty)
        {
            return Task.FromResult<IReadOnlyList<FolioQuerySummary>>([]);
        }

        List<FolioQuerySummary> items = _queries.Values
            .Where(q => q.TenantKey == tenantKey && q.StudyKey == studyKey)
            .OrderBy(static q => q.UpdatedAtUtc)
            .ToList();
        return Task.FromResult<IReadOnlyList<FolioQuerySummary>>(items);
    }

    private static string QueryKey(ClinicalTenantId tenantKey, Guid queryId) =>
        $"{tenantKey.Value:D}:{queryId:D}";
}
