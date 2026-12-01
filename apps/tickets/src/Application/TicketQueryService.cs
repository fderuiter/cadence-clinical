using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Apps.Tickets.Domain;
using Cadence.Apps.Tickets.Endpoints;
using Cadence.Apps.Tickets.Infrastructure.Persistence;
using Cadence.Kernel.Time;
using Cadence.Security.Authentication;
using Cadence.Security.Rbac;

using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace Cadence.Apps.Tickets.Application;

public interface ITicketQueryService
{
    Task<IResult> ListTicketsAsync(
        string? status,
        string? category,
        string? priority,
        string? gxpSeverity,
        string? assignedQueue,
        string? requestedStudy,
        string? requestedSite,
        string? search,
        int? limit,
        int? offset,
        HttpContext httpContext,
        CancellationToken ct);

    Task<IResult> ExportTicketsAsync(
        string? format,
        string? status,
        string? category,
        string? priority,
        string? gxpSeverity,
        string? assignedQueue,
        string? requestedStudy,
        string? requestedSite,
        string? search,
        HttpContext httpContext,
        CancellationToken ct);

    Task<IResult> GetTicketAsync(
        string ticketId,
        HttpContext httpContext,
        int? revision,
        DateTimeOffset? asOf,
        CancellationToken ct);

    Task<IResult> ListTicketCommentsAsync(
        string ticketId,
        HttpContext httpContext,
        CancellationToken ct);

    Task<IResult> GetTicketAuditTrailAsync(
        string ticketId,
        HttpContext httpContext,
        CancellationToken ct);
}

public sealed class TicketQueryService(TicketsDbContext db, IClock clock) : ITicketQueryService
{
    public async Task<IResult> ListTicketsAsync(
        string? status,
        string? category,
        string? priority,
        string? gxpSeverity,
        string? assignedQueue,
        string? requestedStudy,
        string? requestedSite,
        string? search,
        int? limit,
        int? offset,
        HttpContext httpContext,
        CancellationToken ct)
    {
        var (principal, visible, errorResult) = await QueryAuthorizedTicketsAsync(
            status,
            category,
            priority,
            gxpSeverity,
            assignedQueue,
            requestedStudy,
            requestedSite,
            search,
            httpContext,
            ct).ConfigureAwait(false);
        if (errorResult is not null || principal is null || visible is null)
        {
            return errorResult!;
        }

        int safeOffset = Math.Max(0, offset ?? 0);
        int safeLimit = Math.Clamp(limit ?? 100, 1, 500);

        var paged = visible
            .Skip(safeOffset)
            .Take(safeLimit)
            .ToList();

        return TypedResults.Ok<IReadOnlyList<TicketResponseDto>>(paged);
    }

    public async Task<IResult> ExportTicketsAsync(
        string? format,
        string? status,
        string? category,
        string? priority,
        string? gxpSeverity,
        string? assignedQueue,
        string? requestedStudy,
        string? requestedSite,
        string? search,
        HttpContext httpContext,
        CancellationToken ct)
    {
        string normalizedFormat = string.IsNullOrWhiteSpace(format)
            ? "json"
            : format.Trim().ToLowerInvariant();
        if (normalizedFormat is not ("json" or "csv"))
        {
            return Results.Problem(
                title: "Invalid export format",
                detail: $"Unsupported format '{format}'. Expected 'csv' or 'json'.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        var (principal, visible, errorResult) = await QueryAuthorizedTicketsAsync(
            status,
            category,
            priority,
            gxpSeverity,
            assignedQueue,
            requestedStudy,
            requestedSite,
            search,
            httpContext,
            ct).ConfigureAwait(false);
        if (errorResult is not null || principal is null || visible is null)
        {
            return errorResult!;
        }

        var ticketIds = visible.Select(t => t.Id).ToHashSet(StringComparer.Ordinal);
        bool restrictInternal = TicketScopeAndMappingHelpers.IsSiteRestrictedCommentCaller(principal);

        Dictionary<string, List<TicketAuditEntryDto>> auditByTicketId = new(StringComparer.Ordinal);
        if (ticketIds.Count > 0)
        {
            var comments = await db.TicketComments
                .AsNoTracking()
                .Where(c => ticketIds.Contains(c.TicketId))
                .Select(c => new { c.Id, c.TicketId, c.Visibility })
                .ToListAsync(ct)
                .ConfigureAwait(false);

            var commentToTicket = comments
                .Where(c => !restrictInternal || string.Equals(c.Visibility, "PUBLIC", StringComparison.OrdinalIgnoreCase))
                .ToDictionary(c => c.Id, c => c.TicketId, StringComparer.Ordinal);
            var visibleCommentIds = commentToTicket.Keys.ToHashSet(StringComparer.Ordinal);

            var rawAuditEntries = await db.AuditLogEntries
                .AsNoTracking()
                .Where(e =>
                    (e.EntityName == nameof(Ticket) && ticketIds.Contains(e.EntityId))
                    || (e.EntityName == nameof(TicketComment) && visibleCommentIds.Contains(e.EntityId)))
                .ToListAsync(ct)
                .ConfigureAwait(false);

            foreach (var entry in rawAuditEntries
                         .OrderByDescending(e => e.Timestamp)
                         .ThenByDescending(e => e.VersionIndex))
            {
                string? owningTicketId = null;
                if (entry.EntityName == nameof(Ticket))
                {
                    owningTicketId = entry.EntityId;
                }
                else if (commentToTicket.TryGetValue(entry.EntityId, out var mappedId))
                {
                    owningTicketId = mappedId;
                }
                if (owningTicketId is null)
                {
                    continue;
                }

                if (!auditByTicketId.TryGetValue(owningTicketId, out var list))
                {
                    list = [];
                    auditByTicketId[owningTicketId] = list;
                }

                list.Add(new TicketAuditEntryDto(
                    Id: entry.Id,
                    EntityName: entry.EntityName,
                    EntityId: entry.EntityId,
                    Action: entry.Action,
                    Timestamp: entry.Timestamp,
                    UserId: entry.UserId,
                    ReasonForChange: entry.ReasonForChange,
                    VersionIndex: entry.VersionIndex,
                    ChangesJson: entry.ChangesJson,
                    PredecessorHash: entry.PredecessorHash,
                    BlockHash: entry.BlockHash));
            }
        }

        DateTimeOffset now = clock.UtcNow;
        var records = visible.Select(ticket =>
        {
            auditByTicketId.TryGetValue(ticket.Id, out var entries);
            IReadOnlyList<TicketAuditEntryDto> auditList = entries ?? [];
            return new TicketExportRecordDto(
                Ticket: ticket,
                AuditEntryCount: auditList.Count,
                LatestBlockHash: auditList.Count > 0 ? auditList[0].BlockHash : null,
                AuditEntries: auditList);
        }).ToList();

        if (normalizedFormat == "csv")
        {
            string csv = BuildTicketsCsv(records);
            string fileName = $"tickets-export-{now.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture)}.csv";
            return Results.File(Encoding.UTF8.GetBytes(csv), "text/csv; charset=utf-8", fileName);
        }

        return TypedResults.Ok(new TicketExportEnvelopeDto(
            GeneratedAt: now,
            GeneratedBy: principal.UserId,
            RecordCount: records.Count,
            Records: records));
    }

    private async Task<(Principal? Principal, List<TicketResponseDto>? Tickets, IResult? ErrorResult)> QueryAuthorizedTicketsAsync(
        string? status,
        string? category,
        string? priority,
        string? gxpSeverity,
        string? assignedQueue,
        string? requestedStudy,
        string? requestedSite,
        string? search,
        HttpContext httpContext,
        CancellationToken ct)
    {
        Principal? principal = ClinicalScopeGuard.ResolvePrincipal(httpContext);
        if (principal is null || string.IsNullOrWhiteSpace(principal.UserId))
        {
            return (null, null, Results.Problem(
                title: "Unauthorized caller",
                detail: "Verified gateway caller identity is required.",
                statusCode: StatusCodes.Status401Unauthorized));
        }

        if (TicketScopeAndMappingHelpers.EnsureCallerTicketAccess(httpContext, principal) is { } callerScopeDenied)
        {
            return (null, null, callerScopeDenied);
        }

        string? normStudy = TicketScopeAndMappingHelpers.NormalizeOptional(requestedStudy);
        if (normStudy is not null && ClinicalScopeGuard.RequireStudy(httpContext, normStudy) is { } studyDenied)
        {
            return (null, null, studyDenied);
        }

        string? normSite = TicketScopeAndMappingHelpers.NormalizeOptional(requestedSite);
        if (normSite is not null && ClinicalScopeGuard.RequireSite(httpContext, normSite) is { } siteDenied)
        {
            return (null, null, siteDenied);
        }

        IQueryable<Ticket> query = db.Tickets
            .AsNoTracking()
            .Where(t => !t.IsDeleted);

        if (!string.IsNullOrWhiteSpace(status)
            && Enum.TryParse<TicketStatus>(status.Trim(), ignoreCase: true, out var parsedStatus))
        {
            query = query.Where(t => t.Status == parsedStatus);
        }

        if (!string.IsNullOrWhiteSpace(category))
        {
            string cat = category.Trim().ToUpperInvariant();
            query = query.Where(t => t.Category == cat);
        }

        if (!string.IsNullOrWhiteSpace(priority))
        {
            string prio = priority.Trim().ToUpperInvariant();
            query = query.Where(t => t.Priority == prio);
        }

        if (!string.IsNullOrWhiteSpace(gxpSeverity))
        {
            string sev = gxpSeverity.Trim().ToUpperInvariant();
            query = query.Where(t => t.GxpSeverity == sev);
        }

        if (!string.IsNullOrWhiteSpace(assignedQueue))
        {
            string queue = assignedQueue.Trim().ToUpperInvariant();
            query = query.Where(t => t.AssigneeRole == queue);
        }

        if (normStudy is not null)
        {
            query = query.Where(t => t.StudyId == normStudy);
        }

        if (normSite is not null)
        {
            query = query.Where(t => t.SiteId == normSite);
        }

        var candidates = await query
            .ToListAsync(ct)
            .ConfigureAwait(false);

        string trimmedSearch = (search ?? string.Empty).Trim();
        DateTimeOffset now = clock.UtcNow;

        var visible = candidates
            .Where(t => TicketScopeAndMappingHelpers.IsTicketVisibleToCaller(principal, t))
            .OrderByDescending(t => t.CreatedAt)
            .ThenByDescending(t => t.Reference, StringComparer.Ordinal)
            .Select(t => TicketScopeAndMappingHelpers.ToResponseDto(t, now))
            .Where(dto => trimmedSearch.Length == 0
                          || dto.Title.Contains(trimmedSearch, StringComparison.OrdinalIgnoreCase)
                          || dto.Reference.Contains(trimmedSearch, StringComparison.OrdinalIgnoreCase)
                          || dto.Description.Contains(trimmedSearch, StringComparison.OrdinalIgnoreCase))
            .ToList();

        return (principal, visible, null);
    }

    private static string BuildTicketsCsv(IReadOnlyList<TicketExportRecordDto> records)
    {
        var sb = new StringBuilder();
        sb.AppendLine("reference,id,title,category,priority,gxp_severity,status,assigned_queue,assignee_user,reporter,study_id,site_id,subject_id,sla_target_at,sla_amber_warned,sla_breached,resolution_code,root_cause_category,signature_user,signature_timestamp,created_at,updated_at,version_index,audit_entry_count,latest_block_hash");
        foreach (var rec in records)
        {
            var t = rec.Ticket;
            string[] cols =
            [
                EscapeCsv(t.Reference),
                EscapeCsv(t.Id),
                EscapeCsv(t.Title),
                EscapeCsv(t.Category),
                EscapeCsv(t.Priority),
                EscapeCsv(t.GxpSeverity),
                EscapeCsv(t.Status),
                EscapeCsv(t.AssignedQueue),
                EscapeCsv(t.AssigneeUser),
                EscapeCsv(t.Reporter),
                EscapeCsv(t.StudyScope),
                EscapeCsv(t.SiteScope),
                EscapeCsv(t.SubjectCode),
                EscapeCsv(t.SlaTargetAt?.ToString("O", CultureInfo.InvariantCulture)),
                EscapeCsv(t.SlaAmberWarned ? "true" : "false"),
                EscapeCsv(t.SlaBreached ? "true" : "false"),
                EscapeCsv(t.ResolutionCode),
                EscapeCsv(t.RootCauseCategory),
                EscapeCsv(t.SignatureUser),
                EscapeCsv(t.SignatureTimestamp?.ToString("O", CultureInfo.InvariantCulture)),
                EscapeCsv(t.CreatedAt.ToString("O", CultureInfo.InvariantCulture)),
                EscapeCsv(t.UpdatedAt.ToString("O", CultureInfo.InvariantCulture)),
                t.VersionIndex.ToString(CultureInfo.InvariantCulture),
                rec.AuditEntryCount.ToString(CultureInfo.InvariantCulture),
                EscapeCsv(rec.LatestBlockHash),
            ];
            sb.AppendLine(string.Join(',', cols));
        }

        return sb.ToString();
    }

    private static string EscapeCsv(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        string safe = value.Length > 0 && value[0] is ('=' or '+' or '-' or '@')
            ? "'" + value
            : value;
        bool mustQuote = safe.IndexOfAny([',', '"', '\r', '\n']) >= 0;
        return mustQuote ? $"\"{safe.Replace("\"", "\"\"", StringComparison.Ordinal)}\"" : safe;
    }

    public async Task<IResult> GetTicketAsync(
        string ticketId,
        HttpContext httpContext,
        int? revision,
        DateTimeOffset? asOf,
        CancellationToken ct)
    {
        var (_, ticket, errorResult) = await TicketScopeAndMappingHelpers.LoadAuthorizedTicketAsync(
            ticketId,
            httpContext,
            db,
            asNoTracking: true,
            ct).ConfigureAwait(false);
        if (errorResult is not null || ticket is null)
        {
            return errorResult!;
        }

        if (revision.HasValue || asOf.HasValue)
        {
            IQueryable<TicketRevision> revQuery = db.TicketRevisions
                .AsNoTracking()
                .Where(r => r.TicketId == ticket.Id);

            TicketRevision? matchedRevision = revision.HasValue
                ? await revQuery.FirstOrDefaultAsync(r => r.RevisionNumber == revision.Value, ct).ConfigureAwait(false)
                : await revQuery
                    .Where(r => r.RecordedAt <= asOf!.Value)
                    .OrderByDescending(r => r.RevisionNumber)
                    .FirstOrDefaultAsync(ct)
                    .ConfigureAwait(false);

            if (matchedRevision is null)
            {
                return Results.Problem(
                    title: "Ticket revision not found",
                    detail: $"No historical revision matched for ticket '{ticketId.Trim()}'.",
                    statusCode: StatusCodes.Status404NotFound);
            }

            return TypedResults.Ok(TicketScopeAndMappingHelpers.ToResponseDto(
                Ticket.ReconstructFromRevision(ticket, matchedRevision)));
        }

        return TypedResults.Ok(TicketScopeAndMappingHelpers.ToResponseDto(ticket, clock.UtcNow));
    }

    public async Task<IResult> ListTicketCommentsAsync(
        string ticketId,
        HttpContext httpContext,
        CancellationToken ct)
    {
        var (principal, ticket, errorResult) = await TicketScopeAndMappingHelpers.LoadAuthorizedTicketAsync(
            ticketId,
            httpContext,
            db,
            asNoTracking: true,
            ct).ConfigureAwait(false);
        if (errorResult is not null || principal is null || ticket is null)
        {
            return errorResult!;
        }

        bool restrictInternal = TicketScopeAndMappingHelpers.IsSiteRestrictedCommentCaller(principal);

        var rawComments = await db.TicketComments
            .AsNoTracking()
            .Where(c => c.TicketId == ticket.Id)
            .ToListAsync(ct)
            .ConfigureAwait(false);

        var comments = rawComments
            .Where(c => !restrictInternal || string.Equals(c.Visibility, "PUBLIC", StringComparison.OrdinalIgnoreCase))
            .OrderBy(c => c.CreatedAt)
            .ThenBy(c => c.Id, StringComparer.Ordinal)
            .Select(TicketScopeAndMappingHelpers.ToCommentDto)
            .ToList();

        return TypedResults.Ok<IReadOnlyList<TicketCommentResponseDto>>(comments);
    }

    public async Task<IResult> GetTicketAuditTrailAsync(
        string ticketId,
        HttpContext httpContext,
        CancellationToken ct)
    {
        var (principal, ticket, errorResult) = await TicketScopeAndMappingHelpers.LoadAuthorizedTicketAsync(
            ticketId,
            httpContext,
            db,
            asNoTracking: true,
            ct).ConfigureAwait(false);
        if (errorResult is not null || principal is null || ticket is null)
        {
            return errorResult!;
        }

        bool restrictInternal = TicketScopeAndMappingHelpers.IsSiteRestrictedCommentCaller(principal);

        var comments = await db.TicketComments
            .AsNoTracking()
            .Where(c => c.TicketId == ticket.Id)
            .Select(c => new { c.Id, c.Visibility })
            .ToListAsync(ct)
            .ConfigureAwait(false);

        var visibleCommentIds = comments
            .Where(c => !restrictInternal || string.Equals(c.Visibility, "PUBLIC", StringComparison.OrdinalIgnoreCase))
            .Select(c => c.Id)
            .ToHashSet(StringComparer.Ordinal);

        var rawAuditEntries = await db.AuditLogEntries
            .AsNoTracking()
            .Where(e =>
                (e.EntityName == nameof(Ticket) && e.EntityId == ticket.Id)
                || (e.EntityName == nameof(TicketComment) && visibleCommentIds.Contains(e.EntityId)))
            .ToListAsync(ct)
            .ConfigureAwait(false);

        var ordered = rawAuditEntries
            .OrderByDescending(e => e.Timestamp)
            .ThenByDescending(e => e.VersionIndex)
            .Select(e => new TicketAuditEntryDto(
                Id: e.Id,
                EntityName: e.EntityName,
                EntityId: e.EntityId,
                Action: e.Action,
                Timestamp: e.Timestamp,
                UserId: e.UserId,
                ReasonForChange: e.ReasonForChange,
                VersionIndex: e.VersionIndex,
                ChangesJson: e.ChangesJson,
                PredecessorHash: e.PredecessorHash,
                BlockHash: e.BlockHash))
            .ToList();

        return TypedResults.Ok<IReadOnlyList<TicketAuditEntryDto>>(ordered);
    }
}
