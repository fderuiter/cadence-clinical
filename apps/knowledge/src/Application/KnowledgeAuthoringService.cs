using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Apps.Knowledge.Domain;
using Cadence.Apps.Knowledge.Endpoints;
using Cadence.Apps.Knowledge.Infrastructure;
using Cadence.Apps.Knowledge.Infrastructure.Persistence;
using Cadence.Database;
using Cadence.Database.Concurrency;
using Cadence.Kernel.Time;
using Cadence.Security.Authentication;
using Cadence.Security.Rbac;

using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace Cadence.Apps.Knowledge.Application;

public interface IKnowledgeAuthoringService
{
    Task<IResult> CreateCategoryAsync(
        CreateKnowledgeCategoryRequestDto request,
        HttpContext httpContext,
        CancellationToken ct);

    Task<IResult> CreateArticleAsync(
        CreateKnowledgeArticleRequestDto request,
        HttpContext httpContext,
        CancellationToken ct);

    Task<IResult> UpdateArticleAsync(
        string articleId,
        UpdateKnowledgeArticleRequestDto request,
        HttpContext httpContext,
        CancellationToken ct);

    Task<IResult> SubmitReviewAsync(
        string articleId,
        SubmitKnowledgeReviewRequestDto? request,
        HttpContext httpContext,
        CancellationToken ct);

    Task<IResult> RejectArticleAsync(
        string articleId,
        RejectKnowledgeArticleRequestDto? request,
        HttpContext httpContext,
        CancellationToken ct);

    Task<IResult> ApproveArticleAsync(
        string articleId,
        ApproveKnowledgeArticleRequestDto? request,
        HttpContext httpContext,
        CancellationToken ct);

    Task<IResult> PublishArticleAsync(
        string articleId,
        PublishKnowledgeArticleRequestDto? request,
        HttpContext httpContext,
        CancellationToken ct);

    Task<IResult> TransitionArticleAsync(
        string articleId,
        TransitionKnowledgeArticleRequestDto request,
        HttpContext httpContext,
        CancellationToken ct);
}

public sealed partial class KnowledgeAuthoringService(
    KnowledgeDbContext db,
    IKnowledgeUnitOfWork unitOfWork,
    IKnowledgeKernelTrustClient kernelTrustClient,
    IClock clock) : IKnowledgeAuthoringService
{
    private static readonly string[] DefaultPersonaVisibility =
    [
        "super_admin",
        "sponsor_designer",
        "site_crc",
        "site_investigator",
        "cra_monitor",
        "data_manager",
        "safety_officer",
        "auditor",
    ];

    private static readonly HashSet<string> EditableStatuses = new(StringComparer.OrdinalIgnoreCase)
    {
        "DRAFT",
        "REJECTED",
        "PUBLISHED",
    };

    private static readonly HashSet<string> AllowedManualTransitions = new(StringComparer.OrdinalIgnoreCase)
    {
        "ARCHIVED",
        "DRAFT",
    };

    [GeneratedRegex("[^a-z0-9]+")]
    private static partial Regex NonSlugCharsRegex();

    public async Task<IResult> CreateCategoryAsync(
        CreateKnowledgeCategoryRequestDto request,
        HttpContext httpContext,
        CancellationToken ct)
    {
        await KnowledgeCatalogSeeder.EnsureSeededAsync(db, clock, ct).ConfigureAwait(false);

        if (!TryResolveCallerAndReason(httpContext, out _, out string actorId, out string changeReason, out var denied))
        {
            return denied!;
        }

        string name = (request.Name ?? string.Empty).Trim();
        if (name.Length == 0 || name.Length > 255)
        {
            return Results.Problem(
                title: "Invalid category name",
                detail: "Category 'name' is required and must not exceed 255 characters.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        string slug = Slugify(string.IsNullOrWhiteSpace(request.Slug) ? name : request.Slug);
        if (slug.Length == 0 || slug.Length > 255)
        {
            return Results.Problem(
                title: "Invalid category slug",
                detail: "Category 'slug' must resolve to a non-empty identifier (up to 255 characters).",
                statusCode: StatusCodes.Status400BadRequest);
        }

        bool duplicate = await db.KnowledgeCategories
            .AsNoTracking()
            .AnyAsync(c => c.Name == name || c.Slug == slug, ct)
            .ConfigureAwait(false);
        if (duplicate)
        {
            return Results.Problem(
                title: "Duplicate category",
                detail: $"A knowledge category with name '{name}' or slug '{slug}' already exists in this workspace.",
                statusCode: StatusCodes.Status409Conflict);
        }

        string? parentId = NormalizeOptional(request.ParentId);
        if (parentId is not null)
        {
            bool parentExists = await db.KnowledgeCategories
                .AsNoTracking()
                .AnyAsync(c => !c.IsDeleted && c.Id == parentId, ct)
                .ConfigureAwait(false);
            if (!parentExists)
            {
                return Results.Problem(
                    title: "Parent category not found",
                    detail: $"Parent category '{parentId}' was not found.",
                    statusCode: StatusCodes.Status404NotFound);
            }
        }

        IReadOnlyList<string> personas = request.PersonaVisibility is { Count: > 0 }
            ? request.PersonaVisibility.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList()
            : DefaultPersonaVisibility;

        DateTimeOffset now = clock.UtcNow;
        var category = new KnowledgeCategory
        {
            Id = Guid.NewGuid().ToString("D"),
            Name = name,
            Slug = slug,
            Description = NormalizeOptional(request.Description),
            ParentId = parentId,
            PersonaVisibility = JsonSerializer.Serialize(personas),
            IsDeleted = false,
            CreatedAt = now,
            CreatedBy = actorId,
            ReasonForChange = changeReason,
            VersionIndex = 1,
        };

        db.KnowledgeCategories.Add(category);
        AuditActions.Record(db, new AuditAction(
            EntityName: nameof(KnowledgeCategory),
            EntityId: category.Id,
            Action: "KNOWLEDGE_CATEGORY_CREATED",
            UserId: actorId,
            ReasonForChange: changeReason,
            ChangesJson: JsonSerializer.Serialize(new
            {
                name = category.Name,
                slug = category.Slug,
                parent_id = category.ParentId,
                persona_visibility = personas,
            })));
        await unitOfWork.CommitAsync(ct).ConfigureAwait(false);

        var dto = new KnowledgeCategoryDto(
            category.Id,
            category.Name,
            category.Slug,
            category.Description,
            category.ParentId,
            personas,
            category.IsDeleted,
            category.CreatedAt,
            category.CreatedBy);

        return TypedResults.Created($"/api/v1/knowledge/categories/{category.Id}", dto);
    }

    public async Task<IResult> CreateArticleAsync(
        CreateKnowledgeArticleRequestDto request,
        HttpContext httpContext,
        CancellationToken ct)
    {
        await KnowledgeCatalogSeeder.EnsureSeededAsync(db, clock, ct).ConfigureAwait(false);

        if (!TryResolveCallerAndReason(httpContext, out _, out string actorId, out string changeReason, out var denied))
        {
            return denied!;
        }

        string title = (request.Title ?? string.Empty).Trim();
        if (title.Length == 0 || title.Length > 500)
        {
            return Results.Problem(
                title: "Invalid SOP title",
                detail: "SOP 'title' is required and must not exceed 500 characters.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        string categoryId = (request.CategoryId ?? string.Empty).Trim();
        var category = await db.KnowledgeCategories
            .AsNoTracking()
            .FirstOrDefaultAsync(c => !c.IsDeleted && c.Id == categoryId, ct)
            .ConfigureAwait(false);
        if (category is null)
        {
            return Results.Problem(
                title: "Knowledge category not found",
                detail: $"Category '{categoryId}' does not exist.",
                statusCode: StatusCodes.Status404NotFound);
        }

        string bodyMarkdown = (request.BodyMarkdown ?? string.Empty).Trim();
        if (bodyMarkdown.Length == 0)
        {
            return Results.Problem(
                title: "Invalid SOP content",
                detail: "SOP 'body_markdown' is required.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        string slug = Slugify(string.IsNullOrWhiteSpace(request.Slug) ? title : request.Slug);
        if (slug.Length == 0 || slug.Length > 255)
        {
            return Results.Problem(
                title: "Invalid SOP slug",
                detail: "SOP 'slug' must resolve to a non-empty identifier (up to 255 characters).",
                statusCode: StatusCodes.Status400BadRequest);
        }

        bool slugExists = await db.KnowledgeArticles
            .AsNoTracking()
            .AnyAsync(a => a.Slug == slug, ct)
            .ConfigureAwait(false);
        if (slugExists)
        {
            return Results.Problem(
                title: "Duplicate SOP slug",
                detail: $"An SOP with slug '{slug}' already exists in this workspace.",
                statusCode: StatusCodes.Status409Conflict);
        }

        var (studyCode, siteCode, curriculum, scopeError) = await ValidateAndResolveSopScopeAsync(
            request.StudyScope,
            request.SiteScope,
            request.CurriculumId,
            httpContext,
            ct).ConfigureAwait(false);
        if (scopeError is not null)
        {
            return scopeError;
        }

        string versionLabel = string.IsNullOrWhiteSpace(request.VersionLabel)
            ? "1.0"
            : request.VersionLabel.Trim();
        if (versionLabel.Length > 50)
        {
            return Results.Problem(
                title: "Invalid version label",
                detail: "SOP 'version_label' must not exceed 50 characters.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        DateTimeOffset now = clock.UtcNow;
        string articleId = Guid.NewGuid().ToString("D");
        string? tagsJson = SerializeTags(request.Tags);
        string compiledHtml = SopHtmlCompiler.EnsureCompiledHtml(bodyMarkdown, request.BodyHtml) ?? string.Empty;

        var article = new KnowledgeArticle
        {
            Id = articleId,
            Slug = slug,
            Title = title,
            CategoryId = category.Id,
            Status = "DRAFT",
            VersionIndex = 1,
            VersionLabel = versionLabel,
            CurrentPublishedVersionId = null,
            Tags = tagsJson,
            AuthorUserId = actorId,
            LastEditedBy = actorId,
            ApprovedBy = null,
            StudyCode = studyCode,
            SiteCode = siteCode,
            CurriculumId = curriculum?.Id,
            IsDeleted = false,
            CreatedAt = now,
            UpdatedAt = now,
            CreatedBy = actorId,
            ReasonForChange = changeReason,
        };

        var version = new KnowledgeArticleVersion
        {
            Id = Guid.NewGuid().ToString("D"),
            ArticleId = articleId,
            VersionIndex = 1,
            VersionLabel = versionLabel,
            StatusAtSnapshot = "DRAFT",
            BodyMarkdown = bodyMarkdown,
            BodyHtml = compiledHtml,
            IsLocked = false,
            CreatedAt = now,
            CreatedBy = actorId,
            ReasonForChange = changeReason,
        };

        db.KnowledgeArticles.Add(article);
        db.KnowledgeArticleVersions.Add(version);
        AuditActions.Record(db, new AuditAction(
            EntityName: nameof(KnowledgeArticle),
            EntityId: article.Id,
            Action: "SOP_DRAFT_CREATED",
            UserId: actorId,
            ReasonForChange: changeReason,
            ChangesJson: JsonSerializer.Serialize(new
            {
                slug = article.Slug,
                title = article.Title,
                status = article.Status,
                version_index = article.VersionIndex,
                version_label = article.VersionLabel,
                study_scope = article.StudyCode,
                site_scope = article.SiteCode,
                curriculum_id = article.CurriculumId,
            })));
        await unitOfWork.CommitAsync(ct).ConfigureAwait(false);

        return TypedResults.Created(
            $"/api/v1/knowledge/articles/{article.Id}",
            KnowledgeDtoMapper.ToArticleDto(article, category.Name, version, curriculum?.Title));
    }

    public async Task<IResult> UpdateArticleAsync(
        string articleId,
        UpdateKnowledgeArticleRequestDto request,
        HttpContext httpContext,
        CancellationToken ct)
    {
        if (!TryResolveCallerAndReason(httpContext, out _, out string actorId, out string changeReason, out var denied))
        {
            return denied!;
        }

        var (article, category, latestVersion, loadError) = await LoadEditableArticleAsync(articleId, httpContext, ct).ConfigureAwait(false);
        if (loadError is not null || article is null || latestVersion is null)
        {
            return loadError!;
        }

        if (!EditableStatuses.Contains(article.Status))
        {
            return Results.Problem(
                title: "SOP status prevents direct draft editing",
                detail: $"SOPs in status '{article.Status}' cannot be edited directly. Return the SOP to DRAFT or REJECTED before amending content.",
                statusCode: StatusCodes.Status409Conflict);
        }

        StandaloneConcurrencyTokenInterceptor.EnforceExpectedVersion(
            db,
            article,
            request.ExpectedVersionIndex,
            httpContext);

        string nextTitle = request.Title is null ? article.Title : request.Title.Trim();
        if (nextTitle.Length == 0 || nextTitle.Length > 500)
        {
            return Results.Problem(
                title: "Invalid SOP title",
                detail: "SOP 'title' must remain non-empty and not exceed 500 characters.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        KnowledgeCategory? nextCategory = category;
        string nextCategoryId = string.IsNullOrWhiteSpace(request.CategoryId) ? article.CategoryId : request.CategoryId.Trim();
        if (!string.Equals(nextCategoryId, article.CategoryId, StringComparison.Ordinal))
        {
            nextCategory = await db.KnowledgeCategories
                .AsNoTracking()
                .FirstOrDefaultAsync(c => !c.IsDeleted && c.Id == nextCategoryId, ct)
                .ConfigureAwait(false);
            if (nextCategory is null)
            {
                return Results.Problem(
                    title: "Knowledge category not found",
                    detail: $"Category '{nextCategoryId}' does not exist.",
                    statusCode: StatusCodes.Status404NotFound);
            }
        }

        string nextMarkdown = request.BodyMarkdown is null ? latestVersion.BodyMarkdown : request.BodyMarkdown.Trim();
        if (nextMarkdown.Length == 0)
        {
            return Results.Problem(
                title: "Invalid SOP content",
                detail: "SOP 'body_markdown' must remain non-empty.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        string? requestedStudy = request.StudyScope is not null ? request.StudyScope : article.StudyCode;
        string? requestedSite = request.SiteScope is not null ? request.SiteScope : article.SiteCode;
        string? requestedCurriculum = request.CurriculumId is not null ? request.CurriculumId : article.CurriculumId;

        var (studyCode, siteCode, curriculum, scopeError) = await ValidateAndResolveSopScopeAsync(
            requestedStudy,
            requestedSite,
            requestedCurriculum,
            httpContext,
            ct).ConfigureAwait(false);
        if (scopeError is not null)
        {
            return scopeError;
        }

        int nextVersionIndex = await GetNextVersionIndexAsync(article.Id, article.VersionIndex, ct).ConfigureAwait(false);
        string nextVersionLabel;
        if (!string.IsNullOrWhiteSpace(request.VersionLabel))
        {
            nextVersionLabel = request.VersionLabel.Trim();
        }
        else if (string.Equals(article.Status, "PUBLISHED", StringComparison.OrdinalIgnoreCase))
        {
            nextVersionLabel = IncrementMinorVersionLabel(article.VersionLabel);
        }
        else
        {
            nextVersionLabel = article.VersionLabel;
        }

        DateTimeOffset now = clock.UtcNow;
        string compiledHtml = SopHtmlCompiler.EnsureCompiledHtml(nextMarkdown, request.BodyHtml) ?? string.Empty;

        var newVersion = new KnowledgeArticleVersion
        {
            Id = Guid.NewGuid().ToString("D"),
            ArticleId = article.Id,
            VersionIndex = nextVersionIndex,
            VersionLabel = nextVersionLabel,
            StatusAtSnapshot = "DRAFT",
            BodyMarkdown = nextMarkdown,
            BodyHtml = compiledHtml,
            IsLocked = false,
            CreatedAt = now,
            CreatedBy = actorId,
            ReasonForChange = changeReason,
        };

        string previousStatus = article.Status;
        article.Title = nextTitle;
        article.CategoryId = nextCategoryId;
        if (request.Tags is not null)
        {
            article.Tags = SerializeTags(request.Tags);
        }

        article.StudyCode = studyCode;
        article.SiteCode = siteCode;
        article.CurriculumId = curriculum?.Id;
        article.Status = "DRAFT";
        article.ApprovedBy = null;
        article.LastEditedBy = actorId;
        article.VersionIndex = nextVersionIndex;
        article.VersionLabel = nextVersionLabel;
        article.UpdatedAt = now;
        article.ReasonForChange = changeReason;

        db.KnowledgeArticleVersions.Add(newVersion);
        AuditActions.Record(db, new AuditAction(
            EntityName: nameof(KnowledgeArticle),
            EntityId: article.Id,
            Action: "SOP_DRAFT_UPDATED",
            UserId: actorId,
            ReasonForChange: changeReason,
            ChangesJson: JsonSerializer.Serialize(new
            {
                previous_status = previousStatus,
                status = article.Status,
                version_index = nextVersionIndex,
                version_label = nextVersionLabel,
                study_scope = article.StudyCode,
                site_scope = article.SiteCode,
                curriculum_id = article.CurriculumId,
            })));
        await unitOfWork.CommitAsync(ct).ConfigureAwait(false);

        return TypedResults.Ok(KnowledgeDtoMapper.ToArticleDto(article, nextCategory?.Name, newVersion, curriculum?.Title));
    }

    public async Task<IResult> SubmitReviewAsync(
        string articleId,
        SubmitKnowledgeReviewRequestDto? request,
        HttpContext httpContext,
        CancellationToken ct)
    {
        if (!TryResolveCallerAndReason(httpContext, out _, out string actorId, out string changeReason, out var denied))
        {
            return denied!;
        }

        var (article, category, latestVersion, loadError) = await LoadEditableArticleAsync(articleId, httpContext, ct).ConfigureAwait(false);
        if (loadError is not null || article is null || latestVersion is null)
        {
            return loadError!;
        }

        if (!string.Equals(article.Status, "DRAFT", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(article.Status, "REJECTED", StringComparison.OrdinalIgnoreCase))
        {
            return Results.Problem(
                title: "SOP not eligible for review submission",
                detail: $"Only DRAFT or REJECTED SOPs may be submitted for QA review (current status: '{article.Status}').",
                statusCode: StatusCodes.Status409Conflict);
        }

        StandaloneConcurrencyTokenInterceptor.EnforceExpectedVersion(
            db,
            article,
            request?.ExpectedVersionIndex,
            httpContext);

        int nextVersionIndex = await GetNextVersionIndexAsync(article.Id, article.VersionIndex, ct).ConfigureAwait(false);
        DateTimeOffset now = clock.UtcNow;

        var reviewSnapshot = CreateImmutableSnapshot(
            article,
            latestVersion,
            nextVersionIndex,
            statusAtSnapshot: "IN_REVIEW",
            isLocked: false,
            actorId,
            changeReason,
            now);

        string previousStatus = article.Status;
        article.Status = "IN_REVIEW";
        article.ApprovedBy = null;
        article.LastEditedBy = actorId;
        article.VersionIndex = nextVersionIndex;
        article.UpdatedAt = now;
        article.ReasonForChange = changeReason;

        db.KnowledgeArticleVersions.Add(reviewSnapshot);
        AuditActions.Record(db, new AuditAction(
            EntityName: nameof(KnowledgeArticle),
            EntityId: article.Id,
            Action: "SOP_SUBMITTED_FOR_REVIEW",
            UserId: actorId,
            ReasonForChange: changeReason,
            ChangesJson: JsonSerializer.Serialize(new
            {
                previous_status = previousStatus,
                status = article.Status,
                version_index = nextVersionIndex,
                version_label = article.VersionLabel,
            })));
        await unitOfWork.CommitAsync(ct).ConfigureAwait(false);

        string? curriculumTitle = await ResolveCurriculumTitleAsync(article.CurriculumId, ct).ConfigureAwait(false);
        return TypedResults.Ok(KnowledgeDtoMapper.ToArticleDto(article, category?.Name, reviewSnapshot, curriculumTitle));
    }

    public async Task<IResult> RejectArticleAsync(
        string articleId,
        RejectKnowledgeArticleRequestDto? request,
        HttpContext httpContext,
        CancellationToken ct)
    {
        if (!TryResolveCallerAndReason(httpContext, out _, out string actorId, out string changeReason, out var denied))
        {
            return denied!;
        }

        var (article, category, latestVersion, loadError) = await LoadEditableArticleAsync(articleId, httpContext, ct).ConfigureAwait(false);
        if (loadError is not null || article is null || latestVersion is null)
        {
            return loadError!;
        }

        if (!string.Equals(article.Status, "IN_REVIEW", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(article.Status, "APPROVED", StringComparison.OrdinalIgnoreCase))
        {
            return Results.Problem(
                title: "SOP not eligible for rejection",
                detail: $"Only IN_REVIEW or APPROVED SOPs may be rejected back to authoring (current status: '{article.Status}').",
                statusCode: StatusCodes.Status409Conflict);
        }

        StandaloneConcurrencyTokenInterceptor.EnforceExpectedVersion(
            db,
            article,
            request?.ExpectedVersionIndex,
            httpContext);

        int nextVersionIndex = await GetNextVersionIndexAsync(article.Id, article.VersionIndex, ct).ConfigureAwait(false);
        DateTimeOffset now = clock.UtcNow;

        var rejectedSnapshot = CreateImmutableSnapshot(
            article,
            latestVersion,
            nextVersionIndex,
            statusAtSnapshot: "REJECTED",
            isLocked: false,
            actorId,
            changeReason,
            now);

        string previousStatus = article.Status;
        article.Status = "REJECTED";
        article.ApprovedBy = null;
        article.VersionIndex = nextVersionIndex;
        article.UpdatedAt = now;
        article.ReasonForChange = changeReason;

        db.KnowledgeArticleVersions.Add(rejectedSnapshot);
        AuditActions.Record(db, new AuditAction(
            EntityName: nameof(KnowledgeArticle),
            EntityId: article.Id,
            Action: "SOP_REVIEW_REJECTED",
            UserId: actorId,
            ReasonForChange: changeReason,
            ChangesJson: JsonSerializer.Serialize(new
            {
                previous_status = previousStatus,
                status = article.Status,
                version_index = nextVersionIndex,
                version_label = article.VersionLabel,
            })));
        await unitOfWork.CommitAsync(ct).ConfigureAwait(false);

        string? curriculumTitle = await ResolveCurriculumTitleAsync(article.CurriculumId, ct).ConfigureAwait(false);
        return TypedResults.Ok(KnowledgeDtoMapper.ToArticleDto(article, category?.Name, rejectedSnapshot, curriculumTitle));
    }

    public async Task<IResult> ApproveArticleAsync(
        string articleId,
        ApproveKnowledgeArticleRequestDto? request,
        HttpContext httpContext,
        CancellationToken ct)
    {
        if (!TryResolveCallerAndReason(httpContext, out _, out string actorId, out string changeReason, out var denied))
        {
            return denied!;
        }

        var (article, category, latestVersion, loadError) = await LoadEditableArticleAsync(articleId, httpContext, ct).ConfigureAwait(false);
        if (loadError is not null || article is null || latestVersion is null)
        {
            return loadError!;
        }

        if (!string.Equals(article.Status, "IN_REVIEW", StringComparison.OrdinalIgnoreCase))
        {
            return Results.Problem(
                title: "SOP not eligible for QA approval",
                detail: $"Only IN_REVIEW SOPs may be approved (current status: '{article.Status}').",
                statusCode: StatusCodes.Status409Conflict);
        }

        if (EnforceFourEyesSeparation(actorId, article) is { } fourEyesViolation)
        {
            return fourEyesViolation;
        }

        string signatureMeaning = string.IsNullOrWhiteSpace(request?.SignatureMeaning)
            ? "Approved under 21 CFR Part 11 QA review"
            : request.SignatureMeaning.Trim();
        if (signatureMeaning.Length > 255)
        {
            return Results.Problem(
                title: "Invalid signature meaning",
                detail: "'signature_meaning' must not exceed 255 characters.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        StandaloneConcurrencyTokenInterceptor.EnforceExpectedVersion(
            db,
            article,
            request?.ExpectedVersionIndex,
            httpContext);

        int nextVersionIndex = await GetNextVersionIndexAsync(article.Id, article.VersionIndex, ct).ConfigureAwait(false);
        DateTimeOffset now = clock.UtcNow;
        string sigTokenId = httpContext.VerifiedSigToken()?.Id ?? string.Empty;

        var approvedSnapshot = CreateImmutableSnapshot(
            article,
            latestVersion,
            nextVersionIndex,
            statusAtSnapshot: "APPROVED",
            isLocked: true,
            actorId,
            changeReason,
            now);

        string previousStatus = article.Status;
        article.Status = "APPROVED";
        article.ApprovedBy = actorId;
        article.VersionIndex = nextVersionIndex;
        article.UpdatedAt = now;
        article.ReasonForChange = changeReason;

        db.KnowledgeArticleVersions.Add(approvedSnapshot);
        AuditActions.Record(db, new AuditAction(
            EntityName: nameof(KnowledgeArticle),
            EntityId: article.Id,
            Action: "SOP_APPROVED",
            UserId: actorId,
            ReasonForChange: changeReason,
            ChangesJson: JsonSerializer.Serialize(new
            {
                previous_status = previousStatus,
                status = article.Status,
                approved_by = actorId,
                author_user_id = article.AuthorUserId,
                last_edited_by = article.LastEditedBy,
                signature_meaning = signatureMeaning,
                signature_token_jti = sigTokenId,
                version_index = nextVersionIndex,
                version_label = article.VersionLabel,
            })));
        await unitOfWork.CommitAsync(ct).ConfigureAwait(false);

        string? curriculumTitle = await ResolveCurriculumTitleAsync(article.CurriculumId, ct).ConfigureAwait(false);
        return TypedResults.Ok(KnowledgeDtoMapper.ToArticleDto(article, category?.Name, approvedSnapshot, curriculumTitle));
    }

    public async Task<IResult> PublishArticleAsync(
        string articleId,
        PublishKnowledgeArticleRequestDto? request,
        HttpContext httpContext,
        CancellationToken ct)
    {
        if (!TryResolveCallerAndReason(httpContext, out var principal, out string actorId, out string changeReason, out var denied)
            || principal is null)
        {
            return denied!;
        }

        var (article, category, latestVersion, loadError) = await LoadEditableArticleAsync(articleId, httpContext, ct).ConfigureAwait(false);
        if (loadError is not null || article is null || latestVersion is null)
        {
            return loadError!;
        }

        if (!string.Equals(article.Status, "APPROVED", StringComparison.OrdinalIgnoreCase))
        {
            return Results.Problem(
                title: "SOP not eligible for publication",
                detail: $"Only APPROVED SOPs may be published (current status: '{article.Status}').",
                statusCode: StatusCodes.Status409Conflict);
        }

        if (EnforceFourEyesSeparation(actorId, article) is { } fourEyesViolation)
        {
            return fourEyesViolation;
        }

        string signatureMeaning = string.IsNullOrWhiteSpace(request?.SignatureMeaning)
            ? "Published under 21 CFR Part 11 effective SOP release"
            : request.SignatureMeaning.Trim();
        if (signatureMeaning.Length > 255)
        {
            return Results.Problem(
                title: "Invalid signature meaning",
                detail: "'signature_meaning' must not exceed 255 characters.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        string? effectiveCurriculumId = !string.IsNullOrWhiteSpace(request?.CurriculumId)
            ? request.CurriculumId.Trim()
            : article.CurriculumId;

        TrainingCurriculum? curriculum = null;
        if (!string.IsNullOrWhiteSpace(effectiveCurriculumId))
        {
            var (_, _, resolvedCurriculum, scopeErr) = await ValidateAndResolveSopScopeAsync(
                article.StudyCode,
                article.SiteCode,
                effectiveCurriculumId,
                httpContext,
                ct).ConfigureAwait(false);
            if (scopeErr is not null)
            {
                return scopeErr;
            }

            curriculum = resolvedCurriculum;
            if (string.IsNullOrWhiteSpace(article.StudyCode) && curriculum is not null)
            {
                article.StudyCode = curriculum.StudyId.Value;
            }
        }

        StandaloneConcurrencyTokenInterceptor.EnforceExpectedVersion(
            db,
            article,
            request?.ExpectedVersionIndex,
            httpContext);

        if (!string.IsNullOrWhiteSpace(request?.VersionLabel))
        {
            string requestedLabel = request.VersionLabel.Trim();
            if (requestedLabel.Length > 50)
            {
                return Results.Problem(
                    title: "Invalid version label",
                    detail: "SOP 'version_label' must not exceed 50 characters.",
                    statusCode: StatusCodes.Status400BadRequest);
            }

            article.VersionLabel = requestedLabel;
        }

        int nextVersionIndex = await GetNextVersionIndexAsync(article.Id, article.VersionIndex, ct).ConfigureAwait(false);
        DateTimeOffset now = clock.UtcNow;
        string sigTokenId = httpContext.VerifiedSigToken()?.Id ?? string.Empty;

        var publishedSnapshot = CreateImmutableSnapshot(
            article,
            latestVersion,
            nextVersionIndex,
            statusAtSnapshot: "PUBLISHED",
            isLocked: true,
            actorId,
            changeReason,
            now);

        string previousStatus = article.Status;
        article.Status = "PUBLISHED";
        article.CurrentPublishedVersionId = publishedSnapshot.Id;
        article.CurriculumId = curriculum?.Id;
        article.VersionIndex = nextVersionIndex;
        article.UpdatedAt = now;
        article.ReasonForChange = changeReason;

        db.KnowledgeArticleVersions.Add(publishedSnapshot);

        int assignedTrainingCount = 0;
        if (curriculum is not null)
        {
            assignedTrainingCount = await AutoAssignCurriculumToStudyStaffAsync(
                article,
                curriculum,
                httpContext,
                principal,
                actorId,
                CallerScope.Roles(httpContext),
                changeReason,
                now,
                ct).ConfigureAwait(false);
        }

        AuditActions.Record(db, new AuditAction(
            EntityName: nameof(KnowledgeArticle),
            EntityId: article.Id,
            Action: "SOP_PUBLISHED",
            UserId: actorId,
            ReasonForChange: changeReason,
            ChangesJson: JsonSerializer.Serialize(new
            {
                previous_status = previousStatus,
                status = article.Status,
                published_version_id = publishedSnapshot.Id,
                approved_by = article.ApprovedBy,
                published_by = actorId,
                signature_meaning = signatureMeaning,
                signature_token_jti = sigTokenId,
                curriculum_id = curriculum?.Id,
                assigned_training_count = assignedTrainingCount,
                version_index = nextVersionIndex,
                version_label = article.VersionLabel,
            })));
        await unitOfWork.CommitAsync(ct).ConfigureAwait(false);

        return TypedResults.Ok(KnowledgeDtoMapper.ToArticleDto(
            article,
            category?.Name,
            publishedSnapshot,
            curriculum?.Title,
            assignedTrainingCount));
    }

    public async Task<IResult> TransitionArticleAsync(
        string articleId,
        TransitionKnowledgeArticleRequestDto request,
        HttpContext httpContext,
        CancellationToken ct)
    {
        if (!TryResolveCallerAndReason(httpContext, out _, out string actorId, out string changeReason, out var denied))
        {
            return denied!;
        }

        string targetStatus = (request.TargetStatus ?? string.Empty).Trim().ToUpperInvariant();
        if (string.Equals(targetStatus, "APPROVED", StringComparison.Ordinal)
            || string.Equals(targetStatus, "PUBLISHED", StringComparison.Ordinal))
        {
            return Results.Problem(
                title: "Electronic signature required for SOP approval or publication",
                detail: $"Target status '{targetStatus}' requires a 21 CFR Part 11 signature via '/approve' or '/publish'.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        if (!AllowedManualTransitions.Contains(targetStatus))
        {
            return Results.Problem(
                title: "Invalid target status",
                detail: $"Unsupported manual transition status '{targetStatus}'. Expected ARCHIVED or DRAFT.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        var (article, category, latestVersion, loadError) = await LoadEditableArticleAsync(articleId, httpContext, ct).ConfigureAwait(false);
        if (loadError is not null || article is null || latestVersion is null)
        {
            return loadError!;
        }

        StandaloneConcurrencyTokenInterceptor.EnforceExpectedVersion(
            db,
            article,
            request.ExpectedVersionIndex,
            httpContext);

        int nextVersionIndex = await GetNextVersionIndexAsync(article.Id, article.VersionIndex, ct).ConfigureAwait(false);
        DateTimeOffset now = clock.UtcNow;

        bool lockSnapshot = string.Equals(targetStatus, "ARCHIVED", StringComparison.Ordinal);
        var transitionSnapshot = CreateImmutableSnapshot(
            article,
            latestVersion,
            nextVersionIndex,
            statusAtSnapshot: targetStatus,
            isLocked: lockSnapshot,
            actorId,
            changeReason,
            now);

        string previousStatus = article.Status;
        article.Status = targetStatus;
        if (string.Equals(targetStatus, "ARCHIVED", StringComparison.Ordinal))
        {
            article.CurrentPublishedVersionId = null;
        }
        else if (string.Equals(targetStatus, "DRAFT", StringComparison.Ordinal))
        {
            article.ApprovedBy = null;
            article.LastEditedBy = actorId;
        }

        article.VersionIndex = nextVersionIndex;
        article.UpdatedAt = now;
        article.ReasonForChange = changeReason;

        db.KnowledgeArticleVersions.Add(transitionSnapshot);
        AuditActions.Record(db, new AuditAction(
            EntityName: nameof(KnowledgeArticle),
            EntityId: article.Id,
            Action: "SOP_STATUS_TRANSITIONED",
            UserId: actorId,
            ReasonForChange: changeReason,
            ChangesJson: JsonSerializer.Serialize(new
            {
                previous_status = previousStatus,
                status = article.Status,
                version_index = nextVersionIndex,
                version_label = article.VersionLabel,
            })));
        await unitOfWork.CommitAsync(ct).ConfigureAwait(false);

        string? curriculumTitle = await ResolveCurriculumTitleAsync(article.CurriculumId, ct).ConfigureAwait(false);
        return TypedResults.Ok(KnowledgeDtoMapper.ToArticleDto(article, category?.Name, transitionSnapshot, curriculumTitle));
    }

    private async Task<int> AutoAssignCurriculumToStudyStaffAsync(
        KnowledgeArticle article,
        TrainingCurriculum curriculum,
        HttpContext httpContext,
        Principal principal,
        string actorId,
        string actorRole,
        string changeReason,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var (tenantId, tenantCode) = await TrainingCurriculumService.ResolveTenantContextAsync(httpContext, ct)
            .ConfigureAwait(false);
        var staffGrants = await kernelTrustClient
            .ListStudyStaffGrantsAsync(tenantId, tenantCode, curriculum.StudyId.Value, ct)
            .ConfigureAwait(false);

        string? targetSite = string.IsNullOrWhiteSpace(article.SiteCode) ? null : article.SiteCode.Trim();
        var candidates = staffGrants
            .Where(d => targetSite is null || string.Equals(d.SiteId.Value, targetSite, StringComparison.Ordinal))
            .Where(d => SiteAccessEvaluator.CanAccessSite(principal, d.SiteId.Value))
            .GroupBy(d => (d.UserId, d.SiteId.Value))
            .Select(g => g.OrderBy(d => d.GrantId).First())
            .OrderBy(d => d.SiteId.Value, StringComparer.Ordinal)
            .ThenBy(d => d.UserId, StringComparer.Ordinal)
            .ToList();

        if (candidates.Count == 0)
        {
            return 0;
        }

        var existingOpenAssignments = await db.TrainingAssignments
            .AsNoTracking()
            .Where(a => a.CurriculumId == curriculum.Id && a.Status != "COMPLETED")
            .ToListAsync(ct)
            .ConfigureAwait(false);

        string batchTxId = Guid.NewGuid().ToString("D");
        int createdCount = 0;

        foreach (var candidate in candidates)
        {
            bool alreadyOpen = existingOpenAssignments.Any(a =>
                string.Equals(a.UserId, candidate.UserId, StringComparison.Ordinal)
                && string.Equals(a.SiteId.Value, candidate.SiteId.Value, StringComparison.Ordinal));
            if (alreadyOpen)
            {
                continue;
            }

            var assignment = new TrainingAssignment
            {
                Id = Guid.NewGuid().ToString("D"),
                TenantId = tenantId,
                CurriculumId = curriculum.Id,
                StudyId = curriculum.StudyId,
                SiteId = candidate.SiteId,
                UserId = candidate.UserId,
                UserName = candidate.UserName,
                UserRole = candidate.Role,
                Status = "PENDING",
                BatchTransactionId = batchTxId,
                TimeSpentSeconds = 0,
                CreatedAt = now,
                CreatedBy = actorId,
                ReasonForChange = changeReason,
            };

            db.TrainingAssignments.Add(assignment);
            AuditActions.Record(db, new AuditAction(
                EntityName: nameof(TrainingAssignment),
                EntityId: assignment.Id,
                Action: "TRAINING_ASSIGNED_ON_SOP_PUBLISH",
                UserId: actorId,
                ReasonForChange: changeReason,
                ChangesJson: JsonSerializer.Serialize(new
                {
                    article_id = article.Id,
                    article_slug = article.Slug,
                    curriculum_id = curriculum.Id,
                    study_code = assignment.StudyId.Value,
                    site_code = assignment.SiteId.Value,
                    staff_user_id = assignment.UserId,
                    status = assignment.Status,
                    batch_transaction_id = batchTxId,
                })));
            createdCount++;
        }

        db.OrgAuditLogs.Add(new OrgAuditLog
        {
            Id = Guid.NewGuid().ToString("D"),
            Timestamp = now,
            ActorId = actorId,
            ActorRole = actorRole,
            Action = "training.curriculum.sop_publish_assign",
            RecordId = article.Id,
            BatchTransactionId = batchTxId,
            Details = $"SOP '{article.Slug}' ({article.VersionLabel}) publication assigned curriculum '{curriculum.Id}' to {createdCount} granted study staff members.",
            ReasonForChange = changeReason,
        });

        return createdCount;
    }

    private async Task<(string? StudyCode, string? SiteCode, TrainingCurriculum? Curriculum, IResult? ErrorResult)> ValidateAndResolveSopScopeAsync(
        string? rawStudyScope,
        string? rawSiteScope,
        string? rawCurriculumId,
        HttpContext httpContext,
        CancellationToken ct)
    {
        string? studyCode = NormalizeOptional(rawStudyScope);
        string? siteCode = NormalizeOptional(rawSiteScope);
        string? curriculumId = NormalizeOptional(rawCurriculumId);

        if (siteCode is not null && studyCode is null && curriculumId is null)
        {
            return (null, null, null, Results.Problem(
                title: "Study scope required for site-scoped SOP",
                detail: "A site-scoped SOP must also specify a study scope.",
                statusCode: StatusCodes.Status400BadRequest));
        }

        TrainingCurriculum? curriculum = null;
        if (curriculumId is not null)
        {
            curriculum = await db.TrainingCurricula
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.Id == curriculumId, ct)
                .ConfigureAwait(false);
            if (curriculum is null || !CallerScope.CanAccessStudy(httpContext, curriculum.StudyId.Value))
            {
                return (null, null, null, Results.Problem(
                    title: "Training curriculum not found",
                    detail: $"Training curriculum '{curriculumId}' was not found.",
                    statusCode: StatusCodes.Status404NotFound));
            }

            if (!curriculum.IsActive)
            {
                return (null, null, null, Results.Problem(
                    title: "Training curriculum inactive",
                    detail: $"Training curriculum '{curriculumId}' is not active.",
                    statusCode: StatusCodes.Status409Conflict));
            }

            if (studyCode is not null && !string.Equals(studyCode, curriculum.StudyId.Value, StringComparison.Ordinal))
            {
                return (null, null, null, Results.Problem(
                    title: "SOP study scope mismatch",
                    detail: $"Curriculum '{curriculumId}' belongs to study '{curriculum.StudyId.Value}', which conflicts with study scope '{studyCode}'.",
                    statusCode: StatusCodes.Status400BadRequest));
            }

            studyCode ??= curriculum.StudyId.Value;
        }

        if (studyCode is not null && ClinicalScopeGuard.RequireStudy(httpContext, studyCode) is { } studyDenied)
        {
            return (null, null, null, studyDenied);
        }

        if (siteCode is not null && ClinicalScopeGuard.RequireSite(httpContext, siteCode) is { } siteDenied)
        {
            return (null, null, null, siteDenied);
        }

        return (studyCode, siteCode, curriculum, null);
    }

    private async Task<(KnowledgeArticle? Article, KnowledgeCategory? Category, KnowledgeArticleVersion? LatestVersion, IResult? ErrorResult)> LoadEditableArticleAsync(
        string rawArticleId,
        HttpContext httpContext,
        CancellationToken ct)
    {
        string key = (rawArticleId ?? string.Empty).Trim();
        var article = await db.KnowledgeArticles
            .FirstOrDefaultAsync(a => !a.IsDeleted && (a.Id == key || a.Slug == key), ct)
            .ConfigureAwait(false);
        if (article is null)
        {
            return (null, null, null, Results.Problem(
                title: "Knowledge article not found",
                detail: $"No SOP article matched '{key}'.",
                statusCode: StatusCodes.Status404NotFound));
        }

        if (!KnowledgeDtoMapper.CanCallerReadScopedArticle(httpContext, article))
        {
            return (null, null, null, ClinicalScopeGuard.Forbidden(
                detail: "Caller is not assigned to this SOP's study or site scope.",
                title: "Knowledge SOP scope forbidden"));
        }

        var category = await db.KnowledgeCategories
            .AsNoTracking()
            .FirstOrDefaultAsync(c => !c.IsDeleted && c.Id == article.CategoryId, ct)
            .ConfigureAwait(false);

        var latestVersion = await db.KnowledgeArticleVersions
            .AsNoTracking()
            .Where(v => v.ArticleId == article.Id)
            .OrderByDescending(v => v.VersionIndex)
            .FirstOrDefaultAsync(ct)
            .ConfigureAwait(false);

        latestVersion ??= new KnowledgeArticleVersion
        {
            Id = Guid.NewGuid().ToString("D"),
            ArticleId = article.Id,
            VersionIndex = article.VersionIndex,
            VersionLabel = article.VersionLabel,
            StatusAtSnapshot = article.Status,
            BodyMarkdown = string.Empty,
            BodyHtml = string.Empty,
            IsLocked = false,
            CreatedAt = article.CreatedAt,
            CreatedBy = article.CreatedBy,
            ReasonForChange = article.ReasonForChange,
        };

        return (article, category, latestVersion, null);
    }

    private async Task<int> GetNextVersionIndexAsync(string articleId, int currentArticleVersionIndex, CancellationToken ct)
    {
        int maxExisting = await db.KnowledgeArticleVersions
            .AsNoTracking()
            .Where(v => v.ArticleId == articleId)
            .Select(v => (int?)v.VersionIndex)
            .MaxAsync(ct)
            .ConfigureAwait(false) ?? 0;

        return Math.Max(currentArticleVersionIndex, maxExisting) + 1;
    }

    private async Task<string?> ResolveCurriculumTitleAsync(string? curriculumId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(curriculumId))
        {
            return null;
        }

        return await db.TrainingCurricula
            .AsNoTracking()
            .Where(c => c.Id == curriculumId)
            .Select(c => c.Title)
            .FirstOrDefaultAsync(ct)
            .ConfigureAwait(false);
    }

    private static KnowledgeArticleVersion CreateImmutableSnapshot(
        KnowledgeArticle article,
        KnowledgeArticleVersion sourceVersion,
        int nextVersionIndex,
        string statusAtSnapshot,
        bool isLocked,
        string actorId,
        string changeReason,
        DateTimeOffset now) =>
        new()
        {
            Id = Guid.NewGuid().ToString("D"),
            ArticleId = article.Id,
            VersionIndex = nextVersionIndex,
            VersionLabel = article.VersionLabel,
            StatusAtSnapshot = statusAtSnapshot,
            BodyMarkdown = sourceVersion.BodyMarkdown,
            BodyHtml = SopHtmlCompiler.EnsureCompiledHtml(sourceVersion.BodyMarkdown, sourceVersion.BodyHtml),
            IsLocked = isLocked,
            CreatedAt = now,
            CreatedBy = actorId,
            ReasonForChange = changeReason,
        };

    private static IResult? EnforceFourEyesSeparation(string actorId, KnowledgeArticle article)
    {
        if (string.Equals(actorId, article.AuthorUserId, StringComparison.OrdinalIgnoreCase)
            || (!string.IsNullOrWhiteSpace(article.LastEditedBy)
                && string.Equals(actorId, article.LastEditedBy, StringComparison.OrdinalIgnoreCase)))
        {
            return Results.Problem(
                title: "Four-eyes separation required",
                detail: "21 CFR Part 11 four-eyes governance prohibits the SOP author or last editor from approving or publishing their own SOP revision.",
                statusCode: StatusCodes.Status403Forbidden);
        }

        return null;
    }

    private static bool TryResolveCallerAndReason(
        HttpContext httpContext,
        out Principal? principal,
        out string actorId,
        out string changeReason,
        out IResult? errorResult)
    {
        principal = ClinicalScopeGuard.ResolvePrincipal(httpContext);
        if (principal is null || string.IsNullOrWhiteSpace(principal.UserId))
        {
            actorId = string.Empty;
            changeReason = string.Empty;
            errorResult = Results.Problem(
                title: "Unauthorized caller",
                detail: "Verified gateway caller identity is required.",
                statusCode: StatusCodes.Status401Unauthorized);
            return false;
        }

        string? decoded = ChangeReasonHeader.Read(httpContext.Request);
        if (string.IsNullOrWhiteSpace(decoded) || decoded.Trim().Length < 10)
        {
            actorId = string.Empty;
            changeReason = string.Empty;
            errorResult = Results.Problem(
                title: "Insufficient X-Change-Reason header",
                detail: "Write operations require an 'X-Change-Reason' header of at least 10 characters.",
                statusCode: StatusCodes.Status400BadRequest);
            return false;
        }

        actorId = principal.UserId;
        changeReason = decoded.Trim();
        errorResult = null;
        return true;
    }

    private static string Slugify(string raw)
    {
        string lower = (raw ?? string.Empty).Trim().ToLowerInvariant();
        string dashed = NonSlugCharsRegex().Replace(lower, "-").Trim('-');
        return dashed;
    }

    private static string IncrementMinorVersionLabel(string currentLabel)
    {
        string trimmed = (currentLabel ?? "1.0").Trim();
        int dotIndex = trimmed.LastIndexOf('.');
        if (dotIndex > 0
            && int.TryParse(trimmed[(dotIndex + 1)..], out int minor))
        {
            return $"{trimmed[..dotIndex]}.{minor + 1}";
        }

        return $"{trimmed}.1";
    }

    private static string? SerializeTags(IReadOnlyList<string>? tags)
    {
        if (tags is null)
        {
            return null;
        }

        var cleaned = tags
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Select(t => t.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        return cleaned.Count == 0 ? null : JsonSerializer.Serialize(cleaned);
    }

    private static string? NormalizeOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
