using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Application.Authorization;
using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Application.Trust;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Events;
using Cadence.Kernel.Execution;
using Cadence.Kernel.Modules;
using Cadence.Kernel.References;
using Cadence.Kernel.Trust;

namespace Cadence.Kernel.Application.Protocol;

/// <summary>
/// What a signed protocol decision (approve, withdraw) and the changes before it share: the check that a decision was
/// made on the version's current revision and content, and the steps that commit with the decision in its one
/// transaction (K-TX-1 as amended by ADR-KERNEL-20261227-protocol-decisions-commit-as-one).
/// </summary>
internal static class ProtocolDecisions
{
    private static readonly Capability SignCapability = new("attestation.sign", VerbClass.Execute);
    private static readonly Capability DefineRequirementCapability = new("qualification_requirement.define", VerbClass.Approve);

    /// <summary>
    /// The refusal of a change made from <paramref name="expected"/> when <paramref name="version"/> has moved since, or
    /// null when it has not or the caller named no revision. The check comes before every other one: what the caller read
    /// is no longer there, so nothing else the change says about the version can be judged.
    /// </summary>
    public static KernelError? RevisionConflict(ProtocolVersion version, long? expected) =>
        expected is not { } read || read == version.VersionIndex
            ? null
            : KernelErrors.ConcurrencyConflict.WithMessage(
                $"Protocol version {version.Number} is at revision {version.VersionIndex}, but this change was made from revision {read}. Load it again and repeat the change.");

    /// <summary>
    /// The refusal of an import merged onto <paramref name="expected"/> when <paramref name="basis"/>, the version it would
    /// now change or fork, is another version or has moved since; null when it matches or the caller named none.
    /// </summary>
    public static KernelError? BasisConflict(ProtocolVersion? basis, NodeRef? expected)
    {
        if (expected is null)
        {
            return null;
        }

        if (basis is not null && expected.Unversioned() == NodeRef.For(basis.Id))
        {
            return RevisionConflict(basis, expected.Version);
        }

        var current = basis is null ? "none" : $"version {basis.Number}";
        return KernelErrors.ConcurrencyConflict.WithMessage(
            $"This change was made from {expected}, but the study's current protocol version is {current}. Load the study again and repeat the change.");
    }

    /// <summary>
    /// Records the signature of a decision on <paramref name="version"/> when the command carries one, and otherwise, or
    /// when that attestation already exists, verifies the recorded attestation. Returns the refusal, or null.
    /// </summary>
    public static async Task<KernelError?> SignOrVerifyAsync(
        IAttestationVerifier verifier,
        IAuthorizationProbe? probe,
        ICommandContext context,
        AttestationId attestationId,
        AttestationMeaning meaning,
        ProtocolVersion version,
        ProtocolDecisionSignature? signature,
        string? expectedContentHash,
        string reason,
        CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(expectedContentHash)
            && !string.Equals(expectedContentHash, version.ContentHash, StringComparison.Ordinal))
        {
            return TrustErrors.TargetContentChanged;
        }

        if (signature is null || await context.Work.ExistsAsync<Attestation>(attestationId, cancellationToken).ConfigureAwait(false))
        {
            return await ProtocolVersionStates.VerifyAsync(verifier, context, attestationId, meaning, version, cancellationToken).ConfigureAwait(false);
        }

        if (await SigningRefusalAsync(probe, context, version, cancellationToken).ConfigureAwait(false) is { } denied)
        {
            return denied;
        }

        var signed = Attestation.Sign(
            attestationId,
            context.TenantId,
            context.Actor,
            meaning,
            version.SignableTarget!,
            signature.AuthenticatedAt,
            signature.Method,
            context.RecordedAt,
            reason);
        if (signed.Value is not { } attestation)
        {
            return signed.Error!;
        }

        context.Work.Add(attestation);
        context.Work.Raise(new AttestationRecorded(attestation.TenantId, attestation.Id, attestation.ActorId, attestation.Meaning, attestation.Target));
        return null;
    }

    /// <summary>
    /// Defines the qualifications <paramref name="command"/> asks for before people capture data under the approved
    /// version, when the approver may define them. One that already exists is left as it is.
    /// </summary>
    public static async Task<KernelError?> DefineCaptureRequirementsAsync(
        IAuthorizationProbe? probe,
        ICommandContext context,
        ApproveProtocolVersion command,
        ProtocolVersion version,
        CancellationToken cancellationToken)
    {
        if (command.CaptureRequirements is not { Count: > 0 } requested
            || probe is null
            || !(await probe.CanIAsync(context.TenantId, DefineRequirementCapability, NodeRef.For(version.StudyId), cancellationToken).ConfigureAwait(false)).Permitted)
        {
            return null;
        }

        foreach (var item in requested)
        {
            if (await context.Work.ExistsAsync<QualificationRequirement>(item.RequirementId, cancellationToken).ConfigureAwait(false))
            {
                continue;
            }

            var defined = QualificationRequirement.Define(
                item.RequirementId,
                context.TenantId,
                item.Capability,
                item.QualificationCode,
                version.Id,
                AuthorityScope.Study(version.StudyId),
                DateTimeOffset.UnixEpoch,
                validTo: null,
                context.Actor,
                context.RecordedAt);
            if (defined.Value is not { } requirement)
            {
                return defined.Error!;
            }

            context.Work.Add(requirement);
            var state = requirement.State();
            context.Work.Raise(new QualificationRequirementDefined(
                requirement.TenantId, requirement.Id, requirement.Capability, requirement.QualificationCode, requirement.ProtocolVersionId,
                requirement.Scope, state.ValidFrom!.Value, state.ValidTo));
        }

        return null;
    }

    /// <summary>
    /// Ends every effectivity of a withdrawn version at the withdrawal's instant (spec §7.1), so that no form, site or
    /// participant is given the version from then on. What was in force before stays readable as of its own time (K-TIME-8).
    /// </summary>
    public static async Task<KernelError?> EndEffectivitiesAsync(ICommandContext context, ProtocolVersion version, CancellationToken cancellationToken)
    {
        var versionId = version.Id;
        var declared = await context.Work
            .ReadAllHeadAsync<Effectivity>(e => e.ProtocolVersionId == versionId && e.Status != EffectivityStatus.Withdrawn, cancellationToken)
            .ConfigureAwait(false);
        foreach (var id in declared.Select(e => e.Id).OrderBy(id => id.Value))
        {
            if (await context.Work.FindAsync<Effectivity>(id, cancellationToken).ConfigureAwait(false) is not { } effectivity)
            {
                continue;
            }

            var from = effectivity.Status;
            if (effectivity.ChangeStatus(EffectivityStatus.Withdrawn, [], context.RecordedAt, context.RecordedAt) is not null)
            {
                // The effectivity took its current status at this same instant or was withdrawn just now; a retry reads it again.
                return KernelErrors.ConcurrencyConflict;
            }

            context.Work.Raise(
                new EffectivityStatusChanged(
                    effectivity.TenantId, effectivity.Id, effectivity.ProtocolVersionId, from, effectivity.Status, effectivity.StatusSince, []),
                effectivity.StatusSince);
        }

        return null;
    }

    /// <summary>Signing needs its own capability besides the decision's, as it did when the signature was a command of its own.</summary>
    private static async Task<KernelError?> SigningRefusalAsync(
        IAuthorizationProbe? probe, ICommandContext context, ProtocolVersion version, CancellationToken cancellationToken)
    {
        if (probe is null)
        {
            return KernelErrors.AuthorizationDenied;
        }

        var resource = NodeRef.For(version.Id);
        var decision = await probe.CanIAsync(context.TenantId, SignCapability, resource, cancellationToken).ConfigureAwait(false);
        return decision.Permitted
            ? null
            : KernelErrors.AuthorizationDenied.WithMessage(decision.Reason ?? KernelErrors.AuthorizationDenied.Message) with
            {
                Explanation = decision.Explain(nameof(Attest), resource),
            };
    }
}
