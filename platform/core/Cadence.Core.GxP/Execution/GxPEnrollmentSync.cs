using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Commands;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Time;
using Cadence.Database.Tenancy;
using Cadence.Kernel;
using Cadence.Kernel.Execution;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Cadence.Core.GxP.Execution;

/// <summary>Canonical participant enrollment lifecycle states in Cadence Core (spec §7.4).</summary>
public enum GxPEnrollmentStatus
{
    /// <summary>Consented and undergoing eligibility screening.</summary>
    Screening,
    /// <summary>Did not meet protocol eligibility criteria; terminal.</summary>
    ScreenFailed,
    /// <summary>Confirmed eligible and assigned a gap-free study enrollment number.</summary>
    Enrolled,
    /// <summary>Assigned to a treatment arm via randomization.</summary>
    Randomized,
    /// <summary>Actively receiving study intervention or follow-up.</summary>
    Active,
    /// <summary>Completed the study as planned; terminal.</summary>
    Completed,
    /// <summary>Withdrawn prior to study completion; terminal.</summary>
    Withdrawn,
}

/// <summary>Canonical Core enrollment projection synchronized across Folio, Assure, and Core.</summary>
/// <param name="EnrollmentId">Unique enrollment identifier.</param>
/// <param name="TenantId">Owning tenant identifier.</param>
/// <param name="StudyId">Owning study identifier.</param>
/// <param name="SiteId">Owning clinical site identifier.</param>
/// <param name="ParticipantId">Pseudonymous participant identifier.</param>
/// <param name="SubjectCode">Study-scoped subject code.</param>
/// <param name="Status">Current lifecycle disposition.</param>
/// <param name="EnrollmentNumber">Gap-free study enrollment number assigned upon entering <see cref="GxPEnrollmentStatus.Enrolled"/>.</param>
/// <param name="StatusSinceUtc">Effective UTC timestamp of the current status.</param>
/// <param name="AuditBlockHash">Merkle audit chain block hash of the latest state transition.</param>
/// <param name="VersionIndex">Optimistic concurrency revision counter.</param>
public sealed record GxPEnrollmentRecord(
    Guid EnrollmentId, ClinicalTenantId TenantId, ClinicalStudyId StudyId, ClinicalSiteId SiteId,
    ClinicalParticipantId ParticipantId, string SubjectCode, GxPEnrollmentStatus Status,
    int? EnrollmentNumber, DateTimeOffset StatusSinceUtc, string AuditBlockHash, long VersionIndex);

/// <summary>Request to register a participant screening enrollment in Cadence Core.</summary>
/// <param name="TenantId">Owning tenant identifier.</param>
/// <param name="StudyId">Owning study identifier.</param>
/// <param name="SiteId">Owning clinical site identifier.</param>
/// <param name="ParticipantId">Pseudonymous participant identifier.</param>
/// <param name="SubjectCode">Study-scoped subject code.</param>
/// <param name="ReasonForChange">Mandatory 21 CFR Part 11 reason for change.</param>
/// <param name="ScreenedAtUtc">Optional screening timestamp in UTC; defaults to the injected GxP clock.</param>
/// <param name="EnrollmentId">Optional deterministic enrollment identifier; generated as UUIDv7 when absent.</param>
public sealed record GxPScreenEnrollmentRequest(
    ClinicalTenantId TenantId, ClinicalStudyId StudyId, ClinicalSiteId SiteId, ClinicalParticipantId ParticipantId,
    string SubjectCode, string ReasonForChange, DateTimeOffset? ScreenedAtUtc = null, Guid? EnrollmentId = null);

/// <summary>Request to transition an existing Core enrollment to a new lifecycle status.</summary>
/// <param name="TenantId">Owning tenant identifier.</param>
/// <param name="EnrollmentId">Target enrollment identifier.</param>
/// <param name="TargetStatus">Target lifecycle status.</param>
/// <param name="ReasonForChange">Mandatory 21 CFR Part 11 reason for change.</param>
/// <param name="EffectiveAtUtc">Optional effective UTC timestamp; defaults to the injected GxP clock.</param>
public sealed record GxPChangeEnrollmentStatusRequest(
    ClinicalTenantId TenantId, Guid EnrollmentId, GxPEnrollmentStatus TargetStatus,
    string ReasonForChange, DateTimeOffset? EffectiveAtUtc = null);

/// <summary>Audited GxP command to create a screening enrollment in Core.</summary>
/// <param name="TenantId">Tenant scope identifier.</param>
/// <param name="StudyId">Study identifier.</param>
/// <param name="SiteId">Clinical site identifier.</param>
/// <param name="ParticipantId">Pseudonymous participant identifier.</param>
/// <param name="SubjectCode">Study-scoped subject code.</param>
/// <param name="ActorId">Authenticated non-system actor identifier.</param>
/// <param name="ReasonForChange">Mandatory 21 CFR Part 11 reason for change.</param>
/// <param name="ScreenedAtUtc">Optional screening timestamp in UTC.</param>
/// <param name="EnrollmentId">Optional deterministic enrollment identifier.</param>
/// <param name="IdempotencyKey">Optional idempotency key for safe retries.</param>
public sealed record ScreenEnrollmentCommand(
    ClinicalTenantId TenantId, ClinicalStudyId StudyId, ClinicalSiteId SiteId, ClinicalParticipantId ParticipantId,
    string SubjectCode, string ActorId, string ReasonForChange,
    DateTimeOffset? ScreenedAtUtc = null, Guid? EnrollmentId = null, string? IdempotencyKey = null) : IGxPCommand<GxPEnrollmentRecord>;

/// <summary>Audited GxP command to transition a Core enrollment's lifecycle status.</summary>
/// <param name="TenantId">Tenant scope identifier.</param>
/// <param name="EnrollmentId">Target enrollment identifier.</param>
/// <param name="TargetStatus">Target lifecycle status.</param>
/// <param name="ActorId">Authenticated non-system actor identifier.</param>
/// <param name="ReasonForChange">Mandatory 21 CFR Part 11 reason for change.</param>
/// <param name="EffectiveAtUtc">Optional effective timestamp in UTC.</param>
/// <param name="IdempotencyKey">Optional idempotency key for safe retries.</param>
public sealed record ChangeEnrollmentStatusCommand(
    ClinicalTenantId TenantId, Guid EnrollmentId, GxPEnrollmentStatus TargetStatus,
    string ActorId, string ReasonForChange,
    DateTimeOffset? EffectiveAtUtc = null, string? IdempotencyKey = null) : IGxPCommand<GxPEnrollmentRecord>;

/// <summary>Canonical enrollment transition rules mirroring <c>EnrollmentTransitions</c> (spec §7.4).</summary>
public static class GxPEnrollmentTransitions
{
    /// <summary>Returns true when moving from <paramref name="from"/> to <paramref name="to"/> is permitted.</summary>
    /// <param name="from">Current enrollment status.</param>
    /// <param name="to">Requested target status.</param>
    public static bool IsAllowed(GxPEnrollmentStatus from, GxPEnrollmentStatus to) => (from, to) switch
    {
        (GxPEnrollmentStatus.Screening, GxPEnrollmentStatus.ScreenFailed or GxPEnrollmentStatus.Enrolled or GxPEnrollmentStatus.Withdrawn) => true,
        (GxPEnrollmentStatus.Enrolled, GxPEnrollmentStatus.Randomized or GxPEnrollmentStatus.Active or GxPEnrollmentStatus.Withdrawn) => true,
        (GxPEnrollmentStatus.Randomized, GxPEnrollmentStatus.Active or GxPEnrollmentStatus.Withdrawn) => true,
        (GxPEnrollmentStatus.Active, GxPEnrollmentStatus.Completed or GxPEnrollmentStatus.Withdrawn) => true,
        _ => false,
    };

    /// <summary>Returns true for terminal statuses (<see cref="GxPEnrollmentStatus.ScreenFailed"/>, <see cref="GxPEnrollmentStatus.Completed"/>, <see cref="GxPEnrollmentStatus.Withdrawn"/>).</summary>
    /// <param name="status">Status to inspect.</param>
    public static bool IsTerminal(GxPEnrollmentStatus status) =>
        status is GxPEnrollmentStatus.ScreenFailed or GxPEnrollmentStatus.Completed or GxPEnrollmentStatus.Withdrawn;
}

/// <summary>Core enrollment lifecycle service synchronizing participant disposition across products (K-TRUTH-1).</summary>
public interface IGxPEnrollmentService
{
    /// <summary>Starts a participant enrollment in <see cref="GxPEnrollmentStatus.Screening"/>.</summary>
    /// <param name="caller">Resolved caller context.</param>
    /// <param name="request">Screening enrollment payload.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<GxPEnrollmentRecord> ScreenAsync(GxPCallerContext caller, GxPScreenEnrollmentRequest request, CancellationToken cancellationToken = default);

    /// <summary>Transitions an enrollment along <see cref="GxPEnrollmentTransitions"/> and assigns a gap-free enrollment number when entering <see cref="GxPEnrollmentStatus.Enrolled"/>.</summary>
    /// <param name="caller">Resolved caller context.</param>
    /// <param name="request">Status transition payload.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<GxPEnrollmentRecord> ChangeStatusAsync(GxPCallerContext caller, GxPChangeEnrollmentStatusRequest request, CancellationToken cancellationToken = default);

    /// <summary>Retrieves a single tenant-scoped enrollment by identifier.</summary>
    /// <param name="tenantId">Owning tenant identifier.</param>
    /// <param name="enrollmentId">Enrollment identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<GxPEnrollmentRecord?> GetAsync(ClinicalTenantId tenantId, Guid enrollmentId, CancellationToken cancellationToken = default);

    /// <summary>Lists all enrollments for a tenant and study.</summary>
    /// <param name="tenantId">Owning tenant identifier.</param>
    /// <param name="studyId">Study identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<IReadOnlyList<GxPEnrollmentRecord>> ListByStudyAsync(ClinicalTenantId tenantId, ClinicalStudyId studyId, CancellationToken cancellationToken = default);

    /// <summary>Counts enrollments still in <see cref="GxPEnrollmentStatus.Screening"/> disposition for database lock readiness.</summary>
    /// <param name="tenantId">Owning tenant identifier.</param>
    /// <param name="studyId">Study identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<int> CountScreeningEnrollmentsAsync(ClinicalTenantId tenantId, ClinicalStudyId studyId, CancellationToken cancellationToken = default);
}

/// <summary>Thrown when screening or enrollment is attempted at a study site that is not active.</summary>
public sealed class GxPSiteNotActiveException(string message) : InvalidOperationException(message)
{
    /// <summary>Canonical Kernel refusal error code for inactive study sites.</summary>
    public const string SiteNotActiveCode = "K.Execution.StudySiteNotActive";
}

internal sealed class InMemoryGxPEnrollmentService : IGxPEnrollmentService
{
    private readonly IGxPClock _clock;
    private readonly IGxPMerkleAuditService _auditService;
    private readonly IServiceScopeFactory? _scopeFactory;
    private readonly ISiteActivationGate? _siteActivationGate;
    private readonly ConcurrentDictionary<string, object> _studyGates = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, GxPEnrollmentRecord> _enrollments = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, int> _studyEnrollmentSequences = new(StringComparer.Ordinal);

    [ActivatorUtilitiesConstructor]
    public InMemoryGxPEnrollmentService(
        IGxPClock clock,
        IGxPMerkleAuditService auditService,
        IServiceScopeFactory? scopeFactory = null)
    {
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _auditService = auditService ?? throw new ArgumentNullException(nameof(auditService));
        _scopeFactory = scopeFactory;
    }

    internal InMemoryGxPEnrollmentService(
        IGxPClock clock,
        IGxPMerkleAuditService auditService,
        ISiteActivationGate? siteActivationGate)
    {
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _auditService = auditService ?? throw new ArgumentNullException(nameof(auditService));
        _siteActivationGate = siteActivationGate;
    }

    public async Task<GxPEnrollmentRecord> ScreenAsync(GxPCallerContext caller, GxPScreenEnrollmentRequest request, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(request);
        ValidateActorAndScope(caller, request.TenantId, request.ReasonForChange);
        if (request.StudyId.IsEmpty) throw new ArgumentException("StudyId must be non-empty.", nameof(request));
        if (request.SiteId.IsEmpty) throw new ArgumentException("SiteId must be non-empty.", nameof(request));
        if (request.ParticipantId.IsEmpty) throw new ArgumentException("ParticipantId must be non-empty.", nameof(request));
        ArgumentException.ThrowIfNullOrWhiteSpace(request.SubjectCode);

        await EnsureSiteActivatedAsync(request.TenantId, request.StudyId, request.SiteId, cancellationToken).ConfigureAwait(false);

        string studyKey = StudyKey(request.TenantId, request.StudyId);
        lock (_studyGates.GetOrAdd(studyKey, static _ => new object()))
        {
            string subjectCode = request.SubjectCode.Trim();
            if (_enrollments.Values.Any(e => e.TenantId == request.TenantId && e.StudyId == request.StudyId && string.Equals(e.SubjectCode, subjectCode, StringComparison.OrdinalIgnoreCase)))
            {
                throw new InvalidOperationException($"Subject code '{subjectCode}' is already registered in study '{request.StudyId}'.");
            }

            Guid enrollmentId = request.EnrollmentId is { } given && given != Guid.Empty ? given : Guid.CreateVersion7();
            DateTimeOffset nowUtc = _clock.UtcNow;
            DateTimeOffset screenedAt = request.ScreenedAtUtc ?? nowUtc;
            string payloadJson = JsonSerializer.Serialize(new
            {
                enrollment_id = enrollmentId,
                study_id = request.StudyId.Value,
                site_id = request.SiteId.Value,
                participant_id = request.ParticipantId.Value,
                subject_code = subjectCode,
                status = nameof(GxPEnrollmentStatus.Screening),
                status_since_utc = screenedAt,
            });

            GxPAuditChainEntry auditEntry = _auditService.Append(new GxPAuditEntryInput(
                request.TenantId, caller.ActorId.Trim(), "SCREEN_ENROLLMENT", "GxPEnrollment",
                enrollmentId.ToString("D"), request.ReasonForChange.Trim(), payloadJson, nowUtc));

            var record = new GxPEnrollmentRecord(
                enrollmentId, request.TenantId, request.StudyId, request.SiteId, request.ParticipantId,
                subjectCode, GxPEnrollmentStatus.Screening, EnrollmentNumber: null, screenedAt, auditEntry.BlockHash, VersionIndex: 1);

            if (!_enrollments.TryAdd(EnrollmentKey(request.TenantId, enrollmentId), record))
            {
                throw new InvalidOperationException($"Enrollment '{enrollmentId:D}' already exists.");
            }

            return record;
        }
    }

    public async Task<GxPEnrollmentRecord> ChangeStatusAsync(GxPCallerContext caller, GxPChangeEnrollmentStatusRequest request, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(request);
        ValidateActorAndScope(caller, request.TenantId, request.ReasonForChange);
        if (request.EnrollmentId == Guid.Empty) throw new ArgumentException("EnrollmentId must be non-empty.", nameof(request));

        string enrollmentKey = EnrollmentKey(request.TenantId, request.EnrollmentId);
        if (!_enrollments.TryGetValue(enrollmentKey, out GxPEnrollmentRecord? current))
        {
            throw new KeyNotFoundException($"Enrollment '{request.EnrollmentId:D}' was not found for tenant '{request.TenantId}'.");
        }

        if (request.TargetStatus == GxPEnrollmentStatus.Enrolled)
        {
            await EnsureSiteActivatedAsync(current.TenantId, current.StudyId, current.SiteId, cancellationToken).ConfigureAwait(false);
        }

        string studyKey = StudyKey(current.TenantId, current.StudyId);
        lock (_studyGates.GetOrAdd(studyKey, static _ => new object()))
        {
            if (!_enrollments.TryGetValue(enrollmentKey, out current))
            {
                throw new KeyNotFoundException($"Enrollment '{request.EnrollmentId:D}' was not found for tenant '{request.TenantId}'.");
            }

            if (!GxPEnrollmentTransitions.IsAllowed(current.Status, request.TargetStatus))
            {
                throw new InvalidOperationException($"Enrollment '{current.EnrollmentId:D}' cannot transition from '{current.Status}' to '{request.TargetStatus}'.");
            }

            DateTimeOffset nowUtc = _clock.UtcNow;
            DateTimeOffset effectiveAt = request.EffectiveAtUtc ?? nowUtc;
            int? enrollmentNumber = current.EnrollmentNumber;
            if (request.TargetStatus == GxPEnrollmentStatus.Enrolled && enrollmentNumber is null)
            {
                enrollmentNumber = _studyEnrollmentSequences.AddOrUpdate(studyKey, 1, static (_, prev) => prev + 1);
            }

            long nextVersion = current.VersionIndex + 1;
            string payloadJson = JsonSerializer.Serialize(new
            {
                enrollment_id = current.EnrollmentId,
                study_id = current.StudyId.Value,
                subject_code = current.SubjectCode,
                previous_status = current.Status.ToString(),
                status = request.TargetStatus.ToString(),
                enrollment_number = enrollmentNumber,
                status_since_utc = effectiveAt,
                version_index = nextVersion,
            });

            GxPAuditChainEntry auditEntry = _auditService.Append(new GxPAuditEntryInput(
                current.TenantId, caller.ActorId.Trim(), "CHANGE_ENROLLMENT_STATUS", "GxPEnrollment",
                current.EnrollmentId.ToString("D"), request.ReasonForChange.Trim(), payloadJson, nowUtc));

            GxPEnrollmentRecord updated = current with
            {
                Status = request.TargetStatus,
                EnrollmentNumber = enrollmentNumber,
                StatusSinceUtc = effectiveAt,
                AuditBlockHash = auditEntry.BlockHash,
                VersionIndex = nextVersion,
            };

            _enrollments[enrollmentKey] = updated;
            return updated;
        }
    }

    private async Task EnsureSiteActivatedAsync(
        ClinicalTenantId tenantId,
        ClinicalStudyId studyId,
        ClinicalSiteId siteId,
        CancellationToken cancellationToken)
    {
        if (_siteActivationGate is not null)
        {
            SiteActivationStatus status = await _siteActivationGate
                .IsSiteActivatedAsync(TenantId.FromGuid(tenantId.Value), studyId.ToString(), siteId.ToString(), cancellationToken)
                .ConfigureAwait(false);
            if (!status.IsActivated)
            {
                throw new GxPSiteNotActiveException(status.Reason ?? $"Study site '{siteId}' in study '{studyId}' is not active.");
            }

            return;
        }

        if (_scopeFactory is null)
        {
            return;
        }

        await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
        using IDisposable? tenantBinding = scope.ServiceProvider.GetService<ITenantScope>()?.Bind(tenantId.Value);
        ISiteActivationGate? gate = scope.ServiceProvider.GetService<ISiteActivationGate>();
        if (gate is null)
        {
            return;
        }

        SiteActivationStatus scopedStatus = await gate
            .IsSiteActivatedAsync(TenantId.FromGuid(tenantId.Value), studyId.ToString(), siteId.ToString(), cancellationToken)
            .ConfigureAwait(false);
        if (!scopedStatus.IsActivated)
        {
            throw new GxPSiteNotActiveException(scopedStatus.Reason ?? $"Study site '{siteId}' in study '{studyId}' is not active.");
        }
    }

    public Task<GxPEnrollmentRecord?> GetAsync(ClinicalTenantId tenantId, Guid enrollmentId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (tenantId.IsEmpty || enrollmentId == Guid.Empty) return Task.FromResult<GxPEnrollmentRecord?>(null);
        _enrollments.TryGetValue(EnrollmentKey(tenantId, enrollmentId), out GxPEnrollmentRecord? record);
        return Task.FromResult(record);
    }

    public Task<IReadOnlyList<GxPEnrollmentRecord>> ListByStudyAsync(ClinicalTenantId tenantId, ClinicalStudyId studyId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (tenantId.IsEmpty || studyId.IsEmpty) return Task.FromResult<IReadOnlyList<GxPEnrollmentRecord>>([]);
        List<GxPEnrollmentRecord> items = _enrollments.Values
            .Where(e => e.TenantId == tenantId && e.StudyId == studyId)
            .OrderBy(static e => e.EnrollmentNumber ?? int.MaxValue)
            .ThenBy(static e => e.SubjectCode, StringComparer.Ordinal)
            .ToList();
        return Task.FromResult<IReadOnlyList<GxPEnrollmentRecord>>(items);
    }

    public Task<int> CountScreeningEnrollmentsAsync(ClinicalTenantId tenantId, ClinicalStudyId studyId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (tenantId.IsEmpty || studyId.IsEmpty) return Task.FromResult(0);
        return Task.FromResult(_enrollments.Values.Count(e => e.TenantId == tenantId && e.StudyId == studyId && e.Status == GxPEnrollmentStatus.Screening));
    }

    private static void ValidateActorAndScope(GxPCallerContext caller, ClinicalTenantId tenantId, string reasonForChange)
    {
        ArgumentNullException.ThrowIfNull(caller);
        if (string.IsNullOrWhiteSpace(caller.ActorId) || string.Equals(caller.ActorId.Trim(), "system", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Caller must carry a non-empty authenticated ActorId and never 'system'.", nameof(caller));
        }

        if (tenantId.IsEmpty) throw new ArgumentException("TenantId must be non-empty.", nameof(tenantId));
        if (caller.TenantId != tenantId) throw new UnauthorizedAccessException("Caller tenant scope does not match the requested enrollment tenant.");
        ArgumentException.ThrowIfNullOrWhiteSpace(reasonForChange);
    }

    private static string StudyKey(ClinicalTenantId tenantId, ClinicalStudyId studyId) => $"{tenantId.Value:D}:{studyId.Value:D}";

    private static string EnrollmentKey(ClinicalTenantId tenantId, Guid enrollmentId) => $"{tenantId.Value:D}:{enrollmentId:D}";
}

internal sealed class ScreenEnrollmentCommandHandler(IGxPEnrollmentService enrollmentService)
    : IGxPCommandHandler<ScreenEnrollmentCommand, GxPEnrollmentRecord>
{
    public async Task<GxPCommandResult<GxPEnrollmentRecord>> HandleAsync(ScreenEnrollmentCommand command, CancellationToken cancellationToken)
    {
        try
        {
            GxPEnrollmentRecord record = await enrollmentService.ScreenAsync(
                CommandCaller(command.ActorId, command.TenantId),
                new GxPScreenEnrollmentRequest(
                    command.TenantId, command.StudyId, command.SiteId, command.ParticipantId,
                    command.SubjectCode, command.ReasonForChange, command.ScreenedAtUtc, command.EnrollmentId),
                cancellationToken).ConfigureAwait(false);
            return GxPCommandResult<GxPEnrollmentRecord>.Success(record);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or UnauthorizedAccessException)
        {
            return GxPCommandResult<GxPEnrollmentRecord>.Failure("CORE.ENROLLMENT_SCREEN_FAILED", ex.Message);
        }
    }

    internal static GxPCallerContext CommandCaller(string actorId, ClinicalTenantId tenantId) =>
        new(actorId.Trim(), tenantId,
            new HashSet<string>(["system_command"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            IsParticipant: false, ParticipantSubject: null);
}

internal sealed class ChangeEnrollmentStatusCommandHandler(IGxPEnrollmentService enrollmentService)
    : IGxPCommandHandler<ChangeEnrollmentStatusCommand, GxPEnrollmentRecord>
{
    public async Task<GxPCommandResult<GxPEnrollmentRecord>> HandleAsync(ChangeEnrollmentStatusCommand command, CancellationToken cancellationToken)
    {
        try
        {
            GxPEnrollmentRecord record = await enrollmentService.ChangeStatusAsync(
                ScreenEnrollmentCommandHandler.CommandCaller(command.ActorId, command.TenantId),
                new GxPChangeEnrollmentStatusRequest(
                    command.TenantId, command.EnrollmentId, command.TargetStatus, command.ReasonForChange, command.EffectiveAtUtc),
                cancellationToken).ConfigureAwait(false);
            return GxPCommandResult<GxPEnrollmentRecord>.Success(record);
        }
        catch (KeyNotFoundException ex)
        {
            return GxPCommandResult<GxPEnrollmentRecord>.Failure("CORE.ENROLLMENT_NOT_FOUND", ex.Message);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or UnauthorizedAccessException)
        {
            return GxPCommandResult<GxPEnrollmentRecord>.Failure("CORE.ENROLLMENT_TRANSITION_INVALID", ex.Message);
        }
    }
}

/// <summary>HTTP body for <c>POST /api/v1/core/enrollments/{enrollmentId}/status</c>.</summary>
/// <param name="TargetStatus">Target canonical Core enrollment status.</param>
/// <param name="ReasonForChange">Mandatory 21 CFR Part 11 reason for change.</param>
/// <param name="EffectiveAtUtc">Optional effective UTC timestamp.</param>
public sealed record CoreChangeEnrollmentStatusHttpRequest(
    GxPEnrollmentStatus TargetStatus, string ReasonForChange, DateTimeOffset? EffectiveAtUtc = null);

/// <summary>Minimal API endpoint registration for Core enrollment synchronization routes.</summary>
public static class GxPEnrollmentEndpoints
{
    /// <summary>Maps Core enrollment status synchronization routes under <c>/api/v1/core/enrollments</c>.</summary>
    /// <param name="endpoints">Host endpoint route builder.</param>
    public static IEndpointRouteBuilder MapCoreEnrollmentEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        RouteGroupBuilder group = endpoints.MapGroup("/api/v1/core/enrollments")
            .WithTags("Core Platform");

        group.MapPost("/{enrollmentId:guid}/status", ChangeStatusAsync)
            .WithName("CoreChangeEnrollmentStatus")
            .WithSummary("Transitions a Core enrollment lifecycle status with gap-free enrollment numbering on Enrolled.")
            .RequireGxPCapability("core.enrollments.write")
            .Produces<GxPEnrollmentRecord>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status423Locked);

        return endpoints;
    }

    private static async Task<IResult> ChangeStatusAsync(
        Guid enrollmentId,
        [FromBody] CoreChangeEnrollmentStatusHttpRequest request,
        [FromServices] IGxPEnrollmentService enrollmentService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        try
        {
            GxPEnrollmentRecord updated = await enrollmentService.ChangeStatusAsync(
                caller,
                new GxPChangeEnrollmentStatusRequest(caller.TenantId, enrollmentId, request.TargetStatus, request.ReasonForChange, request.EffectiveAtUtc),
                cancellationToken).ConfigureAwait(false);
            return TypedResults.Ok(updated);
        }
        catch (GxPClinicalScopeLockedException ex)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status423Locked,
                title: GxPClinicalScopeLockedException.LockActiveCode,
                detail: ex.Message);
        }
        catch (KeyNotFoundException ex)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "CORE.ENROLLMENT_NOT_FOUND", detail: ex.Message);
        }
        catch (InvalidOperationException ex)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, title: "CORE.ENROLLMENT_TRANSITION_INVALID", detail: ex.Message);
        }
        catch (ArgumentException ex)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status400BadRequest, title: "CORE.INVALID_ENROLLMENT_REQUEST", detail: ex.Message);
        }
    }
}
