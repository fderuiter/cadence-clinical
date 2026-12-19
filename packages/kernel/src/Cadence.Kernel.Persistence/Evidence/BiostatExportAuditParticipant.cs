using System;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Commands;
using Cadence.Kernel.Persistence.Commands;
using Cadence.Kernel.Trust;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Kernel.Persistence.Evidence;

/// <summary>
/// Stages <see cref="BiostatExportAuditLog"/> records inside <see cref="KernelCommandTransaction"/> for
/// <see cref="ExportStudySnapshot"/> and <see cref="ExportEnrollmentCasebook"/> across <c>Committed</c>,
/// <c>Denied</c>, and <c>Refused</c> outcomes.
/// </summary>
internal sealed class BiostatExportAuditParticipant : IKernelTransactionCommitParticipant
{
    public int Order => 10;

    public async Task OnAuditAppendedAsync(KernelTransactionAuditContext context, CancellationToken cancellationToken)
    {
        var execution = context.Execution;
        var db = context.Db;

        switch (execution.Command)
        {
            case ExportStudySnapshot studyExport:
                {
                    var sha = context.Outcome == "Committed"
                        ? NormalizeSha256Hex(studyExport.Content.ContentHash, context.AuditEntryHash)
                        : context.AuditEntryHash;
                    var details = Serialize(new
                    {
                        command = execution.CommandType,
                        outcome = context.Outcome,
                        artifactId = studyExport.ArtifactId.Value,
                        artifactVersionId = studyExport.ArtifactVersionId.Value,
                        format = studyExport.Format,
                        lockFilter = studyExport.LockFilter,
                        validAt = studyExport.ValidAt,
                        knownAt = studyExport.KnownAt,
                        isUnblinded = studyExport.IncludesUnblindedData,
                        contentHash = studyExport.Content.ContentHash,
                        auditEntryHash = context.AuditEntryHash,
                        reasonForChange = studyExport.ReasonForChange,
                        failureReason = context.FailureReason,
                    });
                    db.BiostatExportAuditLogs.Add(new BiostatExportAuditLog
                    {
                        Id = Guid.CreateVersion7(execution.RecordedAt),
                        TenantId = studyExport.TenantId,
                        StudyId = studyExport.StudyId,
                        EnrollmentId = null,
                        ArtifactId = studyExport.ArtifactId,
                        ActivityId = execution.ActivityId,
                        Timestamp = execution.RecordedAt,
                        UserId = execution.Actor.Id,
                        Action = "EXPORT_STUDY_SNAPSHOT",
                        Outcome = context.Outcome,
                        Format = studyExport.Format,
                        LockFilter = studyExport.LockFilter,
                        ValidAt = studyExport.ValidAt,
                        KnownAt = studyExport.KnownAt,
                        IsUnblinded = studyExport.IncludesUnblindedData,
                        DetailsJson = details,
                        Sha256Hash = sha,
                        CreatedAt = execution.RecordedAt,
                    });
                    break;
                }

            case ExportEnrollmentCasebook casebookExport:
                {
                    var resolvedStudyId = casebookExport.StudyId;
                    if (resolvedStudyId.IsEmpty)
                    {
                        var foundStudyId = await db.Enrollments.AsNoTracking()
                            .Where(e => e.Id == casebookExport.EnrollmentId)
                            .Select(e => (StudyId?)e.StudyId)
                            .FirstOrDefaultAsync(cancellationToken)
                            .ConfigureAwait(false);
                        if (foundStudyId is { } sid)
                        {
                            resolvedStudyId = sid;
                        }
                    }

                    var sha = context.Outcome == "Committed"
                        ? NormalizeSha256Hex(casebookExport.Content.ContentHash, context.AuditEntryHash)
                        : context.AuditEntryHash;
                    var details = Serialize(new
                    {
                        command = execution.CommandType,
                        outcome = context.Outcome,
                        enrollmentId = casebookExport.EnrollmentId.Value,
                        artifactId = casebookExport.ArtifactId.Value,
                        artifactVersionId = casebookExport.ArtifactVersionId.Value,
                        format = casebookExport.Format,
                        validAt = casebookExport.ValidAt,
                        knownAt = casebookExport.KnownAt,
                        isUnblinded = casebookExport.IncludesUnblindedData,
                        contentHash = casebookExport.Content.ContentHash,
                        auditEntryHash = context.AuditEntryHash,
                        reasonForChange = casebookExport.ReasonForChange,
                        failureReason = context.FailureReason,
                    });
                    db.BiostatExportAuditLogs.Add(new BiostatExportAuditLog
                    {
                        Id = Guid.CreateVersion7(execution.RecordedAt),
                        TenantId = casebookExport.TenantId,
                        StudyId = resolvedStudyId,
                        EnrollmentId = casebookExport.EnrollmentId,
                        ArtifactId = casebookExport.ArtifactId,
                        ActivityId = execution.ActivityId,
                        Timestamp = execution.RecordedAt,
                        UserId = execution.Actor.Id,
                        Action = "EXPORT_ENROLLMENT_CASEBOOK",
                        Outcome = context.Outcome,
                        Format = casebookExport.Format,
                        LockFilter = null,
                        ValidAt = casebookExport.ValidAt,
                        KnownAt = casebookExport.KnownAt,
                        IsUnblinded = casebookExport.IncludesUnblindedData,
                        DetailsJson = details,
                        Sha256Hash = sha,
                        CreatedAt = execution.RecordedAt,
                    });
                    break;
                }
        }
    }

    private static string Serialize(object value) =>
        JsonSerializer.Serialize(value, KernelCommandPipelineJson.Options);

    private static string NormalizeSha256Hex(string? candidate, string fallback)
    {
        if (string.IsNullOrWhiteSpace(candidate))
        {
            return fallback;
        }

        var trimmed = candidate.StartsWith(ContentHash.Prefix, StringComparison.OrdinalIgnoreCase)
            ? candidate[ContentHash.Prefix.Length..]
            : candidate;
        return trimmed.Length <= 64 ? trimmed : trimmed[..64];
    }
}
