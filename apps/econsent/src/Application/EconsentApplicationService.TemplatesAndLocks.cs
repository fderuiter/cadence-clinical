using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Apps.Econsent.Domain;
using Cadence.Apps.Econsent.Endpoints;
using Cadence.Apps.Econsent.Infrastructure.Consumers;
using Cadence.Apps.Econsent.Infrastructure.Persistence;
using Cadence.Contracts;
using Cadence.Kernel.Time;
using Cadence.Security.Authentication;
using Cadence.Security.Rbac;

using MassTransit;

using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Cadence.Apps.Econsent.Application;

public sealed partial class EconsentApplicationService
{
    public async Task<IResult> ProcessPublishTemplateAsync(
        string templateId,
        int versionIndex,
        PublishTemplateRequest? request,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        DateTimeOffset now = clock.UtcNow;

        var template = await dbContext.ConsentTemplates
            .FirstOrDefaultAsync(t => t.TemplateId == templateId && t.VersionIndex == versionIndex, cancellationToken)
            ?? await dbContext.ConsentTemplates
                .FirstOrDefaultAsync(t => t.TemplateId == templateId, cancellationToken);

        // A new template names its study; an existing one may only be published, or moved, within the caller's studies.
        string? targetStudy = !string.IsNullOrWhiteSpace(request?.StudyId) ? request.StudyId : template?.StudyId;
        if (string.IsNullOrWhiteSpace(targetStudy))
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                ["study_id"] = ["StudyId is required to publish a new template."]
            });
        }

        if (!ClinicalScopeGuard.CanAccessStudy(httpContext, targetStudy)
            || (template is not null && !ClinicalScopeGuard.CanAccessStudy(httpContext, template.StudyId)))
        {
            return ClinicalScopeGuard.OutsideStudy();
        }

        var studyLock = await FindActiveStudyLockAsync(targetStudy, cancellationToken)
            ?? (template is not null && !string.Equals(template.StudyId, targetStudy, StringComparison.OrdinalIgnoreCase)
                ? await FindActiveStudyLockAsync(template.StudyId, cancellationToken)
                : null);
        if (studyLock is not null)
        {
            return LockedScopeProblem(studyLock, "publish consent templates");
        }

        if (template is null)
        {
            template = new ConsentTemplate
            {
                Id = Guid.NewGuid().ToString(),
                TemplateId = templateId,
                StudyId = targetStudy,
                TemplateName = $"Consent Template {templateId}",
                ProtocolVersion = !string.IsNullOrWhiteSpace(request?.ProtocolVersion) ? request.ProtocolVersion : $"v{versionIndex}.0",
                IsPublished = true,
                RequiresReconsent = request?.RequiresReconsent ?? true,
                VersionIndex = versionIndex,
                CreatedAt = now,
                CreatedBy = CallerScope.RequiredUserId(httpContext, "An admitted eConsent request has no signed caller."),
                ReasonForChange = request?.ChangeSummary ?? request?.ChangeReason ?? "Publishing template"
            };
            dbContext.ConsentTemplates.Add(template);
        }
        else
        {
            template.IsPublished = true;
            if (request?.RequiresReconsent is bool requiresReconsent)
            {
                template.RequiresReconsent = requiresReconsent;
            }
            if (!string.IsNullOrWhiteSpace(request?.ProtocolVersion))
            {
                template.ProtocolVersion = request.ProtocolVersion;
            }
            if (!string.IsNullOrWhiteSpace(request?.StudyId))
            {
                template.StudyId = request.StudyId;
            }
            if (!string.IsNullOrWhiteSpace(request?.ChangeSummary) || !string.IsNullOrWhiteSpace(request?.ChangeReason))
            {
                template.ReasonForChange = request.ChangeSummary ?? request.ChangeReason!;
            }
        }

        if (template.RequiresReconsent)
        {
            string changeSummary;
            if (!string.IsNullOrWhiteSpace(request?.ChangeSummary))
            {
                changeSummary = request.ChangeSummary;
            }
            else if (!string.IsNullOrWhiteSpace(request?.ChangeReason))
            {
                changeSummary = request.ChangeReason;
            }
            else
            {
                changeSummary = "Updated informed consent form requires re-consent.";
            }

            var reconsentEvent = new EconsentReconsentRequired(
                StudyId: template.StudyId,
                TemplateId: template.TemplateId,
                VersionIndex: template.VersionIndex,
                ChangeSummary: changeSummary,
                Channels: request?.Channels ?? new[] { "SMS", "Mobile Push", "Email" },
                ProtocolVersion: template.ProtocolVersion,
                OccurredAt: now);

            await publishEndpoint.Publish(reconsentEvent, cancellationToken);
        }

        await unitOfWork.PersistAuditedChangesAsync(cancellationToken);

        var response = new PublishTemplateResponse(
            TemplateId: template.TemplateId,
            VersionIndex: template.VersionIndex,
            IsPublished: template.IsPublished,
            RequiresReconsent: template.RequiresReconsent,
            PublishedAt: now);

        return TypedResults.Ok(response);
    }

    private async Task<ReplicatedScopeLock?> FindCoveringActiveLockAsync(
        string studyCodeOrRef,
        string siteCodeOrRef,
        string subjectPseudonym,
        CancellationToken cancellationToken)
    {
        string normalizedStudy = KernelScopeLockEconsentConsumer.StripPrefix(studyCodeOrRef, "study:");
        string normalizedSite = KernelScopeLockEconsentConsumer.StripPrefix(siteCodeOrRef, "study_site:");
        string siteNodeRef = $"study_site:{normalizedSite}";
        string normalizedEnrollment = KernelScopeLockEconsentConsumer.StripPrefix(subjectPseudonym, "enrollment:");
        string enrollmentNodeRef = $"enrollment:{normalizedEnrollment}";

        var candidates = await dbContext.ReplicatedScopeLocks
            .AsNoTracking()
            .Where(l => l.IsActive
                && l.ReleasedAt == null
                && (l.StudyCode == studyCodeOrRef || l.StudyRef == studyCodeOrRef || l.StudyRef == normalizedStudy)
                && (l.ScopeKind == "study"
                    || (l.ScopeKind == "study_site"
                        && (l.SiteCode == siteCodeOrRef || l.SiteCode == normalizedSite || l.ScopeRef == siteCodeOrRef || l.ScopeRef == siteNodeRef))
                    || (l.ScopeKind == "enrollment"
                        && (l.SubjectCode == subjectPseudonym || l.ScopeRef == subjectPseudonym || l.ScopeRef == enrollmentNodeRef))))
            .ToListAsync(cancellationToken);
        return candidates.OrderBy(l => l.AppliedAt).FirstOrDefault();
    }

    private async Task<ReplicatedScopeLock?> FindActiveStudyLockAsync(
        string studyCodeOrRef,
        CancellationToken cancellationToken)
    {
        string normalizedStudy = KernelScopeLockEconsentConsumer.StripPrefix(studyCodeOrRef, "study:");
        var candidates = await dbContext.ReplicatedScopeLocks
            .AsNoTracking()
            .Where(l => l.IsActive
                && l.ReleasedAt == null
                && l.ScopeKind == "study"
                && (l.StudyCode == studyCodeOrRef || l.StudyRef == studyCodeOrRef || l.StudyRef == normalizedStudy))
            .ToListAsync(cancellationToken);
        return candidates.OrderBy(l => l.AppliedAt).FirstOrDefault();
    }

    private static IResult LockedScopeProblem(ReplicatedScopeLock activeLock, string attemptedAction) =>
        Results.Problem(
            title: "Scope is locked",
            detail: $"Cannot {attemptedAction} while {activeLock.ScopeKind} scope is {activeLock.LockKind.ToLowerInvariant()} (lock {activeLock.LockId}).",
            statusCode: StatusCodes.Status423Locked,
            extensions: new Dictionary<string, object?>
            {
                ["error_code"] = "kernel.assertion.locked",
                ["lock_id"] = activeLock.LockId,
                ["scope_kind"] = activeLock.ScopeKind,
                ["lock_kind"] = activeLock.LockKind,
            });
}
