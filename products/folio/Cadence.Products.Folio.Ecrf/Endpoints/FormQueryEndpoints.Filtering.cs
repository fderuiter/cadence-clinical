using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Modules;
using Cadence.Products.Folio.Ecrf.Application;
using Cadence.Products.Folio.Ecrf.Domain;
using Cadence.Products.Folio.Ecrf.Infrastructure;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Products.Folio.Ecrf.Endpoints;

internal static partial class FormQueryEndpoints
{
    private static bool IsValueChanged(FormQueryState query, IReadOnlyDictionary<ObservationId, int> revisions) =>
        revisions.TryGetValue(query.ObservationId, out var currentRevision) && currentRevision > query.Revision;

    private static List<FormQueryState> FilterStates(
        List<FormQueryState> states,
        ParsedQueryFilters parsed,
        bool? escalated)
    {
        if (parsed.Status is null
            && parsed.OwnerRole is null
            && parsed.Origin is null
            && parsed.Priority is null
            && parsed.Assignee is null
            && escalated is null)
        {
            return states;
        }

        return [
            .. states.Where(s =>
                (parsed.Status is not { } status || s.Status == status)
                && (parsed.OwnerRole is not { } owner || s.OwnerRole == owner)
                && (parsed.Origin is not { } origin || s.Origin == origin)
                && (parsed.Priority is not { } priority || s.Priority == priority)
                && (parsed.Assignee is not { } assignee || MatchesAssigneeFilter(s.Assignee, assignee))
                && (escalated is not { } esc || (s.EscalatedAt is not null) == esc)),
        ];
    }

    private static async Task<List<FormQueryState>> ExcludeBlindedCandidatesAsync(
        List<FormQueryState> states,
        TenantId tenant,
        ICollectionInstanceRecords forms,
        IKernelReadAccess access,
        CancellationToken cancellationToken)
    {
        if (states.Count == 0)
        {
            return states;
        }

        var candidateFormIds = states
            .Select(static s => s.FormId)
            .Distinct()
            .ToList();
        var targetsById = await forms.FindQueryTargetsAsync(
            tenant,
            candidateFormIds,
            FrozenSet<EnrollmentId>.Empty,
            cancellationToken).ConfigureAwait(false);

        var blindedQueryIds = states
            .Where(s => targetsById.TryGetValue(s.FormId, out var target) && target.IsQueryBlinded(s.ItemId, s.ObservationId))
            .Select(static s => s.QueryId)
            .ToHashSet();
        if (blindedQueryIds.Count == 0)
        {
            return states;
        }

        var blindedEnrollmentIds = states
            .Where(s => blindedQueryIds.Contains(s.QueryId))
            .Select(static s => s.EnrollmentId)
            .Distinct()
            .ToList();
        var unblindedEnrollments = await access.CanUnblindManyAsync(
            tenant,
            blindedEnrollmentIds,
            cancellationToken).ConfigureAwait(false);

        return [
            .. states.Where(s =>
                !blindedQueryIds.Contains(s.QueryId)
                || unblindedEnrollments.Contains(s.EnrollmentId)),
        ];
    }

    private static bool MatchesSiteFilter(EnrollmentHeader header, string? rawSite)
    {
        if (string.IsNullOrWhiteSpace(rawSite))
        {
            return true;
        }

        var site = rawSite.Trim();
        return string.Equals(header.SiteCode, site, StringComparison.OrdinalIgnoreCase)
            || (header.StudySiteId is { } siteId && string.Equals(siteId.ToString("D"), site, StringComparison.OrdinalIgnoreCase));
    }

    private static bool MatchesParticipantFilter(EnrollmentId enrollmentId, EnrollmentHeader header, string? rawParticipant)
    {
        if (string.IsNullOrWhiteSpace(rawParticipant))
        {
            return true;
        }

        var participant = rawParticipant.Trim();
        return (header.SubjectCode is not null && header.SubjectCode.Contains(participant, StringComparison.OrdinalIgnoreCase))
            || string.Equals(enrollmentId.Value.ToString("D"), participant, StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryParseFilters(FormQueryListFilter filter, out ParsedQueryFilters parsed, out string? error)
    {
        FormQueryStatus? status = null;
        if (!string.IsNullOrWhiteSpace(filter.Status))
        {
            if (!Enum.TryParse<FormQueryStatus>(filter.Status.Trim(), ignoreCase: true, out var s) || !Enum.IsDefined(s))
            {
                parsed = default;
                error = $"'{filter.Status}' is not a query status: open, answered, closed or cancelled.";
                return false;
            }

            status = s;
        }

        if (!TryParseOwnerRole(filter.Owner, out var ownerRole))
        {
            parsed = default;
            error = $"'{filter.Owner}' is not an owner role: site, monitor or data_manager.";
            return false;
        }

        FormQueryOrigin? origin = null;
        if (!string.IsNullOrWhiteSpace(filter.Origin))
        {
            if (!Enum.TryParse<FormQueryOrigin>(filter.Origin.Trim(), ignoreCase: true, out var o) || !Enum.IsDefined(o))
            {
                parsed = default;
                error = $"'{filter.Origin}' is not a query origin: manual or system.";
                return false;
            }

            origin = o;
        }

        if (!TryParsePriority(filter.Priority, out var priority))
        {
            parsed = default;
            error = $"'{filter.Priority}' is not a query priority: low, normal or high.";
            return false;
        }

        string? assignee = null;
        if (!string.IsNullOrWhiteSpace(filter.Assignee))
        {
            var trimmedAssignee = filter.Assignee.Trim();
            if (trimmedAssignee.Length > FormQuery.AssigneeMaxLength)
            {
                parsed = default;
                error = $"assignee may be at most {FormQuery.AssigneeMaxLength} characters.";
                return false;
            }

            assignee = trimmedAssignee;
        }

        parsed = new ParsedQueryFilters(status, ownerRole, origin, priority, assignee);
        error = null;
        return true;
    }

    private static bool TryParseOwnerRole(string? raw, out FormQueryOwnerRole? role)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            role = null;
            return true;
        }

        var normalized = raw.Trim().Replace("_", string.Empty, StringComparison.Ordinal).Replace("-", string.Empty, StringComparison.Ordinal);
        if (Enum.TryParse<FormQueryOwnerRole>(normalized, ignoreCase: true, out var parsed) && Enum.IsDefined(parsed))
        {
            role = parsed;
            return true;
        }

        role = null;
        return false;
    }

    private static bool TryParsePriority(string? raw, out FormQueryPriority? priority)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            priority = null;
            return true;
        }

        if (Enum.TryParse<FormQueryPriority>(raw.Trim(), ignoreCase: true, out var parsed) && Enum.IsDefined(parsed))
        {
            priority = parsed;
            return true;
        }

        priority = null;
        return false;
    }

    private static async Task<List<FormQuery>> ReadAsync(
        IModuleTenantContextFactory<ExecutionModuleDbContext> contexts,
        TenantId tenant,
        System.Linq.Expressions.Expression<Func<FormQuery, bool>> filter,
        bool includePeriods,
        CancellationToken cancellationToken)
    {
        await using var db = contexts.Create(tenant);
        IQueryable<FormQuery> query = includePeriods
            ? db.FormQueries.AsNoTracking()
            : db.FormQueries.AsNoTracking()
                .IgnoreAutoIncludes()
                .Include(q => q.MessageRecords);
        return await query
            .Where(filter)
            .OrderBy(q => q.CreatedAt)
            .ThenBy(q => q.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    private static async Task<List<FormQuery>> ReadCurrentAsync(
        IModuleTenantContextFactory<ExecutionModuleDbContext> contexts,
        TenantId tenant,
        System.Linq.Expressions.Expression<Func<FormQuery, bool>> scopeFilter,
        ParsedQueryFilters parsed,
        bool? escalated,
        CancellationToken cancellationToken)
    {
        await using var db = contexts.Create(tenant);
        var baseQuery = db.FormQueries.AsNoTracking()
            .IgnoreAutoIncludes()
            .Include(q => q.MessageRecords)
            .Where(scopeFilter);
        return await ApplyCurrentStateFilters(baseQuery, parsed, escalated)
            .OrderBy(q => q.CreatedAt)
            .ThenBy(q => q.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    private static async Task<List<FormQuery>> ReadCurrentPageAsync(
        IModuleTenantContextFactory<ExecutionModuleDbContext> contexts,
        TenantId tenant,
        System.Linq.Expressions.Expression<Func<FormQuery, bool>> scopeFilter,
        ParsedQueryFilters parsed,
        bool? escalated,
        int offset,
        int limit,
        CancellationToken cancellationToken)
    {
        await using var db = contexts.Create(tenant);
        var baseQuery = db.FormQueries.AsNoTracking()
            .IgnoreAutoIncludes()
            .Include(q => q.MessageRecords)
            .Where(scopeFilter);
        return await ApplyCurrentStateFilters(baseQuery, parsed, escalated)
            .OrderBy(q => q.CreatedAt)
            .ThenBy(q => q.Id)
            .Skip(offset)
            .Take(limit)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    private static IQueryable<FormQuery> ApplyCurrentStateFilters(
        IQueryable<FormQuery> query,
        ParsedQueryFilters parsed,
        bool? escalated)
    {
        if (parsed.Status is { } status)
        {
            query = query.Where(q => q.Status == status);
        }

        if (parsed.OwnerRole is { } ownerRole)
        {
            query = query.Where(q => q.OwnerRole == ownerRole);
        }

        if (parsed.Origin is { } origin)
        {
            query = query.Where(q => q.Origin == origin);
        }

        if (parsed.Priority is { } priority)
        {
            query = query.Where(q => q.Priority == priority);
        }

        if (escalated is true)
        {
            query = query.Where(q => q.EscalatedAt != null);
        }
        else if (escalated is false)
        {
            query = query.Where(q => q.EscalatedAt == null);
        }

        if (parsed.Assignee is { } assignee)
        {
            var lower = assignee.ToLowerInvariant();
            var prefixedLower = lower.StartsWith("u:", StringComparison.Ordinal) ? lower : "u:" + lower;
            var unprefixedLower = lower.StartsWith("u:", StringComparison.Ordinal) ? lower[2..] : lower;
            query = query.Where(q => q.Assignee != null
                && (q.Assignee.ToLower() == lower
                    || q.Assignee.ToLower() == prefixedLower
                    || q.Assignee.ToLower() == unprefixedLower));
        }

        return query;
    }

    private static bool MatchesAssigneeFilter(string? queryAssignee, string filterAssignee)
    {
        if (string.IsNullOrWhiteSpace(queryAssignee))
        {
            return false;
        }

        if (string.Equals(queryAssignee, filterAssignee, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var normalizedQuery = queryAssignee.StartsWith("u:", StringComparison.OrdinalIgnoreCase) ? queryAssignee[2..] : queryAssignee;
        var normalizedFilter = filterAssignee.StartsWith("u:", StringComparison.OrdinalIgnoreCase) ? filterAssignee[2..] : filterAssignee;
        return string.Equals(normalizedQuery, normalizedFilter, StringComparison.OrdinalIgnoreCase);
    }
}
