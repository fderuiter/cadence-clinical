using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Security.Claims;
using System.Text.RegularExpressions;

using Cadence.Kernel.Explanations;
using Cadence.Kernel.References;
using Cadence.Security.Authentication;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Cadence.Security.Rbac;

public static partial class ClinicalScopeGuard
{
    public static bool ResolveStudyFilter(
        HttpContext? httpContext,
        string? requestedStudyId,
        out HashSet<string>? allowedStudies,
        out ProblemHttpResult? errorResult,
        string? code = null,
        bool requireVerifiedTenant = false)
    {
        if (requireVerifiedTenant && RequireVerifiedTenant(httpContext, code) is { } tenantDenied)
        {
            allowedStudies = [];
            errorResult = tenantDenied;
            return false;
        }

        var principal = ResolvePrincipal(httpContext);
        if (principal is null)
        {
            allowedStudies = [];
            errorResult = Forbidden(StudyAccessDeniedDetail, code: code);
            return false;
        }

        if (!string.IsNullOrWhiteSpace(requestedStudyId))
        {
            string trimmed = requestedStudyId.Trim();
            if (!StudyAccessEvaluator.CanAccessStudy(principal, trimmed))
            {
                allowedStudies = [];
                errorResult = Forbidden(
                    StudyAccessDeniedDetail,
                    code: code,
                    conditionCode: RbacExplanationBuilder.StudyScopeCondition,
                    targetKind: NodeKinds.Study,
                    targetIdentifier: trimmed);
                return false;
            }

            allowedStudies = new HashSet<string>([trimmed], StringComparer.Ordinal);
            errorResult = null;
            return true;
        }

        if (principal.AssignedStudies.Any(s => string.Equals(s.Trim(), StudyAccessEvaluator.AllStudies, StringComparison.Ordinal)))
        {
            allowedStudies = null;
            errorResult = null;
            return true;
        }

        var studies = principal.AssignedStudies
            .Select(s => s.Trim())
            .Where(s => s.Length > 0)
            .ToHashSet(StringComparer.Ordinal);

        if (studies.Count == 0)
        {
            allowedStudies = [];
            errorResult = Forbidden(StudyAccessDeniedDetail, code: code);
            return false;
        }

        allowedStudies = studies;
        errorResult = null;
        return true;
    }

    public static bool ResolveSiteFilter(
        HttpContext? httpContext,
        string? requestedSiteId,
        out HashSet<string>? allowedSites,
        out ProblemHttpResult? errorResult,
        string? code = null,
        bool requireVerifiedTenant = false)
    {
        if (requireVerifiedTenant && RequireVerifiedTenant(httpContext, code) is { } tenantDenied)
        {
            allowedSites = [];
            errorResult = tenantDenied;
            return false;
        }

        var principal = ResolvePrincipal(httpContext);
        if (principal is null)
        {
            allowedSites = [];
            errorResult = Forbidden(
                SiteAccessDeniedDetail,
                code: code,
                conditionCode: RbacExplanationBuilder.SiteScopeCondition);
            return false;
        }

        if (!string.IsNullOrWhiteSpace(requestedSiteId))
        {
            string trimmed = requestedSiteId.Trim();
            if (!SiteAccessEvaluator.CanAccessSite(principal, trimmed))
            {
                allowedSites = [];
                errorResult = Forbidden(
                    SiteAccessDeniedDetail,
                    code: code,
                    conditionCode: RbacExplanationBuilder.SiteScopeCondition,
                    targetKind: NodeKinds.StudySite,
                    targetIdentifier: trimmed);
                return false;
            }

            allowedSites = new HashSet<string>([trimmed], StringComparer.OrdinalIgnoreCase);
            errorResult = null;
            return true;
        }

        if (!IsSiteBound(principal))
        {
            allowedSites = null;
            errorResult = null;
            return true;
        }

        var sites = principal.AssignedSites
            .Select(s => s.Trim())
            .Where(s => s.Length > 0)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        if (sites.Count == 0)
        {
            allowedSites = [];
            errorResult = Forbidden(
                SiteAccessDeniedDetail,
                code: code,
                conditionCode: RbacExplanationBuilder.SiteScopeCondition);
            return false;
        }

        allowedSites = sites;
        errorResult = null;
        return true;
    }

    /// <summary>
    /// Resolves site scope and single-site pushdown for repository list endpoints: when <paramref name="requestedSiteId"/>
    /// is provided and authorized, <paramref name="effectiveSingleSiteId"/> is set to <paramref name="requestedSiteId"/>
    /// and <paramref name="allowedSites"/> is null; when omitted, <paramref name="allowedSites"/> holds the caller's
    /// case-insensitive site set and <paramref name="effectiveSingleSiteId"/> is populated when the caller has exactly one site.
    /// </summary>
    public static ProblemHttpResult? ResolveSingleSiteFilter(
        HttpContext? httpContext,
        string? requestedSiteId,
        out HashSet<string>? allowedSites,
        out string? effectiveSingleSiteId,
        string? code = null,
        bool requireVerifiedTenant = false)
    {
        if (!string.IsNullOrWhiteSpace(requestedSiteId))
        {
            allowedSites = null;
            effectiveSingleSiteId = requestedSiteId;
            return RequireSite(httpContext, requestedSiteId, code, requireVerifiedTenant);
        }

        if (ResolveSiteFilter(httpContext, null, out allowedSites, out var errorResult, code, requireVerifiedTenant))
        {
            effectiveSingleSiteId = allowedSites is { Count: 1 } ? allowedSites.First() : null;
            return null;
        }

        allowedSites = null;
        effectiveSingleSiteId = null;
        return errorResult;
    }

    public static bool RequireStudyAndResolveSiteFilter(
        HttpContext? httpContext,
        string? studyId,
        string? requestedSiteId,
        out HashSet<string>? allowedSites,
        out ProblemHttpResult? errorResult,
        string? code = null,
        bool requireVerifiedTenant = false)
    {
        if (RequireStudy(httpContext, studyId, code, requireVerifiedTenant) is { } studyDenied)
        {
            allowedSites = [];
            errorResult = studyDenied;
            return false;
        }

        return ResolveSiteFilter(httpContext, requestedSiteId, out allowedSites, out errorResult, code, requireVerifiedTenant);
    }

    public static ProblemHttpResult? RequireStudyAndResolveSingleSiteFilter(
        HttpContext? httpContext,
        string? studyId,
        string? requestedSiteId,
        out HashSet<string>? allowedSites,
        out string? effectiveSingleSiteId,
        string? code = null,
        bool requireVerifiedTenant = false)
    {
        allowedSites = null;
        effectiveSingleSiteId = requestedSiteId;

        if (RequireStudy(httpContext, studyId, code, requireVerifiedTenant) is { } studyDenied)
        {
            return studyDenied;
        }

        return ResolveSingleSiteFilter(httpContext, requestedSiteId, out allowedSites, out effectiveSingleSiteId, code, requireVerifiedTenant);
    }

    public static bool ResolveStudyAndSiteFilters(
        HttpContext? httpContext,
        string? requestedStudyId,
        string? requestedSiteId,
        out HashSet<string>? allowedStudies,
        out HashSet<string>? allowedSites,
        out ProblemHttpResult? errorResult,
        string? code = null,
        bool requireVerifiedTenant = false)
    {
        if (!ResolveStudyFilter(httpContext, requestedStudyId, out allowedStudies, out errorResult, code, requireVerifiedTenant))
        {
            allowedSites = [];
            return false;
        }

        return ResolveSiteFilter(httpContext, requestedSiteId, out allowedSites, out errorResult, code, requireVerifiedTenant);
    }

    public static ProblemHttpResult? ResolveStudyAndSingleSiteFilters(
        HttpContext? httpContext,
        string? requestedStudyId,
        string? requestedSiteId,
        out HashSet<string>? allowedStudies,
        out HashSet<string>? allowedSites,
        out string? effectiveSingleSiteId,
        string? code = null,
        bool requireVerifiedTenant = false)
    {
        allowedSites = null;
        effectiveSingleSiteId = requestedSiteId;

        if (!string.IsNullOrWhiteSpace(requestedStudyId))
        {
            allowedStudies = null;
            if (RequireStudy(httpContext, requestedStudyId, code, requireVerifiedTenant) is { } studyDenied)
            {
                return studyDenied;
            }
        }
        else if (!ResolveStudyFilter(httpContext, null, out allowedStudies, out var studyError, code, requireVerifiedTenant))
        {
            allowedStudies = null;
            return studyError;
        }

        return ResolveSingleSiteFilter(httpContext, requestedSiteId, out allowedSites, out effectiveSingleSiteId, code, requireVerifiedTenant);
    }

    public static IEnumerable<T> ApplyFilters<T>(
        IEnumerable<T> items,
        IReadOnlySet<string>? studyFilter,
        IReadOnlySet<string>? siteFilter,
        Func<T, string?> studySelector,
        Func<T, string?> siteSelector)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(studySelector);
        ArgumentNullException.ThrowIfNull(siteSelector);

        if (studyFilter is not null)
        {
            items = items.Where(item =>
                studySelector(item) is { } study
                && !string.IsNullOrWhiteSpace(study)
                && studyFilter.Contains(study.Trim()));
        }

        if (siteFilter is not null)
        {
            items = items.Where(item =>
                siteSelector(item) is { } site
                && !string.IsNullOrWhiteSpace(site)
                && siteFilter.Contains(site.Trim()));
        }

        return items;
    }

    /// <summary>
    /// Narrows <paramref name="query"/> to rows in the caller's assigned studies. Fails closed to an empty query
    /// when the caller is unauthenticated or has no study assignments, and leaves <paramref name="query"/> unchanged
    /// when the caller holds wildcard (<c>*</c>) study access.
    /// </summary>
    public static IQueryable<T> NarrowToStudyScope<T>(
        IQueryable<T> query,
        HttpContext? httpContext,
        Expression<Func<T, string?>> studySelector) =>
        NarrowToStudyScope(query, ResolvePrincipal(httpContext), studySelector);

    /// <summary>
    /// Narrows <paramref name="query"/> to rows in <paramref name="principal"/>'s assigned studies.
    /// </summary>
    public static IQueryable<T> NarrowToStudyScope<T>(
        IQueryable<T> query,
        Principal? principal,
        Expression<Func<T, string?>> studySelector)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(studySelector);

        if (principal is null)
        {
            return query.Where(_ => false);
        }

        if (principal.AssignedStudies.Any(s =>
                string.Equals(s.Trim(), StudyAccessEvaluator.AllStudies, StringComparison.Ordinal)))
        {
            return query;
        }

        var studies = principal.AssignedStudies
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToList();

        if (studies.Count == 0)
        {
            return query.Where(_ => false);
        }

        Expression<Func<List<string>>> captured = () => studies;
        var notNull = Expression.NotEqual(studySelector.Body, Expression.Constant(null, typeof(string)));
        var containsCall = Expression.Call(
            typeof(Enumerable),
            nameof(Enumerable.Contains),
            [typeof(string)],
            captured.Body,
            studySelector.Body);
        var predicate = Expression.Lambda<Func<T, bool>>(
            Expression.AndAlso(notNull, containsCall),
            studySelector.Parameters);

        return query.Where(predicate);
    }

    /// <summary>
    /// Narrows <paramref name="query"/> to rows in the caller's assigned studies and, when site-bound,
    /// case-insensitively to their assigned sites (plus study-wide unassigned-site rows when
    /// <paramref name="allowUnassignedSiteForScopedCaller"/> is <see langword="true"/>). Fails closed to an empty query
    /// when unassigned.
    /// </summary>
    public static IQueryable<T> NarrowToScope<T>(
        IQueryable<T> query,
        HttpContext? httpContext,
        Expression<Func<T, string?>> studySelector,
        Expression<Func<T, string?>> siteSelector,
        bool allowUnassignedSiteForScopedCaller = false) =>
        NarrowToScope(
            query,
            ResolvePrincipal(httpContext),
            studySelector,
            siteSelector,
            allowUnassignedSiteForScopedCaller);

    /// <summary>
    /// Narrows <paramref name="query"/> to rows in <paramref name="principal"/>'s assigned studies and,
    /// when site-bound, case-insensitively to their assigned sites (plus study-wide unassigned-site rows when
    /// <paramref name="allowUnassignedSiteForScopedCaller"/> is <see langword="true"/>).
    /// </summary>
    public static IQueryable<T> NarrowToScope<T>(
        IQueryable<T> query,
        Principal? principal,
        Expression<Func<T, string?>> studySelector,
        Expression<Func<T, string?>> siteSelector,
        bool allowUnassignedSiteForScopedCaller = false)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(studySelector);
        ArgumentNullException.ThrowIfNull(siteSelector);

        if (principal is null)
        {
            return query.Where(_ => false);
        }

        query = NarrowToStudyScope(query, principal, studySelector);

        if (!IsSiteBound(principal))
        {
            return query;
        }

        var upperSites = principal.AssignedSites
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s.Trim().ToUpper())
            .Distinct(StringComparer.Ordinal)
            .ToList();

        if (upperSites.Count == 0)
        {
            return query.Where(_ => false);
        }

        Expression<Func<List<string>>> captured = () => upperSites;
        var isNull = Expression.Equal(siteSelector.Body, Expression.Constant(null, typeof(string)));
        var notNull = Expression.NotEqual(siteSelector.Body, Expression.Constant(null, typeof(string)));
        var trimmed = Expression.Call(siteSelector.Body, StringTrimMethod);
        var uppered = Expression.Call(trimmed, StringToUpperMethod);
        var containsCall = Expression.Call(
            typeof(Enumerable),
            nameof(Enumerable.Contains),
            [typeof(string)],
            captured.Body,
            uppered);
        Expression body = Expression.AndAlso(notNull, containsCall);
        if (allowUnassignedSiteForScopedCaller)
        {
            var isEmpty = Expression.Equal(trimmed, Expression.Constant(string.Empty, typeof(string)));
            body = Expression.OrElse(isNull, Expression.OrElse(isEmpty, containsCall));
        }

        var predicate = Expression.Lambda<Func<T, bool>>(body, siteSelector.Parameters);

        return query.Where(predicate);
    }

    public static ProblemHttpResult Forbidden(
        string detail,
        string title = "Forbidden",
        string? code = null,
        string conditionCode = RbacExplanationBuilder.StudyScopeCondition,
        string? targetKind = null,
        string? targetIdentifier = null)
    {
        var extensions = new Dictionary<string, object?>
        {
            ["explanation"] = ProblemExplanation.From(
                RbacExplanationBuilder.ForScopeDenial(
                    detail,
                    ResolveScopeConditionCode(detail, title, conditionCode),
                    targetKind,
                    targetIdentifier)),
        };

        if (!string.IsNullOrWhiteSpace(code))
        {
            extensions["code"] = code;
        }

        return TypedResults.Problem(
            detail: detail,
            statusCode: StatusCodes.Status403Forbidden,
            title: title,
            extensions: extensions);
    }

    public static ProblemHttpResult OutsideStudy(
        string detail = OutsideStudyDeniedDetail,
        string? code = null,
        string? studyId = null) =>
        Forbidden(
            detail,
            OutsideStudyTitle,
            code,
            RbacExplanationBuilder.StudyScopeCondition,
            NodeKinds.Study,
            studyId);

    private static string ResolveScopeConditionCode(string detail, string title, string fallback)
    {
        if (string.Equals(detail, TenantAccessDeniedDetail, StringComparison.Ordinal))
        {
            return RbacExplanationBuilder.TenantScopeCondition;
        }

        if (string.Equals(detail, SiteAccessDeniedDetail, StringComparison.Ordinal)
            || string.Equals(title, "Outside your sites", StringComparison.Ordinal))
        {
            return RbacExplanationBuilder.SiteScopeCondition;
        }

        return fallback;
    }
}
