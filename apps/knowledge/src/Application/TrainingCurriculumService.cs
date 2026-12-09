using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Apps.Knowledge.Domain;
using Cadence.Apps.Knowledge.Endpoints;
using Cadence.Apps.Knowledge.Infrastructure;
using Cadence.Apps.Knowledge.Infrastructure.Persistence;
using Cadence.Kernel.Tenancy;
using Cadence.Kernel.Time;
using Cadence.Security.Rbac;

using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace Cadence.Apps.Knowledge.Application;

public interface ITrainingCurriculumService
{
    Task<IResult> ListCurriculaAsync(
        string? studyId,
        string? protocolVersion,
        HttpContext httpContext,
        CancellationToken cancellationToken);

    Task<IResult> CreateCurriculumAsync(
        CreateTrainingCurriculumRequest request,
        HttpContext httpContext,
        CancellationToken cancellationToken);

    Task<IResult> GetCurriculumAsync(
        string curriculumId,
        HttpContext httpContext,
        CancellationToken cancellationToken);

    Task<IResult> BatchAssignCurriculumAsync(
        BatchAssignCurriculumRequest request,
        HttpContext httpContext,
        CancellationToken cancellationToken);

    Task<IResult> ListStudyStaffAsync(
        string studyId,
        HttpContext httpContext,
        CancellationToken cancellationToken);

    Task<IResult> ListAssignmentsAsync(
        string? studyId,
        string? siteId,
        string? userId,
        string? status,
        HttpContext httpContext,
        CancellationToken cancellationToken);

    Task<IResult> GetAssignmentDetailAsync(
        string assignmentId,
        HttpContext httpContext,
        CancellationToken cancellationToken);

    Task<IResult> CompleteAssignmentAsync(
        string assignmentId,
        CompleteTrainingAssignmentRequest request,
        HttpContext httpContext,
        CancellationToken cancellationToken);

    Task<IResult> ListArchivedDutyEndorsementsAsync(
        string? studyId,
        string? siteId,
        string? status,
        DateTimeOffset? validAt,
        DateTimeOffset? knownAt,
        HttpContext httpContext,
        CancellationToken cancellationToken);

    Task<IResult> ReconcileProtocolTrainingQualificationsAsync(
        ReconcileTrainingQualificationsRequest request,
        HttpContext httpContext,
        CancellationToken cancellationToken);
}

public sealed partial class TrainingCurriculumService(
    KnowledgeDbContext dbContext,
    IKnowledgeUnitOfWork unitOfWork,
    IKnowledgeKernelTrustClient kernelTrustClient,
    IEtmfTrainingIngestClient etmfClient,
    IClock clock) : ITrainingCurriculumService
{
    public const int MaxBatchLimit = 200;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<IResult> ListCurriculaAsync(
        string? studyId,
        string? protocolVersion,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        var studies = CallerScope.StudyFilter(httpContext);
        var query = dbContext.TrainingCurricula.AsNoTracking().Where(c => c.IsActive);
        if (studies != null)
        {
            var allowed = studies.Select(s => new KernelStudyCode(s)).ToList();
            query = query.Where(c => allowed.Contains(c.StudyId));
        }

        if (!string.IsNullOrEmpty(studyId))
        {
            var targetStudy = new KernelStudyCode(studyId);
            query = query.Where(c => c.StudyId == targetStudy);
        }

        if (!string.IsNullOrEmpty(protocolVersion))
        {
            query = query.Where(c => c.ProtocolVersion == protocolVersion);
        }

        var list = await query.OrderByDescending(c => c.CreatedAt).ToListAsync(cancellationToken);
        var dtos = list.Select(ToCurriculumDto).ToList();
        return TypedResults.Ok(dtos);
    }

    public async Task<IResult> CreateCurriculumAsync(
        CreateTrainingCurriculumRequest request,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        string studyCode = request.StudyId.Value?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(studyCode))
        {
            return TypedResults.Problem("Study ID is required.", statusCode: StatusCodes.Status400BadRequest);
        }

        if (string.IsNullOrWhiteSpace(request.Title))
        {
            return TypedResults.Problem("Curriculum title is required.", statusCode: StatusCodes.Status400BadRequest);
        }

        if (!CallerScope.CanAccessStudy(httpContext, studyCode))
        {
            return ClinicalScopeGuard.OutsideStudy();
        }

        double passingScore = request.PassingScore ?? 0.8;
        if (passingScore is <= 0 or > 1.0)
        {
            return TypedResults.Problem("Passing score must be between 0 (exclusive) and 1.0 (inclusive).", statusCode: StatusCodes.Status400BadRequest);
        }

        string actorId = CallerScope.RequiredUserId(httpContext, "An admitted curriculum request has no signed caller.");
        string actorRole = CallerScope.Roles(httpContext);
        var (tenantId, _) = await ResolveTenantContextAsync(httpContext, cancellationToken);
        var now = clock.UtcNow;
        string reason = string.IsNullOrWhiteSpace(request.ReasonForChange)
            ? "Author protocol training curriculum"
            : request.ReasonForChange.Trim();

        var modules = request.Modules ?? [];
        var questions = request.QuizQuestions ?? [];

        var curriculum = new TrainingCurriculum
        {
            Id = Guid.NewGuid().ToString(),
            TenantId = tenantId,
            StudyId = new KernelStudyCode(studyCode),
            ProtocolVersion = string.IsNullOrWhiteSpace(request.ProtocolVersion) ? "1.0" : request.ProtocolVersion.Trim(),
            ProtocolVersionNumber = request.ProtocolVersionNumber is > 0 ? request.ProtocolVersionNumber.Value : ParseVersionNumber(request.ProtocolVersion),
            QualificationCode = string.IsNullOrWhiteSpace(request.QualificationCode) ? "protocol_training" : request.QualificationCode.Trim(),
            PassingScore = passingScore,
            Title = request.Title.Trim(),
            Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim(),
            ModulesJson = modules.Count > 0 ? JsonSerializer.Serialize(modules, JsonOptions) : null,
            QuizQuestionsJson = questions.Count > 0 ? JsonSerializer.Serialize(questions, JsonOptions) : null,
            IsActive = true,
            CreatedAt = now,
            CreatedBy = actorId,
            ReasonForChange = reason,
        };

        dbContext.TrainingCurricula.Add(curriculum);
        dbContext.OrgAuditLogs.Add(new OrgAuditLog
        {
            Id = Guid.NewGuid().ToString(),
            Timestamp = now,
            ActorId = actorId,
            ActorRole = actorRole,
            Action = "training.curriculum.create",
            RecordId = curriculum.Id,
            Details = $"Created curriculum '{curriculum.Title}' ({curriculum.ProtocolVersion}) for study {studyCode}.",
            ReasonForChange = reason,
        });

        await unitOfWork.PersistAuditedChangesAsync(cancellationToken);

        var dto = ToCurriculumDto(curriculum);
        return TypedResults.Created($"/api/v1/training/curricula/{curriculum.Id}", dto);
    }

    public async Task<IResult> GetCurriculumAsync(
        string curriculumId,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        var c = await dbContext.TrainingCurricula.AsNoTracking().FirstOrDefaultAsync(x => x.Id == curriculumId, cancellationToken);
        if (c == null || !CallerScope.CanAccessStudy(httpContext, c.StudyId.Value))
        {
            return TypedResults.Problem($"Curriculum '{curriculumId}' not found.", statusCode: StatusCodes.Status404NotFound);
        }

        return TypedResults.Ok(ToCurriculumDto(c));
    }

    public async Task<IResult> ListStudyStaffAsync(
        string studyId,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(studyId))
        {
            return TypedResults.Problem("study_id query parameter is required.", statusCode: StatusCodes.Status400BadRequest);
        }

        string trimmedStudy = studyId.Trim();
        if (!CallerScope.CanAccessStudy(httpContext, trimmedStudy))
        {
            return ClinicalScopeGuard.OutsideStudy();
        }

        var (tenantId, tenantCode) = await ResolveTenantContextAsync(httpContext, cancellationToken);
        var grants = await kernelTrustClient.ListStudyStaffGrantsAsync(tenantId, tenantCode, trimmedStudy, cancellationToken);
        var principal = CallerScope.Principal(httpContext);

        var visible = grants
            .Where(g => SiteAccessEvaluator.CanAccessSite(principal, g.SiteId.Value))
            .GroupBy(g => (g.UserId, g.SiteId.Value))
            .Select(grp => grp.First())
            .OrderBy(g => g.SiteId.Value, StringComparer.Ordinal)
            .ThenBy(g => g.UserId, StringComparer.Ordinal)
            .Select(g => new StudyStaffGrantDto(g.UserId, g.UserName, g.SiteId, g.Role, g.GrantId))
            .ToList();

        return TypedResults.Ok(visible);
    }

    public async Task<IResult> BatchAssignCurriculumAsync(
        BatchAssignCurriculumRequest request,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.CurriculumId))
        {
            return TypedResults.Problem("Curriculum ID is required.", statusCode: StatusCodes.Status400BadRequest);
        }

        string studyCode = request.StudyId.Value?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(studyCode))
        {
            return TypedResults.Problem("Study ID is required.", statusCode: StatusCodes.Status400BadRequest);
        }

        if (!CallerScope.CanAccessStudy(httpContext, studyCode))
        {
            return ClinicalScopeGuard.OutsideStudy();
        }

        string actorId = CallerScope.RequiredUserId(httpContext, "An admitted training request has no signed caller.");
        string actorRole = CallerScope.Roles(httpContext);

        var requestedSites = (request.SiteIds ?? [])
            .Select(s => s.Value?.Trim() ?? string.Empty)
            .Where(s => s.Length > 0)
            .ToList();
        bool namesSites = requestedSites.Count > 0;
        bool namesRoles = request.Roles is { Count: > 0 };
        bool namesPeople = request.TargetPersonnelIds is { Count: > 0 };
        if (!namesSites && !namesRoles && !namesPeople)
        {
            return TypedResults.Problem(
                "Name the site_ids, roles or target_personnel_ids to assign; there is no default audience.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        var curriculum = await dbContext.TrainingCurricula.AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == request.CurriculumId, cancellationToken);
        if (curriculum == null || !string.Equals(curriculum.StudyId.Value, studyCode, StringComparison.Ordinal))
        {
            return TypedResults.Problem($"Curriculum '{request.CurriculumId}' not found in study '{studyCode}'.", statusCode: StatusCodes.Status404NotFound);
        }

        if (!curriculum.IsActive)
        {
            return TypedResults.Problem($"Curriculum '{request.CurriculumId}' is not active.", statusCode: StatusCodes.Status409Conflict);
        }

        var principal = CallerScope.Principal(httpContext);
        if (namesSites && requestedSites.Exists(site => !SiteAccessEvaluator.CanAccessSite(principal, site)))
        {
            return ClinicalScopeGuard.OutsideStudy();
        }

        var (tenantId, tenantCode) = await ResolveTenantContextAsync(httpContext, cancellationToken);
        var staff = (await kernelTrustClient.ListStudyStaffGrantsAsync(tenantId, tenantCode, studyCode, cancellationToken)).ToList();
        var studySites = staff.Select(d => d.SiteId.Value).ToHashSet(StringComparer.Ordinal);

        var unknownSites = namesSites ? requestedSites.Where(site => !studySites.Contains(site)).ToList() : [];
        if (unknownSites.Count > 0)
        {
            return TypedResults.Problem(
                $"Study '{studyCode}' has no active Kernel grants at: {string.Join(", ", unknownSites)}. Nothing was assigned.",
                statusCode: StatusCodes.Status422UnprocessableEntity);
        }

        var unknownPeople = namesPeople
            ? request.TargetPersonnelIds!.Where(id => !staff.Exists(d => d.UserId == id)).ToList()
            : [];
        if (unknownPeople.Count > 0)
        {
            return TypedResults.Problem(
                $"No active Kernel grant in study '{studyCode}' for: {string.Join(", ", unknownPeople)}. Nothing was assigned.",
                statusCode: StatusCodes.Status422UnprocessableEntity);
        }

        var candidateList = staff
            .Where(d => !namesSites || requestedSites.Contains(d.SiteId.Value, StringComparer.Ordinal))
            .Where(d => !namesRoles || request.Roles!.Contains(d.Role, StringComparer.OrdinalIgnoreCase))
            .Where(d => !namesPeople || request.TargetPersonnelIds!.Contains(d.UserId, StringComparer.Ordinal))
            .Where(d => SiteAccessEvaluator.CanAccessSite(principal, d.SiteId.Value))
            .GroupBy(d => (d.UserId, d.SiteId.Value))
            .Select(g => g.OrderBy(d => d.GrantId).First())
            .OrderBy(d => d.SiteId.Value, StringComparer.Ordinal).ThenBy(d => d.UserId, StringComparer.Ordinal)
            .ToList();

        if (candidateList.Count == 0)
        {
            return TypedResults.Problem(
                "No staff with active Kernel site grants match these sites, roles and people. Nothing was assigned.",
                statusCode: StatusCodes.Status422UnprocessableEntity);
        }

        if (candidateList.Count > MaxBatchLimit)
        {
            return TypedResults.Problem(
                $"Synchronous batch API endpoints enforce a limit of {MaxBatchLimit} target personnel per request to prevent HTTP timeouts. Requested: {candidateList.Count}.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        var now = clock.UtcNow;
        int siteCount = candidateList.Select(c => c.SiteId.Value).Distinct(StringComparer.Ordinal).Count();
        string batchTxId = Guid.NewGuid().ToString();
        var createdAssignments = new List<TrainingAssignment>();
        var skippedItems = new List<SkippedAssignmentItemDto>();

        var existing = await dbContext.TrainingAssignments
            .Where(a => a.CurriculumId == request.CurriculumId && a.Status != "COMPLETED")
            .ToListAsync(cancellationToken);

        foreach (var candidate in candidateList)
        {
            bool hasActive = existing.Any(a =>
                a.UserId == candidate.UserId &&
                string.Equals(a.SiteId.Value, candidate.SiteId.Value, StringComparison.Ordinal));

            if (hasActive)
            {
                skippedItems.Add(new SkippedAssignmentItemDto(
                    candidate.UserId,
                    candidate.SiteId,
                    candidate.Role,
                    "Duplicate active training assignment already exists for this curriculum"));
                continue;
            }

            var asn = new TrainingAssignment
            {
                Id = Guid.NewGuid().ToString(),
                TenantId = tenantId,
                CurriculumId = request.CurriculumId,
                StudyId = new KernelStudyCode(studyCode),
                SiteId = candidate.SiteId,
                UserId = candidate.UserId,
                UserName = candidate.UserName,
                UserRole = candidate.Role,
                Status = "PENDING",
                BatchTransactionId = batchTxId,
                TimeSpentSeconds = 0,
                CreatedAt = now,
                CreatedBy = actorId,
                ReasonForChange = request.ReasonForChange ?? "Batch curriculum assignment from Kernel site grants",
            };

            dbContext.TrainingAssignments.Add(asn);
            createdAssignments.Add(asn);
        }

        dbContext.OrgAuditLogs.Add(new OrgAuditLog
        {
            Id = Guid.NewGuid().ToString(),
            Timestamp = now,
            ActorId = actorId,
            ActorRole = actorRole,
            Action = "training.curriculum.batch_assign",
            BatchTransactionId = batchTxId,
            Details = $"Batch curriculum assignment for {request.CurriculumId} created {createdAssignments.Count} assignments across {siteCount} sites. {skippedItems.Count} items skipped.",
            ReasonForChange = request.ReasonForChange ?? "Batch curriculum assignment from Kernel site grants",
        });

        await unitOfWork.PersistAuditedChangesAsync(cancellationToken);

        var assignmentDtos = createdAssignments.Select(ToAssignmentDto).ToList();
        var response = new BatchAssignmentResponse(
            batchTxId,
            request.CurriculumId,
            new KernelStudyCode(studyCode),
            candidateList.Count,
            createdAssignments.Count,
            skippedItems.Count,
            assignmentDtos,
            skippedItems,
            now);

        return TypedResults.Created($"/api/v1/training/assignments?batch_transaction_id={batchTxId}", response);
    }
}
