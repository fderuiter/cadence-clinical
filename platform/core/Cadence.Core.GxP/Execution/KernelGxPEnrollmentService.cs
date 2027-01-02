using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Time;
using Cadence.Kernel;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Execution;

namespace Cadence.Core.GxP.Execution;

/// <summary>
/// Host-supplied delegate for registering a pseudonymous <see cref="ParticipantId"/> under a module service account
/// when a site-scoped caller is authorized to screen at <see cref="StudySiteId"/> but lacks tenant-wide
/// <c>participant.register</c> authority (spec §7.4). Implementations must verify that the caller is permitted
/// <c>participant.screen</c> on the target study site before delegating.
/// </summary>
public interface IKernelParticipantRegistrationDelegator
{
    /// <summary>
    /// Verifies that the current caller may screen at <paramref name="studySiteId"/> and, if permitted, dispatches
    /// <paramref name="command"/> under the dedicated execution service account.
    /// </summary>
    /// <param name="command">The participant registration command.</param>
    /// <param name="studySiteId">The study site where screening is being performed.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<CommandResult<ParticipantId>> RegisterForSiteScreenAsync(
        RegisterParticipant command,
        StudySiteId studySiteId,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Canonical Kernel-first <see cref="IGxPEnrollmentService"/> persisting participant screening and enrollment
/// lifecycle transitions directly in <c>kernel.enrollments</c> via <see cref="IKernelCommandSender"/> and reading
/// through <see cref="IKernelEnrollmentReader"/> so Folio, Folio.Ecrf, Core, Assure, and Beacon share one source of
/// truth (K-TRUTH-1, K-XS-2).
/// </summary>
public sealed class KernelGxPEnrollmentService(
    IKernelCommandSender commandSender,
    IKernelEnrollmentReader enrollmentReader,
    IStudyDirectory studyDirectory,
    IGxPClock clock,
    IGxPClinicalWriteLock? writeLock = null,
    IKernelParticipantRegistrationDelegator? participantRegistrationDelegator = null) : IGxPEnrollmentService
{
    private readonly IKernelCommandSender _commandSender = commandSender ?? throw new ArgumentNullException(nameof(commandSender));
    private readonly IKernelEnrollmentReader _enrollmentReader = enrollmentReader ?? throw new ArgumentNullException(nameof(enrollmentReader));
    private readonly IStudyDirectory _studyDirectory = studyDirectory ?? throw new ArgumentNullException(nameof(studyDirectory));
    private readonly IGxPClock _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    private readonly IGxPClinicalWriteLock? _writeLock = writeLock;
    private readonly IKernelParticipantRegistrationDelegator? _participantRegistrationDelegator = participantRegistrationDelegator;

    /// <inheritdoc />
    public async Task<GxPEnrollmentRecord> ScreenAsync(
        GxPCallerContext caller,
        GxPScreenEnrollmentRequest request,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(request);
        ValidateActorAndScope(caller, request.TenantId, request.ReasonForChange);
        if (request.StudyId.IsEmpty) throw new ArgumentException("StudyId must be non-empty.", nameof(request));
        if (request.SiteId.IsEmpty) throw new ArgumentException("SiteId must be non-empty.", nameof(request));
        if (request.ParticipantId.IsEmpty) throw new ArgumentException("ParticipantId must be non-empty.", nameof(request));
        ArgumentException.ThrowIfNullOrWhiteSpace(request.SubjectCode);

        string trimmedSubjectCode = request.SubjectCode.Trim();
        if (!SubjectCode.TryFrom(trimmedSubjectCode, out SubjectCode subjectCode))
        {
            throw new ArgumentException(ExecutionErrors.SubjectCodeInvalid.Message, nameof(request));
        }

        string reasonForChange = request.ReasonForChange.Trim();

        if (_writeLock is not null
            && !await _writeLock.IsWritableAsync(
                request.StudyId.ToString(),
                request.SiteId.ToString(),
                trimmedSubjectCode,
                enrollmentId: null,
                cancellationToken).ConfigureAwait(false))
        {
            throw new GxPClinicalScopeLockedException(
                $"Write refused ({GxPClinicalScopeLockedException.LockActiveCode}): clinical scope for study '{request.StudyId}' site '{request.SiteId}' subject '{trimmedSubjectCode}' is locked.");
        }

        var tenant = new TenantId(request.TenantId.Value);
        var studyId = StudyId.FromGuid(request.StudyId.Value);
        StudySiteDirectoryEntry studySite = await ResolveStudySiteAsync(tenant, studyId, request.SiteId, cancellationToken)
            .ConfigureAwait(false);

        EnrollmentId enrollmentId = request.EnrollmentId is { } given && given != Guid.Empty
            ? EnrollmentId.FromGuid(given)
            : EnrollmentId.New();
        var participantId = ParticipantId.FromGuid(request.ParticipantId.Value);
        DateTimeOffset screenedAt = request.ScreenedAtUtc ?? _clock.UtcNow;

        var registerCommand = new RegisterParticipant(
            tenant,
            participantId,
            $"gxp-register-participant:{participantId.Value:D}",
            reasonForChange);

        CommandResult<ParticipantId> registerResult = await _commandSender
            .SendAsync(registerCommand, cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        if (!registerResult.IsSuccess && registerResult.Error?.Code != KernelErrors.AlreadyExists.Code)
        {
            if (registerResult.Error?.Code == KernelErrors.AuthorizationDenied.Code
                && _participantRegistrationDelegator is not null)
            {
                registerResult = await _participantRegistrationDelegator
                    .RegisterForSiteScreenAsync(registerCommand, studySite.StudySiteId, cancellationToken)
                    .ConfigureAwait(false);
            }

            if (!registerResult.IsSuccess && registerResult.Error?.Code != KernelErrors.AlreadyExists.Code)
            {
                throw MapKernelError(registerResult.Error ?? KernelErrors.AuthorizationDenied);
            }
        }

        var screenCommand = new ScreenParticipant(
            tenant,
            enrollmentId,
            participantId,
            studySite.StudySiteId,
            subjectCode,
            screenedAt,
            $"gxp-screen:{enrollmentId.Value:D}",
            reasonForChange);

        CommandResult<EnrollmentState> screenResult = await _commandSender
            .SendAsync(screenCommand, cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        if (!screenResult.IsSuccess || screenResult.Value is null)
        {
            throw MapKernelError(screenResult.Error ?? KernelErrors.AuthorizationDenied);
        }

        return ToRecord(screenResult.Value, request.TenantId, studySite.SiteId, versionIndex: 1);
    }

    /// <inheritdoc />
    public async Task<GxPEnrollmentRecord> ChangeStatusAsync(
        GxPCallerContext caller,
        GxPChangeEnrollmentStatusRequest request,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(request);
        ValidateActorAndScope(caller, request.TenantId, request.ReasonForChange);
        if (request.EnrollmentId == Guid.Empty)
        {
            throw new ArgumentException("EnrollmentId must be non-empty.", nameof(request));
        }

        if (request.TargetStatus == GxPEnrollmentStatus.Withdrawn)
        {
            throw new InvalidOperationException(
                $"{ExecutionErrors.WithdrawalRequiresCommand.Code}: {ExecutionErrors.WithdrawalRequiresCommand.Message}");
        }

        var tenant = new TenantId(request.TenantId.Value);
        var enrollmentId = EnrollmentId.FromGuid(request.EnrollmentId);

        KernelEnrollmentReadModel? existing = await _enrollmentReader
            .GetAsync(tenant, enrollmentId, cancellationToken)
            .ConfigureAwait(false);
        if (existing is null)
        {
            throw new KeyNotFoundException($"Enrollment '{request.EnrollmentId:D}' was not found for tenant '{request.TenantId}'.");
        }

        if (_writeLock is not null
            && !await _writeLock.IsWritableAsync(
                existing.StudyId.Value.ToString("D"),
                existing.SiteId.Value.ToString("D"),
                existing.SubjectCode.Value,
                existing.EnrollmentId.Value,
                cancellationToken).ConfigureAwait(false))
        {
            throw new GxPClinicalScopeLockedException(
                $"Write refused ({GxPClinicalScopeLockedException.LockActiveCode}): clinical scope for study '{existing.StudyId.Value:D}' enrollment '{existing.EnrollmentId.Value:D}' is locked.");
        }

        DateTimeOffset effectiveAt = request.EffectiveAtUtc ?? _clock.UtcNow;
        string idempotencyKey = $"gxp-enrollment-status:{existing.EnrollmentId.Value:D}:v{existing.VersionIndex}:{request.TargetStatus}";

        CommandResult<EnrollmentState> result = await _commandSender
            .SendAsync(
                new ChangeEnrollmentStatus(
                    tenant,
                    enrollmentId,
                    ToKernelStatus(request.TargetStatus),
                    effectiveAt,
                    idempotencyKey,
                    request.ReasonForChange.Trim()),
                cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        if (!result.IsSuccess || result.Value is null)
        {
            throw MapKernelError(result.Error ?? KernelErrors.AuthorizationDenied);
        }

        return ToRecord(result.Value, request.TenantId, existing.SiteId, existing.VersionIndex + 1);
    }

    /// <inheritdoc />
    public async Task<GxPEnrollmentRecord?> GetAsync(
        ClinicalTenantId tenantId,
        Guid enrollmentId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (tenantId.IsEmpty || enrollmentId == Guid.Empty)
        {
            return null;
        }

        KernelEnrollmentReadModel? model = await _enrollmentReader
            .GetAsync(new TenantId(tenantId.Value), EnrollmentId.FromGuid(enrollmentId), cancellationToken)
            .ConfigureAwait(false);
        return model is null ? null : ToRecord(model);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<GxPEnrollmentRecord>> ListByStudyAsync(
        ClinicalTenantId tenantId,
        ClinicalStudyId studyId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (tenantId.IsEmpty || studyId.IsEmpty)
        {
            return [];
        }

        IReadOnlyList<KernelEnrollmentReadModel> models = await _enrollmentReader
            .ListByStudyAsync(new TenantId(tenantId.Value), StudyId.FromGuid(studyId.Value), cancellationToken)
            .ConfigureAwait(false);
        return models.Select(ToRecord).ToList();
    }

    /// <inheritdoc />
    public Task<int> CountScreeningEnrollmentsAsync(
        ClinicalTenantId tenantId,
        ClinicalStudyId studyId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (tenantId.IsEmpty || studyId.IsEmpty)
        {
            return Task.FromResult(0);
        }

        return _enrollmentReader.CountScreeningEnrollmentsAsync(
            new TenantId(tenantId.Value),
            StudyId.FromGuid(studyId.Value),
            cancellationToken);
    }

    private async Task<StudySiteDirectoryEntry> ResolveStudySiteAsync(
        TenantId tenant,
        StudyId studyId,
        ClinicalSiteId requestedSiteId,
        CancellationToken cancellationToken)
    {
        StudySiteDirectoryEntry? bySite = await _studyDirectory
            .FindStudySiteBySiteAsync(tenant, studyId, SiteId.FromGuid(requestedSiteId.Value), cancellationToken)
            .ConfigureAwait(false);
        if (bySite is not null)
        {
            return bySite;
        }

        StudySiteDirectoryEntry? byStudySite = await _studyDirectory
            .FindStudySiteAsync(tenant, StudySiteId.FromGuid(requestedSiteId.Value), cancellationToken)
            .ConfigureAwait(false);
        if (byStudySite is not null && byStudySite.StudyId == studyId)
        {
            return byStudySite;
        }

        throw new ArgumentException(
            $"{ExecutionErrors.StudySiteUnknown.Code}: Study site '{requestedSiteId}' was not found for study '{studyId.Value:D}'.",
            nameof(requestedSiteId));
    }

    private static void ValidateActorAndScope(GxPCallerContext caller, ClinicalTenantId tenantId, string reasonForChange)
    {
        ArgumentNullException.ThrowIfNull(caller);
        if (string.IsNullOrWhiteSpace(caller.ActorId)
            || string.Equals(caller.ActorId.Trim(), "system", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Caller must carry a non-empty authenticated ActorId and never 'system'.", nameof(caller));
        }

        if (tenantId.IsEmpty)
        {
            throw new ArgumentException("TenantId must be non-empty.", nameof(tenantId));
        }

        if (caller.TenantId != tenantId)
        {
            throw new UnauthorizedAccessException("Caller tenant scope does not match the requested enrollment tenant.");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(reasonForChange);
    }

    private static Exception MapKernelError(KernelError error)
    {
        if (error.Code == ObservationErrors.Locked.Code || error.HttpStatus == 423)
        {
            return new GxPClinicalScopeLockedException(
                $"Write refused ({GxPClinicalScopeLockedException.LockActiveCode}): {error.Message}");
        }

        if (error.Code == ExecutionErrors.SubjectCodeInvalid.Code
            || error.Code == ExecutionErrors.TransitionTimeInvalid.Code
            || error.Code == ExecutionErrors.StudySiteUnknown.Code
            || error.Code == KernelErrors.CommandInvalid.Code
            || error.Code == KernelErrors.ReasonForChangeRequired.Code)
        {
            return new ArgumentException($"{error.Code}: {error.Message}");
        }

        if (error.Code == ExecutionErrors.SubjectCodeTaken.Code
            || error.Code == ExecutionErrors.AlreadyActiveAtSite.Code
            || error.Code == ExecutionErrors.InvalidTransition.Code
            || error.Code == ExecutionErrors.WithdrawalRequiresCommand.Code
            || error.Code == KernelErrors.AlreadyExists.Code
            || error.Code == KernelErrors.ConcurrencyConflict.Code
            || error.Code == KernelErrors.IdempotencyConflict.Code)
        {
            return new InvalidOperationException($"{error.Code}: {error.Message}");
        }

        if (error.Code == KernelErrors.NotFound.Code
            || error.Code == KernelErrors.ReferencedResourceNotFound.Code
            || error.Code == ExecutionErrors.ParticipantUnknown.Code)
        {
            return new KeyNotFoundException($"{error.Code}: {error.Message}");
        }

        if (error.Code == KernelErrors.AuthorizationDenied.Code
            || error.Code == KernelErrors.SubscriptionExpired.Code
            || error.Code == KernelErrors.ActorUnresolved.Code
            || error.HttpStatus is 401 or 403)
        {
            return new UnauthorizedAccessException($"{error.Code}: {error.Message}");
        }

        return error.HttpStatus switch
        {
            400 or 422 => new ArgumentException($"{error.Code}: {error.Message}"),
            404 => new KeyNotFoundException($"{error.Code}: {error.Message}"),
            _ => new InvalidOperationException($"Kernel enrollment command failed ({error.Code}): {error.Message}"),
        };
    }

    private static GxPEnrollmentRecord ToRecord(
        EnrollmentState state,
        ClinicalTenantId tenantId,
        SiteId siteId,
        long versionIndex) =>
        new(
            state.EnrollmentId.Value,
            tenantId,
            new ClinicalStudyId(state.StudyId.Value),
            new ClinicalSiteId(siteId.Value),
            new ClinicalParticipantId(state.ParticipantId.Value),
            state.SubjectCode.Value,
            ToGxPStatus(state.Status),
            state.EnrollmentNumber,
            state.StatusSince,
            state.ContentHash,
            versionIndex);

    private static GxPEnrollmentRecord ToRecord(KernelEnrollmentReadModel model) =>
        new(
            model.EnrollmentId.Value,
            new ClinicalTenantId(model.TenantId.Value),
            new ClinicalStudyId(model.StudyId.Value),
            new ClinicalSiteId(model.SiteId.Value),
            new ClinicalParticipantId(model.ParticipantId.Value),
            model.SubjectCode.Value,
            ToGxPStatus(model.Status),
            model.EnrollmentNumber,
            model.StatusSince,
            model.ContentHash,
            model.VersionIndex);

    private static EnrollmentStatus ToKernelStatus(GxPEnrollmentStatus status) => status switch
    {
        GxPEnrollmentStatus.Screening => EnrollmentStatus.Screening,
        GxPEnrollmentStatus.ScreenFailed => EnrollmentStatus.ScreenFailed,
        GxPEnrollmentStatus.Enrolled => EnrollmentStatus.Enrolled,
        GxPEnrollmentStatus.Randomized => EnrollmentStatus.Randomized,
        GxPEnrollmentStatus.Active => EnrollmentStatus.Active,
        GxPEnrollmentStatus.Completed => EnrollmentStatus.Completed,
        GxPEnrollmentStatus.Withdrawn => EnrollmentStatus.Withdrawn,
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, "Unsupported GxP enrollment status."),
    };

    private static GxPEnrollmentStatus ToGxPStatus(EnrollmentStatus status) => status switch
    {
        EnrollmentStatus.Screening => GxPEnrollmentStatus.Screening,
        EnrollmentStatus.ScreenFailed => GxPEnrollmentStatus.ScreenFailed,
        EnrollmentStatus.Enrolled => GxPEnrollmentStatus.Enrolled,
        EnrollmentStatus.Randomized => GxPEnrollmentStatus.Randomized,
        EnrollmentStatus.Active => GxPEnrollmentStatus.Active,
        EnrollmentStatus.Completed => GxPEnrollmentStatus.Completed,
        EnrollmentStatus.Withdrawn => GxPEnrollmentStatus.Withdrawn,
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, "Unsupported Kernel enrollment status."),
    };
}
