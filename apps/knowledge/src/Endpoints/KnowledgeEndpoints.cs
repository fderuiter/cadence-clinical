using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Apps.Knowledge.Application;
using Cadence.Apps.Knowledge.Endpoints.Filters;
using Cadence.Security.Authentication;
using Cadence.Security.DependencyInjection;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Cadence.Apps.Knowledge.Endpoints;

/// <summary>
/// Minimal API endpoints for contextual SOP resolution, published SOP search, article retrieval,
/// controlled SOP authoring, 21 CFR Part 11 four-eyes approval and publication, version snapshot history,
/// audit trail inspection, and category taxonomy (PRD-KNB-001, PRD-KNB-002).
/// @req:PRD-KNB-001
/// @req:PRD-KNB-002
/// </summary>
public static class KnowledgeEndpoints
{
    public const string ApproveArticleSemanticAction = "knowledge.article.approve";
    public const string PublishArticleSemanticAction = "knowledge.article.publish";

    public static IEndpointRouteBuilder MapKnowledgeEndpoints(this IEndpointRouteBuilder app)
    {
        RouteGroupBuilder group = app.MapGroup("/api/v1/knowledge")
            .WithTags("Knowledge")
            .RequireTenantScope();

        group.MapGet("/contextual-help", ResolveContextualHelpAsync)
            .WithName("ResolveContextualHelp")
            .Produces<ContextualHelpResponseDto>(StatusCodes.Status200OK)
            .RequirePermission("knowledge:read");

        group.MapGet("/categories", ListCategoriesAsync)
            .WithName("ListKnowledgeCategories")
            .Produces<IReadOnlyList<KnowledgeCategoryDto>>(StatusCodes.Status200OK)
            .RequirePermission("knowledge:read");

        group.MapPost("/categories", CreateCategoryAsync)
            .WithName("CreateKnowledgeCategory")
            .Produces<KnowledgeCategoryDto>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .RequirePermission("knowledge:write")
            .AddEndpointFilter<KnowledgeChangeReasonFilter>();

        group.MapGet("/articles", ListArticlesAsync)
            .WithName("ListKnowledgeArticles")
            .Produces<IReadOnlyList<KnowledgeArticleDto>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .RequirePermission("knowledge:read");

        group.MapPost("/articles", CreateArticleAsync)
            .WithName("CreateKnowledgeArticle")
            .Produces<KnowledgeArticleDto>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .RequirePermission("knowledge:write")
            .AddEndpointFilter<KnowledgeChangeReasonFilter>();

        group.MapGet("/articles/{article_id}", GetArticleAsync)
            .WithName("GetKnowledgeArticle")
            .Produces<KnowledgeArticleDto>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequirePermission("knowledge:read");

        group.MapPut("/articles/{article_id}", UpdateArticleAsync)
            .WithName("UpdateKnowledgeArticle")
            .Produces<KnowledgeArticleDto>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .RequirePermission("knowledge:write")
            .AddEndpointFilter<KnowledgeChangeReasonFilter>();

        group.MapPost("/articles/{article_id}/submit-review", SubmitArticleReviewAsync)
            .WithName("SubmitKnowledgeArticleReview")
            .Produces<KnowledgeArticleDto>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .RequirePermission("knowledge:write")
            .AddEndpointFilter<KnowledgeChangeReasonFilter>();

        group.MapPost("/articles/{article_id}/reject", RejectArticleAsync)
            .WithName("RejectKnowledgeArticle")
            .Produces<KnowledgeArticleDto>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .RequirePermission("knowledge:approve")
            .AddEndpointFilter<KnowledgeChangeReasonFilter>();

        group.MapPost("/articles/{article_id}/approve", ApproveArticleAsync)
            .WithName("ApproveKnowledgeArticle")
            .Produces<KnowledgeArticleDto>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .RequirePermission("knowledge:approve")
            .RequireElectronicSignature(ApproveArticleSemanticAction, ApproveArticleActionFor)
            .AddEndpointFilter<KnowledgeChangeReasonFilter>();

        group.MapPost("/articles/{article_id}/publish", PublishArticleAsync)
            .WithName("PublishKnowledgeArticle")
            .Produces<KnowledgeArticleDto>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .RequirePermission("knowledge:publish")
            .RequireElectronicSignature(PublishArticleSemanticAction, PublishArticleActionFor)
            .AddEndpointFilter<KnowledgeChangeReasonFilter>();

        group.MapPost("/articles/{article_id}/transition", TransitionArticleAsync)
            .WithName("TransitionKnowledgeArticle")
            .Produces<KnowledgeArticleDto>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .RequirePermission("knowledge:write")
            .AddEndpointFilter<KnowledgeChangeReasonFilter>();

        group.MapGet("/articles/{article_id}/versions", ListArticleVersionsAsync)
            .WithName("ListKnowledgeArticleVersions")
            .Produces<IReadOnlyList<KnowledgeArticleVersionDto>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequirePermission("knowledge:read");

        group.MapGet("/articles/{article_id}/audit-log", GetArticleAuditLogAsync)
            .WithName("GetKnowledgeArticleAuditLog")
            .Produces<IReadOnlyList<KnowledgeArticleAuditEntryDto>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequirePermission("knowledge:read");

        return app;
    }

    public static string ApproveArticleAction(string articleId) =>
        $"/api/v1/knowledge/articles/{articleId}/approve";

    public static string PublishArticleAction(string articleId) =>
        $"/api/v1/knowledge/articles/{articleId}/publish";

    private static string ApproveArticleActionFor(HttpContext httpContext) =>
        ApproveArticleAction(httpContext.Request.RouteValues["article_id"]?.ToString() ?? string.Empty);

    private static string PublishArticleActionFor(HttpContext httpContext) =>
        PublishArticleAction(httpContext.Request.RouteValues["article_id"]?.ToString() ?? string.Empty);

    private static Task<IResult> ResolveContextualHelpAsync(
        [FromQuery(Name = "route")] string? route,
        [FromQuery(Name = "persona")] string? persona,
        HttpContext httpContext,
        [FromServices] IKnowledgeQueryService queryService,
        CancellationToken ct) =>
        queryService.ResolveContextualHelpAsync(route, persona, httpContext, ct);

    private static Task<IResult> ListCategoriesAsync(
        [FromQuery(Name = "persona")] string? persona,
        HttpContext httpContext,
        [FromServices] IKnowledgeQueryService queryService,
        CancellationToken ct) =>
        queryService.ListCategoriesAsync(persona, httpContext, ct);

    private static Task<IResult> CreateCategoryAsync(
        CreateKnowledgeCategoryRequestDto request,
        HttpContext httpContext,
        [FromServices] IKnowledgeAuthoringService authoringService,
        CancellationToken ct) =>
        authoringService.CreateCategoryAsync(request, httpContext, ct);

    private static Task<IResult> ListArticlesAsync(
        [FromQuery(Name = "status_filter")] string? statusFilter,
        [FromQuery(Name = "category_id")] string? categoryId,
        [FromQuery(Name = "q")] string? query,
        [FromQuery(Name = "persona")] string? persona,
        [FromQuery(Name = "study_id")] string? studyQuery,
        [FromQuery(Name = "site_id")] string? siteQuery,
        [FromQuery(Name = "study_scope")] string? studyScope,
        [FromQuery(Name = "site_scope")] string? siteScope,
        HttpContext httpContext,
        [FromServices] IKnowledgeQueryService queryService,
        CancellationToken ct) =>
        queryService.ListArticlesAsync(
            statusFilter,
            categoryId,
            query,
            persona,
            string.IsNullOrWhiteSpace(studyQuery) ? studyScope : studyQuery,
            string.IsNullOrWhiteSpace(siteQuery) ? siteScope : siteQuery,
            httpContext,
            ct);

    private static Task<IResult> CreateArticleAsync(
        CreateKnowledgeArticleRequestDto request,
        HttpContext httpContext,
        [FromServices] IKnowledgeAuthoringService authoringService,
        CancellationToken ct) =>
        authoringService.CreateArticleAsync(request, httpContext, ct);

    private static Task<IResult> GetArticleAsync(
        string article_id,
        HttpContext httpContext,
        [FromServices] IKnowledgeQueryService queryService,
        CancellationToken ct) =>
        queryService.GetArticleAsync(article_id, httpContext, ct);

    private static Task<IResult> UpdateArticleAsync(
        string article_id,
        UpdateKnowledgeArticleRequestDto request,
        HttpContext httpContext,
        [FromServices] IKnowledgeAuthoringService authoringService,
        CancellationToken ct) =>
        authoringService.UpdateArticleAsync(article_id, request, httpContext, ct);

    private static Task<IResult> SubmitArticleReviewAsync(
        string article_id,
        [FromBody(EmptyBodyBehavior = Microsoft.AspNetCore.Mvc.ModelBinding.EmptyBodyBehavior.Allow)] SubmitKnowledgeReviewRequestDto? request,
        HttpContext httpContext,
        [FromServices] IKnowledgeAuthoringService authoringService,
        CancellationToken ct) =>
        authoringService.SubmitReviewAsync(article_id, request, httpContext, ct);

    private static Task<IResult> RejectArticleAsync(
        string article_id,
        [FromBody(EmptyBodyBehavior = Microsoft.AspNetCore.Mvc.ModelBinding.EmptyBodyBehavior.Allow)] RejectKnowledgeArticleRequestDto? request,
        HttpContext httpContext,
        [FromServices] IKnowledgeAuthoringService authoringService,
        CancellationToken ct) =>
        authoringService.RejectArticleAsync(article_id, request, httpContext, ct);

    private static Task<IResult> ApproveArticleAsync(
        string article_id,
        [FromBody(EmptyBodyBehavior = Microsoft.AspNetCore.Mvc.ModelBinding.EmptyBodyBehavior.Allow)] ApproveKnowledgeArticleRequestDto? request,
        HttpContext httpContext,
        [FromServices] IKnowledgeAuthoringService authoringService,
        CancellationToken ct) =>
        authoringService.ApproveArticleAsync(article_id, request, httpContext, ct);

    private static Task<IResult> PublishArticleAsync(
        string article_id,
        [FromBody(EmptyBodyBehavior = Microsoft.AspNetCore.Mvc.ModelBinding.EmptyBodyBehavior.Allow)] PublishKnowledgeArticleRequestDto? request,
        HttpContext httpContext,
        [FromServices] IKnowledgeAuthoringService authoringService,
        CancellationToken ct) =>
        authoringService.PublishArticleAsync(article_id, request, httpContext, ct);

    private static Task<IResult> TransitionArticleAsync(
        string article_id,
        TransitionKnowledgeArticleRequestDto request,
        HttpContext httpContext,
        [FromServices] IKnowledgeAuthoringService authoringService,
        CancellationToken ct) =>
        authoringService.TransitionArticleAsync(article_id, request, httpContext, ct);

    private static Task<IResult> ListArticleVersionsAsync(
        string article_id,
        HttpContext httpContext,
        [FromServices] IKnowledgeQueryService queryService,
        CancellationToken ct) =>
        queryService.ListArticleVersionsAsync(article_id, httpContext, ct);

    private static Task<IResult> GetArticleAuditLogAsync(
        string article_id,
        HttpContext httpContext,
        [FromServices] IKnowledgeQueryService queryService,
        CancellationToken ct) =>
        queryService.GetArticleAuditLogAsync(article_id, httpContext, ct);
}
