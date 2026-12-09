using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Apps.Knowledge.Domain;
using Cadence.Apps.Knowledge.Endpoints;
using Cadence.Kernel;
using Cadence.Kernel.Commands;
using Cadence.Kernel.References;
using Cadence.Kernel.Tenancy;
using Cadence.Kernel.Trust;
using Cadence.Security.Rbac;

using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace Cadence.Apps.Knowledge.Application;

public sealed partial class TrainingCurriculumService
{
    public async Task<IResult> ReconcileProtocolTrainingQualificationsAsync(
        ReconcileTrainingQualificationsRequest request,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (request is null || string.IsNullOrWhiteSpace(request.ReasonForChange))
        {
            return TypedResults.Problem(
                "21 CFR Part 11 reason_for_change is required to reconcile protocol training qualifications.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        string? requestedStudy = request.StudyId is { } s && !string.IsNullOrWhiteSpace(s.Value)
            ? s.Value.Trim()
            : null;
        if (requestedStudy is not null && !CallerScope.CanAccessStudy(httpContext, requestedStudy))
        {
            return ClinicalScopeGuard.OutsideStudy();
        }

        string actorId = CallerScope.RequiredUserId(httpContext, "An admitted reconciliation request has no signed caller.");
        string actorRole = CallerScope.Roles(httpContext);
        string reason = request.ReasonForChange.Trim();
        var (tenantId, tenantCode) = await ResolveTenantContextAsync(httpContext, cancellationToken);
        var now = clock.UtcNow;

        var allowedStudies = CallerScope.StudyFilter(httpContext);
        var assignmentsQuery = dbContext.TrainingAssignments
            .Where(a => a.TenantId == tenantId && a.Status == "COMPLETED");

        if (allowedStudies is not null)
        {
            var allowedStudyCodes = allowedStudies.Select(code => new KernelStudyCode(code)).ToList();
            assignmentsQuery = assignmentsQuery.Where(a => allowedStudyCodes.Contains(a.StudyId));
        }

        if (requestedStudy is not null)
        {
            var targetStudy = new KernelStudyCode(requestedStudy);
            assignmentsQuery = assignmentsQuery.Where(a => a.StudyId == targetStudy);
        }

        var completedAssignments = await assignmentsQuery
            .OrderBy(a => a.CompletedAt)
            .ThenBy(a => a.Id)
            .ToListAsync(cancellationToken);

        var curriculumIds = completedAssignments
            .Select(a => a.CurriculumId)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        var curriculaById = curriculumIds.Count == 0
            ? new Dictionary<string, TrainingCurriculum>(StringComparer.Ordinal)
            : await dbContext.TrainingCurricula
                .AsNoTracking()
                .Where(c => c.TenantId == tenantId && curriculumIds.Contains(c.Id))
                .ToDictionaryAsync(c => c.Id, StringComparer.Ordinal, cancellationToken);

        var assignmentIds = completedAssignments.Select(a => a.Id).ToList();
        var certificatesByAssignmentId = assignmentIds.Count == 0
            ? new Dictionary<string, List<TrainingCertificate>>(StringComparer.Ordinal)
            : (await dbContext.TrainingCertificates
                    .Where(c => c.TenantId == tenantId && assignmentIds.Contains(c.AssignmentId))
                    .ToListAsync(cancellationToken))
                .GroupBy(c => c.AssignmentId, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);

        var qualificationsByHolder = new Dictionary<string, IReadOnlyList<KernelQualificationContract>>(StringComparer.Ordinal);
        var reconciledItems = new List<ReconciledTrainingAssignmentItemDto>();
        var skippedItems = new List<SkippedReconciliationItemDto>();
        int alreadyValidCount = 0;

        foreach (var assignment in completedAssignments)
        {
            if (!curriculaById.TryGetValue(assignment.CurriculumId, out var curriculum))
            {
                skippedItems.Add(new SkippedReconciliationItemDto(
                    assignment.Id,
                    assignment.StudyId,
                    assignment.UserId,
                    $"Linked curriculum '{assignment.CurriculumId}' was not found."));
                continue;
            }

            if (string.IsNullOrWhiteSpace(assignment.KernelArtifactVersionRef)
                || string.IsNullOrWhiteSpace(assignment.KernelQualificationRef)
                || assignment.CompletedAt is null)
            {
                skippedItems.Add(new SkippedReconciliationItemDto(
                    assignment.Id,
                    assignment.StudyId,
                    assignment.UserId,
                    "Assignment is missing CompletedAt, KernelArtifactVersionRef, or KernelQualificationRef."));
                continue;
            }

            if (!qualificationsByHolder.TryGetValue(assignment.UserId, out var holderQualifications))
            {
                holderQualifications = await kernelTrustClient.ListQualificationsAsync(
                    tenantId,
                    tenantCode,
                    holderId: assignment.UserId,
                    code: null,
                    studyCode: null,
                    includeInactive: true,
                    cancellationToken);
                qualificationsByHolder[assignment.UserId] = holderQualifications;
            }

            var linked = FindMatchingQualification(holderQualifications, assignment.KernelQualificationRef);
            if (linked is null)
            {
                skippedItems.Add(new SkippedReconciliationItemDto(
                    assignment.Id,
                    assignment.StudyId,
                    assignment.UserId,
                    $"Linked Core qualification '{assignment.KernelQualificationRef}' was not found."));
                continue;
            }

            if (string.Equals(linked.Kind, nameof(QualificationKind.ProtocolTraining), StringComparison.OrdinalIgnoreCase)
                && linked.ProtocolVersionId is { IsEmpty: false }
                && !linked.Revoked)
            {
                alreadyValidCount++;
                continue;
            }

            if (!string.Equals(linked.Kind, nameof(QualificationKind.Training), StringComparison.OrdinalIgnoreCase)
                || linked.ProtocolVersionId is not null)
            {
                skippedItems.Add(new SkippedReconciliationItemDto(
                    assignment.Id,
                    assignment.StudyId,
                    assignment.UserId,
                    $"Linked Core qualification '{assignment.KernelQualificationRef}' has kind '{linked.Kind}' and is not a null-version Training record."));
                continue;
            }

            string previousQualificationRef = assignment.KernelQualificationRef;
            int versionNumber = curriculum.ProtocolVersionNumber > 0
                ? curriculum.ProtocolVersionNumber
                : ParseVersionNumber(curriculum.ProtocolVersion);
            string qualificationCode = string.IsNullOrWhiteSpace(curriculum.QualificationCode)
                ? "protocol_training"
                : curriculum.QualificationCode.Trim();

            string newQualificationRef = await kernelTrustClient.RecordProtocolTrainingQualificationAsync(
                tenantId,
                tenantCode,
                assignment.StudyId.Value,
                versionNumber,
                qualificationCode,
                assignment.UserId,
                assignment.KernelArtifactVersionRef,
                assignment.CompletedAt.Value,
                reason,
                $"training-reconcile:{assignment.Id}",
                cancellationToken);

            if (!linked.Revoked)
            {
                await kernelTrustClient.RevokeQualificationAsync(
                    tenantId,
                    tenantCode,
                    previousQualificationRef,
                    now,
                    reason,
                    $"training-reconcile-revoke:{assignment.Id}",
                    cancellationToken);
            }

            assignment.KernelQualificationRef = newQualificationRef;
            assignment.ReasonForChange = reason;

            if (certificatesByAssignmentId.TryGetValue(assignment.Id, out var certificates))
            {
                foreach (var certificate in certificates)
                {
                    certificate.KernelQualificationRef = newQualificationRef;
                }
            }

            dbContext.OrgAuditLogs.Add(new OrgAuditLog
            {
                Id = Guid.NewGuid().ToString(),
                Timestamp = now,
                ActorId = actorId,
                ActorRole = actorRole,
                Action = "training.qualification.reconcile",
                RecordId = assignment.Id,
                BatchTransactionId = assignment.BatchTransactionId,
                Details = $"Reconciled assignment {assignment.Id} from {previousQualificationRef} to ProtocolTraining {newQualificationRef} reusing evidence {assignment.KernelArtifactVersionRef}.",
                ReasonForChange = reason,
            });

            reconciledItems.Add(new ReconciledTrainingAssignmentItemDto(
                assignment.Id,
                assignment.StudyId,
                assignment.SiteId,
                assignment.UserId,
                previousQualificationRef,
                newQualificationRef,
                assignment.KernelArtifactVersionRef));
        }

        if (reconciledItems.Count > 0)
        {
            await unitOfWork.PersistAuditedChangesAsync(cancellationToken);
        }

        return TypedResults.Ok(new ReconcileTrainingQualificationsResponse(
            TotalInspected: completedAssignments.Count,
            TotalReconciled: reconciledItems.Count,
            TotalAlreadyValid: alreadyValidCount,
            TotalSkipped: skippedItems.Count,
            ReconciledItems: reconciledItems,
            SkippedItems: skippedItems,
            ExecutedAt: now));
    }

    private static KernelQualificationContract? FindMatchingQualification(
        IReadOnlyList<KernelQualificationContract> qualifications,
        string qualificationRef)
    {
        if (qualifications.Count == 0 || string.IsNullOrWhiteSpace(qualificationRef))
        {
            return null;
        }

        string trimmed = qualificationRef.Trim();
        QualificationId? targetId = null;
        if (NodeRef.TryParse(trimmed, out var parsed) && parsed.Kind == NodeKinds.Qualification)
        {
            targetId = QualificationId.FromGuid(parsed.Id);
        }
        else if (Guid.TryParse(trimmed, out var rawGuid) && rawGuid != Guid.Empty)
        {
            targetId = QualificationId.FromGuid(rawGuid);
        }

        return qualifications.FirstOrDefault(q =>
            (targetId is { } id && q.QualificationId == id)
            || string.Equals(q.Ref, trimmed, StringComparison.OrdinalIgnoreCase));
    }
}
