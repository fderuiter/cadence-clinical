using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Apps.Knowledge.Domain;
using Cadence.Apps.Knowledge.Endpoints;
using Cadence.Compliance;
using Cadence.Database.Temporal;
using Cadence.Database.Tenancy;
using Cadence.Kernel;
using Cadence.Kernel.Tenancy;
using Cadence.Security.Authentication;
using Cadence.Security.DependencyInjection;
using Cadence.Security.Rbac;

using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Cadence.Apps.Knowledge.Application;

public sealed partial class TrainingCurriculumService
{
    public async Task<IResult> ListAssignmentsAsync(
        string? studyId,
        string? siteId,
        string? userId,
        string? status,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!ClinicalScopeGuard.ResolveStudyAndSiteFilters(httpContext, studyId, siteId, out var studies, out _, out var denied))
        {
            return denied!;
        }

        var query = dbContext.TrainingAssignments.AsNoTracking();
        if (studies != null)
        {
            var allowedStudies = studies.Select(s => new KernelStudyCode(s)).ToList();
            query = query.Where(a => allowedStudies.Contains(a.StudyId));
        }

        if (!string.IsNullOrEmpty(studyId))
        {
            var targetStudy = new KernelStudyCode(studyId);
            query = query.Where(a => a.StudyId == targetStudy);
        }

        if (!string.IsNullOrEmpty(siteId))
        {
            var targetSite = new KernelSiteCode(siteId);
            query = query.Where(a => a.SiteId == targetSite);
        }

        if (!string.IsNullOrEmpty(userId))
        {
            query = query.Where(a => a.UserId == userId);
        }

        if (!string.IsNullOrEmpty(status))
        {
            query = query.Where(a => a.Status == status);
        }

        var list = (await query.ToListAsync(cancellationToken))
            .Where(a => ClinicalScopeGuard.CanAccessSite(httpContext, a.SiteId.Value))
            .ToList();
        var dtos = list.Select(ToAssignmentDto).ToList();

        return TypedResults.Ok(dtos);
    }

    public async Task<IResult> ListArchivedDutyEndorsementsAsync(
        string? studyId,
        string? siteId,
        string? status,
        DateTimeOffset? validAt,
        DateTimeOffset? knownAt,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!ClinicalScopeGuard.ResolveStudyAndSiteFilters(httpContext, studyId, siteId, out var studies, out _, out var denied))
        {
            return denied!;
        }

        if (validAt is not null || knownAt is not null)
        {
            DateTimeOffset now = clock.UtcNow;
            var periods = await dbContext.ArchivedDutyEndorsementPeriods
                .AsNoTracking()
                .QueryAsOfAsync(dbContext, validAt ?? now, knownAt ?? now, cancellationToken);
            var historicalDtos = periods
                .Where(p => MatchesArchiveFilter(p.StudyId, p.SiteId, p.Status, studies, studyId, siteId, status, httpContext))
                .OrderBy(p => p.SiteId.Raw, StringComparer.Ordinal)
                .ThenBy(p => p.StaffUserId, StringComparer.Ordinal)
                .ThenBy(p => p.EndorsementId, StringComparer.Ordinal)
                .Select(ToArchivedPeriodDto)
                .ToList();
            return TypedResults.Ok(historicalDtos);
        }

        var snapshots = await dbContext.ArchivedDutyEndorsements.AsNoTracking().ToListAsync(cancellationToken);
        var currentDtos = snapshots
            .Where(e => MatchesArchiveFilter(e.StudyId, e.SiteId, e.Status, studies, studyId, siteId, status, httpContext))
            .OrderByDescending(e => e.CreatedAt)
            .ThenBy(e => e.Id, StringComparer.Ordinal)
            .Select(ToArchivedSnapshotDto)
            .ToList();
        return TypedResults.Ok(currentDtos);
    }

    public async Task<IResult> GetAssignmentDetailAsync(
        string assignmentId,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        var asn = await dbContext.TrainingAssignments.AsNoTracking().FirstOrDefaultAsync(a => a.Id == assignmentId, cancellationToken);
        if (asn == null
            || !CallerScope.CanAccessStudy(httpContext, asn.StudyId.Value)
            || !ClinicalScopeGuard.CanAccessSite(httpContext, asn.SiteId.Value))
        {
            return TypedResults.Problem($"Assignment '{assignmentId}' not found.", statusCode: StatusCodes.Status404NotFound);
        }

        return TypedResults.Ok(ToAssignmentDto(asn));
    }

    public async Task<IResult> CompleteAssignmentAsync(
        string assignmentId,
        CompleteTrainingAssignmentRequest request,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (httpContext.VerifiedSigToken() is null)
        {
            return TypedResults.Problem(
                "Electronic signature step-up token (X-Sig-Token) is required to attest protocol training completion.",
                statusCode: StatusCodes.Status401Unauthorized);
        }

        if (request?.SignaturePayload is null || string.IsNullOrWhiteSpace(request.SignaturePayload.Meaning))
        {
            return TypedResults.Problem(
                "21 CFR Part 11 signature meaning is required.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        string actorId = CallerScope.RequiredUserId(httpContext, "An admitted training attestation has no signed caller.");
        string actorRole = CallerScope.Roles(httpContext);

        var assignment = await dbContext.TrainingAssignments.FirstOrDefaultAsync(a => a.Id == assignmentId, cancellationToken);
        if (assignment == null
            || !CallerScope.CanAccessStudy(httpContext, assignment.StudyId.Value)
            || !ClinicalScopeGuard.CanAccessSite(httpContext, assignment.SiteId.Value))
        {
            return TypedResults.Problem($"Assignment '{assignmentId}' not found.", statusCode: StatusCodes.Status404NotFound);
        }

        if (!string.Equals(actorId, assignment.UserId, StringComparison.OrdinalIgnoreCase))
        {
            return TypedResults.Problem(
                "21 CFR Part 11 personal training attestation requires the assigned staff member to sign their own completion record.",
                statusCode: StatusCodes.Status403Forbidden);
        }

        if (string.Equals(assignment.Status, "COMPLETED", StringComparison.OrdinalIgnoreCase))
        {
            return TypedResults.Problem(
                $"Assignment '{assignmentId}' has already been completed and sealed.",
                statusCode: StatusCodes.Status409Conflict);
        }

        var curriculum = await dbContext.TrainingCurricula.AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == assignment.CurriculumId, cancellationToken);
        if (curriculum == null)
        {
            return TypedResults.Problem(
                $"Curriculum '{assignment.CurriculumId}' for assignment '{assignmentId}' was not found.",
                statusCode: StatusCodes.Status404NotFound);
        }

        var quizQuestions = DeserializeList<TrainingQuizQuestionDto>(curriculum.QuizQuestionsJson);
        double passingScore = curriculum.PassingScore > 0 ? curriculum.PassingScore : 0.8;
        double score = EvaluateQuizScore(quizQuestions, request.QuizAnswers);
        if (quizQuestions.Count > 0 && score < passingScore)
        {
            return TypedResults.Problem(
                $"Quiz score {score:P0} is below the required passing threshold ({passingScore:P0}) for '{curriculum.Title}'.",
                statusCode: StatusCodes.Status422UnprocessableEntity);
        }

        var now = clock.UtcNow;
        string studyCode = assignment.StudyId.Value;
        string siteCode = assignment.SiteId.Value;
        string meaning = request.SignaturePayload.Meaning.Trim();
        string reason = string.IsNullOrWhiteSpace(request.SignaturePayload.ReasonForChange)
            ? $"Completed protocol training curriculum '{curriculum.Title}' ({curriculum.ProtocolVersion})"
            : request.SignaturePayload.ReasonForChange.Trim();

        byte[] signedPdfBytes = BuildSignedCertificatePdf(
            assignment,
            curriculum,
            actorId,
            actorRole,
            meaning,
            score,
            now);
        string sha256Seal = Convert.ToHexStringLower(SHA256.HashData(signedPdfBytes));

        var (tenantId, tenantCode) = await ResolveTenantContextAsync(httpContext, cancellationToken);
        string etmfDocId = await etmfClient.IngestTrainingCertificateAsync(
            tenantCode,
            studyCode,
            siteCode,
            assignment.Id,
            signedPdfBytes,
            reason,
            cancellationToken);

        var kernelRegistration = await kernelTrustClient.RegisterTrainingQualificationAsync(
            tenantId,
            tenantCode,
            studyCode,
            curriculum.ProtocolVersionNumber > 0 ? curriculum.ProtocolVersionNumber : ParseVersionNumber(curriculum.ProtocolVersion),
            string.IsNullOrWhiteSpace(curriculum.QualificationCode) ? "protocol_training" : curriculum.QualificationCode,
            assignment.UserId,
            $"TMF 05.02.04 Certificate - {curriculum.Title} ({assignment.UserId})",
            sha256Seal,
            signedPdfBytes.LongLength,
            etmfDocId,
            now,
            reason,
            $"training-complete:{assignment.Id}",
            cancellationToken);

        assignment.Status = "COMPLETED";
        assignment.QuizScore = Math.Round(score, 4);
        if (request.TimeSpentSeconds is > 0)
        {
            assignment.TimeSpentSeconds = request.TimeSpentSeconds.Value;
        }

        assignment.CompletedAt = now;
        assignment.EtmfDocumentId = etmfDocId;
        assignment.KernelArtifactVersionRef = kernelRegistration.ArtifactVersionRef;
        assignment.KernelQualificationRef = kernelRegistration.QualificationRef;
        assignment.ReasonForChange = reason;

        var cert = new TrainingCertificate
        {
            Id = Guid.NewGuid().ToString(),
            TenantId = tenantId,
            AssignmentId = assignment.Id,
            BatchTransactionId = assignment.BatchTransactionId,
            SignerName = actorId,
            SignerRole = actorRole,
            Meaning = meaning,
            Sha256Seal = sha256Seal,
            EtmfArtifactId = "05.02.04",
            EtmfDocumentId = etmfDocId,
            KernelArtifactVersionRef = kernelRegistration.ArtifactVersionRef,
            KernelQualificationRef = kernelRegistration.QualificationRef,
            CreatedAt = now,
        };
        dbContext.TrainingCertificates.Add(cert);

        dbContext.OrgAuditLogs.Add(new OrgAuditLog
        {
            Id = Guid.NewGuid().ToString(),
            Timestamp = now,
            ActorId = actorId,
            ActorRole = actorRole,
            Action = "training.assignment.complete",
            RecordId = assignment.Id,
            BatchTransactionId = assignment.BatchTransactionId,
            Details = $"Completed assignment {assignment.Id} (score={score:P0}), filed eTMF 05.02.04 {etmfDocId}, recorded Kernel {kernelRegistration.QualificationRef}.",
            ReasonForChange = reason,
        });

        await unitOfWork.PersistAuditedChangesAsync(cancellationToken);

        return TypedResults.Ok(new CompleteTrainingAssignmentResponse(
            ToAssignmentDto(assignment),
            assignment.QuizScore ?? score,
            passingScore,
            sha256Seal,
            "05.02.04",
            etmfDocId,
            kernelRegistration.ArtifactVersionRef,
            kernelRegistration.QualificationRef,
            now));
    }

    private byte[] BuildSignedCertificatePdf(
        TrainingAssignment assignment,
        TrainingCurriculum curriculum,
        string signerId,
        string signerRole,
        string meaning,
        double score,
        DateTimeOffset completedAt)
    {
        var pdf = new StringBuilder();
        pdf.AppendLine("%PDF-1.7");
        pdf.AppendLine("% Cadence Clinical 21 CFR Part 11 Site Staff Qualification and Training Record (TMF 05.02.04)");
        pdf.AppendLine("================================================================================");
        pdf.AppendLine("          SITE STAFF QUALIFICATION AND TRAINING CERTIFICATE (05.02.04)          ");
        pdf.AppendLine("================================================================================");
        pdf.AppendLine($"Assignment ID     : {assignment.Id}");
        pdf.AppendLine($"Study Code        : {assignment.StudyId.Value}");
        pdf.AppendLine($"Site Code         : {assignment.SiteId.Value}");
        pdf.AppendLine($"Curriculum        : {curriculum.Title} (Protocol {curriculum.ProtocolVersion})");
        pdf.AppendLine($"Qualification Code: {curriculum.QualificationCode}");
        pdf.AppendLine($"Trainee           : {assignment.UserName} ({assignment.UserId})");
        pdf.AppendLine($"Signer            : {signerId} ({signerRole})");
        pdf.AppendLine($"Signature Meaning : {meaning}");
        pdf.AppendLine($"Quiz Score        : {score:P0}");
        pdf.AppendLine($"Completed At (UTC): {completedAt:O}");
        pdf.AppendLine("================================================================================");
        pdf.AppendLine("%%EOF");

        byte[] rawPdf = Encoding.UTF8.GetBytes(pdf.ToString().TrimEnd());
        var (cert, key) = Pkcs7Signer.GenerateSigningCredentials(signerId, clock);
        var signer = new Pkcs7Signer(cert, key);
        return signer.SignPdf(rawPdf);
    }

    private static double EvaluateQuizScore(
        IReadOnlyList<TrainingQuizQuestionDto> questions,
        IReadOnlyList<QuizAnswerDto>? answers)
    {
        if (questions.Count == 0)
        {
            return 1.0;
        }

        if (answers is null || answers.Count == 0)
        {
            return 0.0;
        }

        var byQuestion = answers
            .Where(a => !string.IsNullOrWhiteSpace(a.QuestionId))
            .GroupBy(a => a.QuestionId, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First().SelectedOptionId, StringComparer.Ordinal);

        int correct = 0;
        foreach (var question in questions)
        {
            if (byQuestion.TryGetValue(question.Id, out string? selected)
                && string.Equals(selected, question.CorrectOptionId, StringComparison.Ordinal))
            {
                correct++;
            }
        }

        return (double)correct / questions.Count;
    }

    private static int ParseVersionNumber(string? protocolVersion)
    {
        if (string.IsNullOrWhiteSpace(protocolVersion))
        {
            return 1;
        }

        string digits = new(protocolVersion.Trim().TakeWhile(char.IsDigit).ToArray());
        return int.TryParse(digits, out int parsed) && parsed > 0 ? parsed : 1;
    }

    private static async Task<(TenantId TenantId, string? TenantCode)> ResolveTenantContextAsync(
        HttpContext httpContext,
        CancellationToken ct)
    {
        string? rawHeader = httpContext.Request.Headers[GatewayHeaders.TenantId].FirstOrDefault();
        if (string.IsNullOrWhiteSpace(rawHeader))
        {
            rawHeader = httpContext.User.FindFirst("tenant_id")?.Value;
        }

        if (httpContext.RequestServices?.GetService<ICurrentTenantAccessor>() is { } accessor)
        {
            Guid? guid = await accessor.GetCurrentTenantIdAsync(ct);
            if (guid is { } g && g != Guid.Empty)
            {
                return (TenantId.FromGuid(g), rawHeader);
            }
        }

        if (!string.IsNullOrWhiteSpace(rawHeader))
        {
            if (Guid.TryParse(rawHeader, out Guid parsed) && parsed != Guid.Empty)
            {
                return (TenantId.FromGuid(parsed), rawHeader);
            }

            return (TenantId.FromGuid(DeterministicTenantCodeResolver.ComputeDeterministicGuid(rawHeader.Trim())), rawHeader.Trim());
        }

        return (TenantId.FromGuid(DeterministicTenantCodeResolver.ComputeDeterministicGuid("tenant-test")), "tenant-test");
    }

    private static TrainingCurriculumDto ToCurriculumDto(TrainingCurriculum c) =>
        new(
            c.Id,
            c.StudyId,
            c.ProtocolVersion,
            c.ProtocolVersionNumber > 0 ? c.ProtocolVersionNumber : 1,
            string.IsNullOrWhiteSpace(c.QualificationCode) ? "protocol_training" : c.QualificationCode,
            c.PassingScore > 0 ? c.PassingScore : 0.8,
            c.Title,
            c.Description,
            DeserializeList<TrainingModuleDto>(c.ModulesJson),
            DeserializeList<TrainingQuizQuestionDto>(c.QuizQuestionsJson),
            c.IsActive,
            c.CreatedAt);

    private static TrainingAssignmentDto ToAssignmentDto(TrainingAssignment a) =>
        new(
            a.Id,
            a.CurriculumId,
            a.StudyId,
            a.SiteId,
            a.UserId,
            a.UserName,
            a.UserRole,
            a.Status,
            a.BatchTransactionId,
            a.QuizScore,
            a.TimeSpentSeconds,
            a.CompletedAt,
            a.EtmfDocumentId,
            a.KernelArtifactVersionRef,
            a.KernelQualificationRef,
            a.CreatedAt);

    private static bool MatchesArchiveFilter(
        KernelStudyCode rowStudy,
        KernelSiteCode rowSite,
        string rowStatus,
        IReadOnlyCollection<string>? callerStudies,
        string? studyFilter,
        string? siteFilter,
        string? statusFilter,
        HttpContext httpContext) =>
        (callerStudies is null || callerStudies.Contains(rowStudy.Raw, StringComparer.Ordinal))
        && (string.IsNullOrEmpty(studyFilter) || string.Equals(rowStudy.Raw, studyFilter, StringComparison.Ordinal))
        && (string.IsNullOrEmpty(siteFilter) || string.Equals(rowSite.Raw, siteFilter, StringComparison.Ordinal))
        && (string.IsNullOrEmpty(statusFilter) || string.Equals(rowStatus, statusFilter, StringComparison.OrdinalIgnoreCase))
        && ClinicalScopeGuard.CanAccessSite(httpContext, rowSite.Raw);

    private static ArchivedDutyEndorsementDto ToArchivedSnapshotDto(ArchivedDutyEndorsement e) =>
        new(
            e.Id,
            e.StudyId,
            e.SiteId,
            e.StaffUserId,
            e.StaffName,
            e.StaffRole,
            e.TaskCode,
            e.Duties,
            e.Status,
            e.SignedOff,
            e.PiSignatureHash,
            e.PiApprovedAt,
            e.BatchTransactionId,
            e.CreatedAt,
            e.CreatedBy,
            ReasonForChange: null,
            ValidFrom: null,
            ValidTo: null,
            RecordedFrom: null,
            RecordedTo: null);

    private static ArchivedDutyEndorsementDto ToArchivedPeriodDto(ArchivedDutyEndorsementPeriod p) =>
        new(
            p.EndorsementId,
            p.StudyId,
            p.SiteId,
            p.StaffUserId,
            p.StaffName,
            p.StaffRole,
            p.TaskCode,
            p.Duties,
            p.Status,
            p.SignedOff,
            p.PiSignatureHash,
            p.PiApprovedAt,
            p.BatchTransactionId,
            CreatedAt: null,
            p.CreatedBy,
            p.ReasonForChange,
            p.ValidPeriod.LowerBoundInfinite ? null : p.ValidPeriod.LowerBound,
            p.ValidPeriod.UpperBoundInfinite ? null : p.ValidPeriod.UpperBound,
            p.RecordedPeriod.LowerBoundInfinite ? null : p.RecordedPeriod.LowerBound,
            p.RecordedPeriod.UpperBoundInfinite ? null : p.RecordedPeriod.UpperBound);

    private static List<T> DeserializeList<T>(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        return JsonSerializer.Deserialize<List<T>>(json, JsonOptions) ?? [];
    }
}
