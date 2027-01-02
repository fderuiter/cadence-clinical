using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.Domain;
using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Execution;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Time;
using Cadence.Kernel;
using Cadence.Kernel.Execution;
using Cadence.Products.Beacon.Consent;
using Cadence.Products.Beacon.Contracts;
using Cadence.Products.Beacon.Persistence;
using Cadence.Products.Beacon.Subjects;

using MassTransit;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Cadence.Products.Beacon.Consumers;

/// <summary>Thrown when <see cref="EConsentCompletedConsumer"/> rejects a message for missing posture, lock, or timestamp.</summary>
public sealed class ConsentEventRejectedException(string message) : Exception(message);

/// <summary>
/// Consumes <see cref="EConsentCompletedEvent"/> messages in Beacon to auto-create/enroll subjects and
/// backfill their consent records under <c>svc:econsent-consumer</c>.
/// @req:PRD-SUB-001
/// </summary>
public sealed class EConsentCompletedConsumer(
    BeaconDbContext db,
    IGxPClock clock,
    IGxPMerkleAuditService<BeaconDbContext> auditService,
    IServiceProvider serviceProvider,
    ILogger<EConsentCompletedConsumer> logger,
    IGxPEnrollmentService? enrollmentService = null,
    ISiteActivationGate? siteActivationGate = null,
    IGxPClinicalWriteLock? writeLock = null) : IConsumer<EConsentCompletedEvent>
{
    public const string ServiceActorId = "svc:econsent-consumer";
    public const string DefaultReason = "Automated eConsent completion processing";

    public async Task Consume(ConsumeContext<EConsentCompletedEvent> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        EConsentCompletedEvent msg = context.Message;

        if (string.IsNullOrWhiteSpace(msg.SubjectKey) || string.IsNullOrWhiteSpace(msg.StudyKey))
        {
            logger.LogWarning("Dropping malformed EConsentCompletedEvent missing subject or study identifier.");
            return;
        }

        if (!msg.SignedAt.HasValue)
        {
            throw new ConsentEventRejectedException("EConsentCompletedEvent requires SignedAt timestamp.");
        }

        ValidateTenantPosture(context.Headers);
        ClinicalTenantId tenantId = ResolveTenantId(context.Headers);
        string studyKey = msg.StudyKey.Trim();
        string? siteKey = string.IsNullOrWhiteSpace(msg.SiteKey) ? null : msg.SiteKey.Trim();
        string subjectKey = msg.SubjectKey.Trim();

        if (writeLock is not null
            && !await writeLock.IsWritableAsync(studyKey, siteKey, subjectKey, context.CancellationToken).ConfigureAwait(false))
        {
            throw new ConsentEventRejectedException($"Clinical scope for study '{studyKey}' is locked.");
        }

        using IDisposable? actorScope = TryBeginServiceAuditScope(serviceProvider, ServiceActorId, DefaultReason);

        await db.ExecuteGxPProductWriteAsync<bool>(async ct =>
        {
            var studyCode = new BeaconStudyCode(studyKey);
            var subjectCode = new BeaconSubjectCode(subjectKey);
            BeaconSiteCode? siteCode = siteKey is null ? null : new BeaconSiteCode(siteKey);
            DateTimeOffset now = clock.UtcNow;

            ClinicalSubject? subject = await db.ClinicalSubjects
                .FirstOrDefaultAsync(s => s.TenantId == tenantId && s.SubjectCode == subjectCode, ct)
                .ConfigureAwait(false);

            var caller = new GxPCallerContext(
                ServiceActorId,
                tenantId,
                new HashSet<string>(["econsent_service"], StringComparer.OrdinalIgnoreCase),
                siteCode is { } sc ? new HashSet<string>([sc.Value], StringComparer.OrdinalIgnoreCase) : new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
                new HashSet<string>([studyCode.Value], StringComparer.OrdinalIgnoreCase),
                false,
                null);

            var gate = new BeaconEligibilityGate(db);
            if (subject is not null)
            {
                await gate.LockSubjectAsync(subject, ct).ConfigureAwait(false);
            }
            else
            {
                int? maxIdx = await db.ClinicalSubjects
                    .Where(s => s.TenantId == tenantId && s.StudyCode == studyCode)
                    .Select(s => (int?)s.EnrollmentIndex)
                    .MaxAsync(ct)
                    .ConfigureAwait(false);
                int nextIdx = maxIdx.HasValue ? maxIdx.Value + 1 : 0;

                bool canAutoEnroll = false;
                if (siteCode is { } assigned && siteActivationGate is not null)
                {
                    SiteActivationStatus activation = await siteActivationGate
                        .IsSiteActivatedAsync(TenantId.FromGuid(tenantId.Value), studyCode.Value, assigned.Value, ct)
                        .ConfigureAwait(false);
                    if (!activation.IsActivated)
                    {
                        throw new ConsentEventRejectedException(
                            activation.Reason ?? $"Site '{assigned.Value}' in study '{studyCode.Value}' is not active; Atlas 6-facet greenlight and site activation are required.");
                    }

                    canAutoEnroll = true;
                }

                Guid? kernelId = null;
                if (siteCode is { } assignedSite && enrollmentService is not null)
                {
                    Guid candidate = Guid.CreateVersion7();
                    GxPEnrollmentRecord enrolled = await enrollmentService.ScreenAsync(
                        caller,
                        new GxPScreenEnrollmentRequest(
                            tenantId,
                            BeaconSubjectService.ToKernelStudyId(studyCode.Value),
                            BeaconSubjectService.ToKernelSiteId(assignedSite.Value),
                            new ClinicalParticipantId(candidate),
                            subjectCode.Value,
                            DefaultReason,
                            msg.SignedAt,
                            candidate),
                        ct).ConfigureAwait(false);
                    kernelId = enrolled.EnrollmentId;
                }

                subject = ClinicalSubject.Create(
                    tenantId, subjectCode, studyCode, siteCode, nextIdx, encryptedDemographics: null, stratFactors: null, kernelId);
                subject.CreatedAt = now.UtcDateTime;
                subject.CreatedBy = ServiceActorId;
                subject.ReasonForChange = DefaultReason;

                if (canAutoEnroll)
                {
                    subject.TransitionTo(SubjectState.Enrolled);
                }

                await db.ClinicalSubjects.AddAsync(subject, ct).ConfigureAwait(false);
            }

            var pvRef = new ProtocolVersionRef(studyCode, msg.VersionTag.Trim(), msg.VersionIndex);
            List<SubjectConsent> subjectConsents = await db.SubjectConsents
                .Where(c => c.TenantId == tenantId && c.SubjectCode == subjectCode)
                .ToListAsync(ct)
                .ConfigureAwait(false);

            SubjectConsent? existingConsent = subjectConsents.FirstOrDefault(
                c => c.ProtocolVersion.StudyCode == studyCode
                    && c.ProtocolVersion.VersionIndex == msg.VersionIndex);

            if (existingConsent is null)
            {
                var consent = SubjectConsent.Create(
                    tenantId, subjectCode, pvRef, icfSigned: true, msg.SignedAt, requiresReconsent: false, isPaperOverride: false);
                consent.CreatedAt = now.UtcDateTime;
                consent.CreatedBy = ServiceActorId;
                consent.ReasonForChange = DefaultReason;
                await db.SubjectConsents.AddAsync(consent, ct).ConfigureAwait(false);
                subjectConsents.Add(consent);
            }
            else
            {
                existingConsent.MergeOrUpdate(icfSigned: true, msg.SignedAt, requiresReconsent: false, isPaperOverride: false, pvRef);
                existingConsent.ReasonForChange = DefaultReason;
            }

            if (subject.StudyCode == studyCode)
            {
                await gate.SatisfyRecordedSignatureAsync(subject, pvRef, msg.SignedAt, subjectConsents, DefaultReason, now, ct).ConfigureAwait(false);
            }

            await auditService.StageAppendAsync(db, new GxPAuditEntryInput(
                tenantId,
                ServiceActorId,
                "ECONSENT_COMPLETED",
                nameof(ClinicalSubject),
                subject.Id.ToString(),
                DefaultReason,
                JsonSerializer.Serialize(new
                {
                    subject_id = subjectCode.Value,
                    study_id = studyCode.Value,
                    version_tag = msg.VersionTag,
                    version_index = msg.VersionIndex,
                    signed_at = msg.SignedAt,
                }),
                now), ct).ConfigureAwait(false);

            return true;
        }, context.CancellationToken).ConfigureAwait(false);
    }

    private static void ValidateTenantPosture(Headers headers)
    {
        if (headers.TryGetHeader("X-Tenant-Read-Only", out object? readOnlyRaw)
            && string.Equals(readOnlyRaw?.ToString(), "true", StringComparison.OrdinalIgnoreCase))
        {
            throw new ConsentEventRejectedException("Tenant is in read-only posture.");
        }

        if (headers.TryGetHeader("X-Tenant-Product-Families", out object? familiesRaw))
        {
            string families = familiesRaw?.ToString() ?? string.Empty;
            var set = families.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            bool hasCaptureAndEngage = set.Contains("Capture") && set.Contains("Engage");
            bool hasBeaconAndFolio = set.Contains("Beacon");
            if (!hasCaptureAndEngage && !hasBeaconAndFolio)
            {
                throw new ConsentEventRejectedException("Tenant does not entitle Engage/Beacon consent ingestion.");
            }
        }
    }

    private static ClinicalTenantId ResolveTenantId(Headers headers)
    {
        if (!headers.TryGetHeader("X-Tenant-Id", out object? raw))
        {
            throw new ConsentEventRejectedException("EConsentCompletedEvent requires a non-empty X-Tenant-Id header.");
        }

        string? text = raw?.ToString()?.Trim();
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new ConsentEventRejectedException("EConsentCompletedEvent requires a non-empty X-Tenant-Id header.");
        }

        if (Guid.TryParse(text, out Guid parsed))
        {
            if (parsed == Guid.Empty)
            {
                throw new ConsentEventRejectedException("EConsentCompletedEvent requires a non-empty X-Tenant-Id header.");
            }

            return new ClinicalTenantId(parsed);
        }

        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes($"tenant:{text.ToLowerInvariant()}"));
        Span<byte> bytes = hash.AsSpan(0, 16);
        bytes[6] = (byte)((bytes[6] & 0x0F) | 0x50);
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);
        return new ClinicalTenantId(new Guid(bytes));
    }

    private static IDisposable? TryBeginServiceAuditScope(IServiceProvider sp, string actorId, string reason)
    {
        Type? scopeInterface = Type.GetType("Cadence.Database.Audit.IAuditActorScope, Cadence.Database");
        if (scopeInterface is null)
        {
            return null;
        }

        object? svc = sp.GetService(scopeInterface);
        MethodInfo? begin = scopeInterface.GetMethod("BeginScope", [typeof(string), typeof(string)]);
        return begin?.Invoke(svc, [actorId, reason]) as IDisposable;
    }
}
