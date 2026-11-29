using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Application.Trust;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Events;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Lineage;
using Cadence.Kernel.Modules;
using Cadence.Kernel.References;
using Cadence.Kernel.Trust;
using Cadence.Kernel.Validation;

namespace Cadence.Kernel.Application.Evidence;

/// <summary>
/// Handles <see cref="ApplyLock"/> (spec §10.5, ADR-2621): resolves the scope and its covering ancestor chain within
/// the study, takes the scope's exclusive advisory lock, refuses when a wider ancestor lock already covers the scope or
/// when a lock of the same kind already holds there, evaluates milestone readiness, verifies the signature over
/// <see cref="LockStatement.Apply"/>, mints an asymmetric <see cref="DatabaseLockCertificateRecord"/> for study hard
/// locks, and records the lock.
/// </summary>
internal sealed class ApplyLockHandler(
    IAttestationVerifier verifier,
    IValidationFindings? findings = null,
    ILockCertificateSigner? certificateSigner = null) : ICommandHandler<ApplyLock, LockState>
{
    public async Task<CommandResult<LockState>> HandleAsync(ApplyLock command, ICommandContext context, CancellationToken cancellationToken)
    {
        if (!LockScopes.IsScope(command.Scope)
            || !Enum.IsDefined(command.Kind)
            || !Enum.IsDefined(command.Milestone))
        {
            return AssertionErrors.ScopeInvalid;
        }

        if (await context.Work.ExistsAsync<Assertion>(command.AssertionId, cancellationToken).ConfigureAwait(false))
        {
            return KernelErrors.AlreadyExists;
        }

        var (found, enrollment, ancestors) = await AssertionScopes.ResolveScopeHierarchyAsync(
            command.Scope, command.StudyId, context.Work, cancellationToken).ConfigureAwait(false);
        if (!found)
        {
            return AssertionErrors.ScopeUnknown;
        }

        await context.Work.LockScopeAsync(command.Scope, cancellationToken).ConfigureAwait(false);
        var held = await LocksInForce.ReadAsync(context.Work, [.. ancestors, command.Scope], cancellationToken).ConfigureAwait(false);
        var ancestorLocks = held
            .Where(l => l.Target != command.Scope)
            .OrderBy(l => LockScopes.OrderOf(l.Target.Kind))
            .ThenBy(l => l.AssertedAt)
            .ThenBy(l => l.Id)
            .ToList();
        if (ancestorLocks.Count > 0)
        {
            return LocksInForce.BuildRefusal(ancestorLocks, AssertionErrors.AlreadyLocked, nameof(ApplyLock), command.Scope);
        }

        if (held.Any(l => l.Target == command.Scope && l.Kind == (AssertionKind)command.Kind))
        {
            return AssertionErrors.AlreadyLocked;
        }

        if (command.Kind == LockKind.Locked
            && await LockReadinessEvaluator.CheckAsync(
                context.TenantId,
                context.Work,
                command.StudyId,
                command.Scope,
                findings,
                cancellationToken,
                context.RecordedAt,
                command.Milestone).ConfigureAwait(false) is { } notReady)
        {
            return notReady;
        }

        var target = LockStatement.Target(command.AssertionId, LockStatement.Apply(command.AssertionId, command.Kind, command.Scope));
        if (await LockSignature.RecordOrVerifyAsync(
                verifier,
                context,
                command.AttestationId,
                target,
                command.Meaning,
                command.AuthenticatedAt,
                command.Method,
                command.ReasonForChange,
                cancellationToken).ConfigureAwait(false) is { } rejected)
        {
            return rejected;
        }

        DatabaseLockCertificateRecord? certificate = null;
        string? certificateJson = null;
        if (command.Kind == LockKind.Locked && command.Scope.Kind == NodeKinds.Study && certificateSigner is not null)
        {
            var study = await context.Work.ReadAsync<Study>(command.StudyId, cancellationToken).ConfigureAwait(false);
            if (study is not null)
            {
                certificate = certificateSigner.Sign(
                    context.TenantId,
                    command.StudyId,
                    study.StudyCode,
                    command.AssertionId,
                    command.Milestone,
                    command.AttestationId,
                    context.Actor.Id,
                    context.RecordedAt);
                certificateJson = DatabaseLockCertificateJson.Serialize(certificate);
            }
        }

        var scopeVersion = await AssertionScopes.VersionAsync(command.Scope, context.Work, cancellationToken).ConfigureAwait(false);
        var applied = Assertion.Lock(
            command.AssertionId,
            context.TenantId,
            command.Kind,
            command.StudyId,
            enrollment,
            command.Scope,
            command.AttestationId,
            context.Actor.Id,
            context.RecordedAt,
            command.Milestone,
            certificateJson);
        context.Work.Add(applied);
        if (scopeVersion is not null)
        {
            context.Work.LinkInput(scopeVersion, LineageEdgeKind.DefinedBy, target: NodeRef.For(applied.Id));
        }

        context.Work.Raise(new LockApplied(
            context.TenantId,
            applied.Id,
            command.Kind,
            command.StudyId,
            command.Scope,
            command.AttestationId,
            command.Milestone,
            certificate));
        return CommandResult<LockState>.Success(new LockState(
            applied.Id,
            command.Kind,
            command.Scope,
            command.AttestationId,
            Released: false,
            applied.AssertedAt,
            applied.AssertedBy,
            command.Milestone,
            certificate));
    }
}

/// <summary>
/// Handles <see cref="ReleaseLock"/>: under the scope's exclusive advisory lock it refuses a lock already released,
/// refuses self-release by the actor who applied the lock, refuses releasing a child lock while a covering ancestor lock
/// remains active, checks the signature over <see cref="LockStatement.Release"/>, and records the retracting assertion.
/// </summary>
internal sealed class ReleaseLockHandler(IAttestationVerifier verifier) : ICommandHandler<ReleaseLock, LockState>
{
    public async Task<CommandResult<LockState>> HandleAsync(ReleaseLock command, ICommandContext context, CancellationToken cancellationToken)
    {
        if (await context.Work.ExistsAsync<Assertion>(command.AssertionId, cancellationToken).ConfigureAwait(false))
        {
            return KernelErrors.AlreadyExists;
        }

        if (await context.Work.ReadAsync<Assertion>(command.LockId, cancellationToken).ConfigureAwait(false) is not { IsLock: true, RetractsId: null } applied
            || applied.StudyId != command.StudyId)
        {
            return KernelErrors.NotFound;
        }

        var (_, _, ancestors) = await AssertionScopes.ResolveScopeHierarchyAsync(
            applied.Target, applied.StudyId, context.Work, cancellationToken).ConfigureAwait(false);

        await context.Work.LockScopeAsync(applied.Target, cancellationToken).ConfigureAwait(false);
        if ((await LocksInForce.RetractedAsync(context.Work, [applied.Id], cancellationToken).ConfigureAwait(false)).Count > 0)
        {
            return AssertionErrors.AlreadyRetracted;
        }

        if (string.Equals(applied.AssertedBy, context.Actor.Id, StringComparison.Ordinal))
        {
            return AssertionErrors.SelfReleaseDenied;
        }

        if (ancestors.Count > 0)
        {
            var ancestorLocks = (await LocksInForce.ReadAsync(context.Work, ancestors, cancellationToken).ConfigureAwait(false))
                .OrderBy(l => LockScopes.OrderOf(l.Target.Kind))
                .ThenBy(l => l.AssertedAt)
                .ThenBy(l => l.Id)
                .ToList();
            if (ancestorLocks.Count > 0)
            {
                return LocksInForce.BuildRefusal(ancestorLocks, AssertionErrors.Locked, nameof(ReleaseLock), applied.Target);
            }
        }

        var target = LockStatement.Target(command.AssertionId, LockStatement.Release(command.AssertionId, applied.Id));
        if (await LockSignature.RecordOrVerifyAsync(
                verifier,
                context,
                command.AttestationId,
                target,
                command.Meaning,
                command.AuthenticatedAt,
                command.Method,
                command.ReasonForChange,
                cancellationToken).ConfigureAwait(false) is { } rejected)
        {
            return rejected;
        }

        var scopeVersion = await AssertionScopes.VersionAsync(applied.Target, context.Work, cancellationToken).ConfigureAwait(false);
        var release = Assertion.Retract(command.AssertionId, applied, command.AttestationId, context.Actor.Id, context.RecordedAt);
        var kind = (LockKind)applied.Kind;
        var milestone = applied.Milestone ?? LockMilestone.InterimCut;
        var priorCertificate = DatabaseLockCertificateJson.Deserialize(applied.CertificateJson);
        var revokedCertificate = priorCertificate is null
            ? null
            : priorCertificate with
            {
                Revoked = true,
                RevokedAt = release.AssertedAt,
                RevokedBy = release.AssertedBy,
            };

        var releaseTarget = NodeRef.For(release.Id);
        context.Work.Add(release);
        context.Work.LinkInput(NodeRef.For(applied.Id, Math.Max(1L, applied.VersionIndex)), LineageEdgeKind.DerivedFrom, target: releaseTarget);
        if (scopeVersion is not null)
        {
            context.Work.LinkInput(scopeVersion, LineageEdgeKind.DefinedBy, target: releaseTarget);
        }

        context.Work.Raise(new LockReleased(
            context.TenantId,
            release.Id,
            applied.Id,
            kind,
            applied.StudyId,
            applied.Target,
            command.AttestationId,
            priorCertificate?.CertificateId));
        return CommandResult<LockState>.Success(new LockState(
            applied.Id,
            kind,
            applied.Target,
            command.AttestationId,
            Released: true,
            release.AssertedAt,
            release.AssertedBy,
            milestone,
            revokedCertificate));
    }
}

/// <summary>Resolves the current versioned <see cref="NodeRef"/> and covering hierarchy of a lock scope.</summary>
internal static class AssertionScopes
{
    public static async Task<(bool Found, EnrollmentId? Enrollment, IReadOnlyList<NodeRef> Ancestors)> ResolveScopeHierarchyAsync(
        NodeRef scope,
        StudyId study,
        IKernelUnitOfWork work,
        CancellationToken cancellationToken)
    {
        switch (scope.Kind)
        {
            case NodeKinds.Study:
                if (StudyId.FromGuid(scope.Id) != study
                    || !await work.ExistsAsync<Study>(study, cancellationToken).ConfigureAwait(false))
                {
                    return (false, null, []);
                }

                return (true, null, []);

            case NodeKinds.StudySite:
                if (await work.ReadAsync<StudySite>(StudySiteId.FromGuid(scope.Id), cancellationToken).ConfigureAwait(false) is not { } site
                    || site.StudyId != study)
                {
                    return (false, null, []);
                }

                return (true, null, [.. LockScopes.Covering(study, site.Id).Where(s => s != scope)]);

            case NodeKinds.Enrollment:
                if (await work.ReadAsync<Enrollment>(EnrollmentId.FromGuid(scope.Id), cancellationToken).ConfigureAwait(false) is not { } enrollment
                    || enrollment.StudyId != study)
                {
                    return (false, null, []);
                }

                return (true, enrollment.Id, [.. LockScopes.Covering(study, enrollment.StudySiteId, enrollment.Id).Where(s => s != scope)]);

            case NodeKinds.CollectionInstance:
                if (await work.ReadAsync<CollectionInstance>(CollectionInstanceId.FromGuid(scope.Id), cancellationToken).ConfigureAwait(false) is not { } instance
                    || instance.StudyId != study)
                {
                    return (false, null, []);
                }

                return (true, instance.EnrollmentId, [.. LockScopes.Covering(study, instance.StudySiteId, instance.EnrollmentId, instance: instance.Id).Where(s => s != scope)]);

            case NodeKinds.Observation:
                if (await work.ReadAsync<Observation>(ObservationId.FromGuid(scope.Id), cancellationToken).ConfigureAwait(false) is not { } observation
                    || observation.StudyId != study
                    || await work.ReadAsync<Enrollment>(observation.EnrollmentId, cancellationToken).ConfigureAwait(false) is not { } obsEnrollment)
                {
                    return (false, null, []);
                }

                var containingInstance = await CollectionMembership.InstanceOfAsync(work, observation.Id, cancellationToken).ConfigureAwait(false);
                var covering = LockScopes.Covering(study, obsEnrollment.StudySiteId, obsEnrollment.Id, observation.Id, containingInstance);
                return (true, observation.EnrollmentId, [.. covering.Where(s => s != scope)]);

            default:
                return (false, null, []);
        }
    }

    public static async Task<NodeRef?> VersionAsync(NodeRef scope, IKernelUnitOfWork work, CancellationToken cancellationToken)
    {
        switch (scope.Kind)
        {
            case NodeKinds.Study:
                var study = await work.ReadAsync<Study>(StudyId.FromGuid(scope.Id), cancellationToken).ConfigureAwait(false);
                return scope.AtVersion(Math.Max(1L, study?.VersionIndex ?? 1L));
            case NodeKinds.StudySite:
                var site = await work.ReadAsync<StudySite>(StudySiteId.FromGuid(scope.Id), cancellationToken).ConfigureAwait(false);
                return site is null ? null : scope.AtVersion(Math.Max(1L, site.VersionIndex));
            case NodeKinds.Enrollment:
                var enrollment = await work.ReadAsync<Enrollment>(EnrollmentId.FromGuid(scope.Id), cancellationToken).ConfigureAwait(false);
                return enrollment is null ? null : scope.AtVersion(Math.Max(1L, enrollment.VersionIndex));
            case NodeKinds.CollectionInstance:
                var instance = await work.ReadAsync<CollectionInstance>(CollectionInstanceId.FromGuid(scope.Id), cancellationToken).ConfigureAwait(false);
                return instance is null ? null : scope.AtVersion(Math.Max(1L, instance.VersionIndex));
            default:
                var observation = await work.ReadAsync<Observation>(ObservationId.FromGuid(scope.Id), cancellationToken).ConfigureAwait(false);
                return observation is null ? null : scope.AtVersion(Math.Max(1L, observation.VersionIndex));
        }
    }
}

/// <summary>Records or checks a lock's or release's signature: meaning Approved or Responsibility, over the lock statement.</summary>
internal static class LockSignature
{
    public static async Task<KernelError?> RecordOrVerifyAsync(
        IAttestationVerifier verifier,
        ICommandContext context,
        AttestationId attestationId,
        AttestationTarget target,
        AttestationMeaning? meaning,
        DateTimeOffset? authenticatedAt,
        string? method,
        string reasonForChange,
        CancellationToken cancellationToken)
    {
        if (meaning is null && authenticatedAt is null && method is null)
        {
            return await CheckAsync(verifier, context, attestationId, target, cancellationToken).ConfigureAwait(false);
        }

        if (meaning is not (AttestationMeaning.Approved or AttestationMeaning.Responsibility))
        {
            return AssertionErrors.AttestationRejected.WithMessage("Lock signatures require meaning Approved or Responsibility.");
        }

        if (await context.Work.ExistsAsync<Attestation>(attestationId, cancellationToken).ConfigureAwait(false))
        {
            return KernelErrors.AlreadyExists;
        }

        var signed = Attestation.Sign(
            attestationId,
            context.TenantId,
            context.Actor,
            meaning.Value,
            target,
            authenticatedAt ?? default,
            method ?? string.Empty,
            context.RecordedAt,
            reasonForChange);
        if (signed.Value is not { } attestation)
        {
            return signed.Error!;
        }

        context.Work.Add(attestation);
        context.Work.Raise(new AttestationRecorded(attestation.TenantId, attestation.Id, attestation.ActorId, attestation.Meaning, attestation.Target));
        return null;
    }

    public static async Task<KernelError?> CheckAsync(
        IAttestationVerifier verifier, ICommandContext context, AttestationId attestation, AttestationTarget target, CancellationToken cancellationToken)
    {
        var approved = await verifier.VerifyAsync(
            new AttestationRequirement(context.TenantId, attestation, AttestationMeaning.Approved, target, context.Actor), cancellationToken).ConfigureAwait(false);
        if (approved.Satisfied)
        {
            return null;
        }

        var responsible = await verifier.VerifyAsync(
            new AttestationRequirement(context.TenantId, attestation, AttestationMeaning.Responsibility, target, context.Actor), cancellationToken).ConfigureAwait(false);
        return responsible.Satisfied
            ? null
            : AssertionErrors.AttestationRejected.WithMessage(approved.Reason ?? AssertionErrors.AttestationRejected.Message);
    }
}

/// <summary>
/// Lets <see cref="Attest"/> sign a lock statement before it is recorded (spec §10.5): the target is the Assertion that
/// will record it, which must not exist yet; the lock command recomputes the statement's hash from its own inputs.
/// </summary>
internal sealed class LockStatementAttestationCheck : IAttestationTargetCheck
{
    public string Kind => NodeKinds.Assertion;

    public async Task<KernelError?> CheckAsync(AttestationTarget target, ICommandContext context, CancellationToken cancellationToken) =>
        await context.Work.ExistsAsync<Assertion>(AssertionId.FromGuid(target.Id), cancellationToken).ConfigureAwait(false)
            ? TrustErrors.TargetNotSignable.WithMessage("This assertion is already recorded; sign a lock statement before recording it.")
            : null;
}
