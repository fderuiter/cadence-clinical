using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Identity;
using Cadence.Kernel.Modules;

namespace Cadence.Kernel.Application.Identity;

/// <summary>Handles <see cref="ConfigureIdentifierType"/> (<c>WORK-FEAT-740</c>, <c>WORK-FEAT-741</c>).</summary>
internal sealed class ConfigureIdentifierTypeHandler : ICommandHandler<ConfigureIdentifierType, IdentifierTypePolicyView>
{
    public async Task<CommandResult<IdentifierTypePolicyView>> HandleAsync(
        ConfigureIdentifierType command,
        ICommandContext context,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(command.Code))
        {
            return PatientIdentityErrors.IdentifierTypeCodeRequired;
        }

        if (string.IsNullOrWhiteSpace(command.DisplayName))
        {
            return PatientIdentityErrors.IdentifierTypeNameRequired;
        }

        if (!IdentifierValueValidator.IsValidRegexPattern(command.RegexPattern))
        {
            return PatientIdentityErrors.IdentifierTypeRegexInvalid;
        }

        if (command.MinSearchLength is < 1 or > 64)
        {
            return PatientIdentityErrors.IdentifierTypeMinSearchLengthInvalid;
        }

        var normalizedCode = command.Code.Trim().ToUpperInvariant();
        var existingById = await context.Work.FindAsync<IdentifierTypePolicy>(command.IdentifierTypeId, cancellationToken).ConfigureAwait(false);
        if (existingById is not null)
        {
            existingById.Update(
                command.DisplayName,
                command.RegexPattern,
                command.CheckDigitAlgorithm,
                command.UniquenessScope,
                command.MinSearchLength,
                command.IsRequiredForRegistration,
                command.IsActive);
            context.Work.Raise(new IdentifierTypeConfigured(context.TenantId, existingById.Id, existingById.Code));
            return CommandResult<IdentifierTypePolicyView>.Success(existingById.ToView());
        }

        var existingByCode = await context.Work.ReadAllAsync<IdentifierTypePolicy>(
            p => p.TenantId == context.TenantId && p.Code == normalizedCode,
            cancellationToken).ConfigureAwait(false);
        if (existingByCode.Count > 0)
        {
            return KernelErrors.AlreadyExists;
        }

        var policy = IdentifierTypePolicy.Create(
            command.IdentifierTypeId,
            context.TenantId,
            normalizedCode,
            command.DisplayName,
            command.RegexPattern,
            command.CheckDigitAlgorithm,
            command.UniquenessScope,
            command.MinSearchLength,
            command.IsRequiredForRegistration,
            command.IsActive);

        context.Work.Add(policy);
        context.Work.Raise(new IdentifierTypeConfigured(context.TenantId, policy.Id, policy.Code));
        return CommandResult<IdentifierTypePolicyView>.Success(policy.ToView());
    }
}

/// <summary>
/// Handles <see cref="RegisterPatient"/> (<c>WORK-FEAT-739..742</c>): atomically creates a pseudonymous
/// <see cref="Participant"/>, seals demographics in <c>identity_vault.identity_records</c>, validates and seals
/// configurable identifiers with blind indexes, enforces scope uniqueness and preferred selection, and indexes name tokens.
/// </summary>
internal sealed class RegisterPatientHandler(
    IdentitySealer sealer,
    IPatientIdentityReadStore readStore)
    : ICommandHandler<RegisterPatient, RegisteredPatientIdentity>
{
    public async Task<CommandResult<RegisteredPatientIdentity>> HandleAsync(
        RegisterPatient command,
        ICommandContext context,
        CancellationToken cancellationToken)
    {
        if (command.Demographics is null)
        {
            return IdentityVaultErrors.DetailsRequired;
        }

        if (command.Demographics.Validate(IdentityLayer.Person) is { } detailsError)
        {
            return detailsError;
        }

        if (command.Identifiers is null || command.Identifiers.Count == 0)
        {
            return PatientIdentityErrors.IdentifierRequired;
        }

        var tenant = await context.Work.ReadAsync<Tenant>(context.TenantId, cancellationToken).ConfigureAwait(false);
        if (tenant is null)
        {
            return IdentityErrors.TenantUnknown;
        }

        if (!sealer.Serves(tenant.Residency))
        {
            return IdentityVaultErrors.ResidencyMismatch;
        }

        if (await context.Work.ExistsAsync<Participant>(command.ParticipantId, cancellationToken).ConfigureAwait(false))
        {
            return KernelErrors.AlreadyExists;
        }

        var policies = await context.Work.ReadAllAsync<IdentifierTypePolicy>(
            p => p.TenantId == context.TenantId && p.IsActive,
            cancellationToken).ConfigureAwait(false);
        var policyById = policies.ToDictionary(p => p.Id);

        var preferredCount = command.Identifiers.Count(i => i.IsPreferred);
        if (preferredCount > 1)
        {
            return PatientIdentityErrors.MultiplePreferredIdentifiers;
        }

        var autoPreferSole = preferredCount == 0 && command.Identifiers.Count == 1;
        var seenInBatch = new HashSet<string>(StringComparer.Ordinal);
        var stagedIdentifiers = new List<(PutPatientIdentifier Write, RegisteredPatientIdentifier View)>(command.Identifiers.Count);

        for (var index = 0; index < command.Identifiers.Count; index++)
        {
            var input = command.Identifiers[index];
            if (!policyById.TryGetValue(input.IdentifierTypeId, out var policy))
            {
                return PatientIdentityErrors.IdentifierTypeUnknown;
            }

            var validation = IdentifierValueValidator.Validate(input.Value, policy.ToValidationSpec());
            if (!validation.IsValid || validation.NormalizedValue is null)
            {
                return PatientIdentityErrors.IdentifierValueInvalid.WithMessage(
                    validation.FailureReason ?? PatientIdentityErrors.IdentifierValueInvalid.Message);
            }

            if (policy.UniquenessScope == IdentifierUniquenessScope.Location
                && (input.LocationId is null || input.LocationId == Guid.Empty))
            {
                return PatientIdentityErrors.LocationRequiredForScopedIdentifier;
            }

            var normalizedValue = validation.NormalizedValue;
            if (policy.UniquenessScope != IdentifierUniquenessScope.None)
            {
                var scopeKey = policy.UniquenessScope == IdentifierUniquenessScope.Global
                    ? $"G|{policy.Id:D}|{normalizedValue}"
                    : $"L|{policy.Id:D}|{input.LocationId:D}|{normalizedValue}";
                if (!seenInBatch.Add(scopeKey))
                {
                    return PatientIdentityErrors.DuplicateIdentifier;
                }
            }

            var identifierId = input.IdentifierId is { } givenId && givenId != Guid.Empty
                ? givenId
                : Guid.CreateVersion7();
            var sealedIdentifier = sealer.SealPatientIdentifier(context.TenantId, identifierId, policy.Id, normalizedValue);

            if (policy.UniquenessScope != IdentifierUniquenessScope.None)
            {
                var duplicate = await readStore.FindActiveDuplicateIdentifierAsync(
                    context.TenantId,
                    policy.Id,
                    policy.UniquenessScope,
                    input.LocationId,
                    sealedIdentifier.ValueBlindIndex,
                    cancellationToken).ConfigureAwait(false);
                if (duplicate is not null)
                {
                    return PatientIdentityErrors.DuplicateIdentifier;
                }
            }

            var isPreferred = input.IsPreferred || (autoPreferSole && index == 0);
            var scopeToken = policy.UniquenessScope switch
            {
                IdentifierUniquenessScope.Global => "global",
                IdentifierUniquenessScope.Location => "location",
                _ => "none",
            };

            stagedIdentifiers.Add((
                new PutPatientIdentifier(
                    identifierId,
                    command.ParticipantId,
                    policy.Id,
                    input.LocationId,
                    scopeToken,
                    sealedIdentifier,
                    isPreferred),
                new RegisteredPatientIdentifier(
                    identifierId,
                    policy.Id,
                    policy.Code,
                    input.LocationId,
                    isPreferred,
                    IsVoided: false)));
        }

        foreach (var requiredPolicy in policies.Where(p => p.IsRequiredForRegistration))
        {
            if (stagedIdentifiers.All(s => s.View.IdentifierTypeId != requiredPolicy.Id))
            {
                return PatientIdentityErrors.IdentifierRequired.WithMessage(
                    $"Required identifier type '{requiredPolicy.Code}' must be provided.");
            }
        }

        context.Work.Add(Participant.Register(command.ParticipantId, context.TenantId));
        context.Work.StageVaultWrite(new PutIdentityRecord(
            IdentityLayer.Person,
            command.ParticipantId.Value,
            sealer.Seal(context.TenantId, IdentityLayer.Person, command.ParticipantId.Value, command.Demographics)));

        var minSearchLength = policies.Count > 0 ? policies.Min(p => p.MinSearchLength) : 3;
        var primaryTokens = sealer.NameTokenBlindIndexes(
            context.TenantId,
            command.Demographics.GivenName,
            command.Demographics.FamilyName,
            minSearchLength);
        if (primaryTokens.Count > 0)
        {
            context.Work.StageVaultWrite(new PutPatientNameTokens(command.ParticipantId, NameVersion: 1, primaryTokens));
        }

        if (command.AdditionalNames is { Count: > 0 })
        {
            for (var i = 0; i < command.AdditionalNames.Count; i++)
            {
                var extra = command.AdditionalNames[i];
                var extraTokens = sealer.NameTokenBlindIndexes(
                    context.TenantId,
                    extra.GivenName,
                    extra.FamilyName,
                    minSearchLength);
                if (extraTokens.Count > 0)
                {
                    context.Work.StageVaultWrite(new PutPatientNameTokens(command.ParticipantId, NameVersion: i + 2, extraTokens));
                }
            }
        }

        foreach (var (write, _) in stagedIdentifiers)
        {
            context.Work.StageVaultWrite(write);
        }

        context.Work.StageVaultWrite(new PutPatientStewardshipState(
            command.ParticipantId,
            IsVoided: false,
            SupersededByParticipantId: null,
            VoidReason: null,
            VoidedAt: null));

        context.Work.Raise(new PatientRegistered(context.TenantId, command.ParticipantId, stagedIdentifiers.Count));
        var views = stagedIdentifiers.Select(s => s.View).ToArray();
        var preferredId = views.FirstOrDefault(v => v.IsPreferred)?.IdentifierId;
        return CommandResult<RegisteredPatientIdentity>.Success(
            new RegisteredPatientIdentity(command.ParticipantId, preferredId, views));
    }
}

/// <summary>Handles <see cref="SetPreferredPatientIdentifier"/> (<c>WORK-FEAT-742</c>).</summary>
internal sealed class SetPreferredPatientIdentifierHandler(IPatientIdentityReadStore readStore)
    : ICommandHandler<SetPreferredPatientIdentifier, RegisteredPatientIdentifier>
{
    public async Task<CommandResult<RegisteredPatientIdentifier>> HandleAsync(
        SetPreferredPatientIdentifier command,
        ICommandContext context,
        CancellationToken cancellationToken)
    {
        if (!await context.Work.ExistsAsync<Participant>(command.ParticipantId, cancellationToken).ConfigureAwait(false))
        {
            return PatientIdentityErrors.PatientNotFound;
        }

        var identifier = await readStore.FindIdentifierAsync(context.TenantId, command.IdentifierId, cancellationToken).ConfigureAwait(false);
        if (identifier is null || identifier.ParticipantId != command.ParticipantId || identifier.IsVoided || identifier.ErasedAt is not null)
        {
            return PatientIdentityErrors.IdentifierNotFound;
        }

        var policy = await context.Work.ReadAsync<IdentifierTypePolicy>(identifier.IdentifierTypeId, cancellationToken).ConfigureAwait(false);
        context.Work.StageVaultWrite(new SetPreferredPatientIdentifierWrite(command.ParticipantId, command.IdentifierId));
        context.Work.Raise(new PreferredPatientIdentifierUpdated(context.TenantId, command.ParticipantId, command.IdentifierId));

        return CommandResult<RegisteredPatientIdentifier>.Success(
            new RegisteredPatientIdentifier(
                identifier.IdentifierId,
                identifier.IdentifierTypeId,
                policy?.Code ?? string.Empty,
                identifier.LocationId,
                IsPreferred: true,
                IsVoided: false));
    }
}

/// <summary>Handles <see cref="WithdrawPatientIdentifier"/> (<c>WORK-FEAT-744</c>).</summary>
internal sealed class WithdrawPatientIdentifierHandler(IPatientIdentityReadStore readStore)
    : ICommandHandler<WithdrawPatientIdentifier, RegisteredPatientIdentifier>
{
    public async Task<CommandResult<RegisteredPatientIdentifier>> HandleAsync(
        WithdrawPatientIdentifier command,
        ICommandContext context,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(command.ReasonForChange))
        {
            return PatientIdentityErrors.WithdrawalReasonRequired;
        }

        var identifier = await readStore.FindIdentifierAsync(context.TenantId, command.IdentifierId, cancellationToken).ConfigureAwait(false);
        if (identifier is null || identifier.ParticipantId != command.ParticipantId || identifier.IsVoided || identifier.ErasedAt is not null)
        {
            return PatientIdentityErrors.IdentifierNotFound;
        }

        var policy = await context.Work.ReadAsync<IdentifierTypePolicy>(identifier.IdentifierTypeId, cancellationToken).ConfigureAwait(false);
        context.Work.StageVaultWrite(new WithdrawPatientIdentifierWrite(
            command.IdentifierId,
            command.ReasonForChange.Trim(),
            context.Actor.Id,
            context.RecordedAt));
        context.Work.Raise(new PatientIdentifierWithdrawn(context.TenantId, command.ParticipantId, command.IdentifierId));

        return CommandResult<RegisteredPatientIdentifier>.Success(
            new RegisteredPatientIdentifier(
                identifier.IdentifierId,
                identifier.IdentifierTypeId,
                policy?.Code ?? string.Empty,
                identifier.LocationId,
                IsPreferred: false,
                IsVoided: true));
    }
}

/// <summary>Handles <see cref="ConsolidateDuplicatePatients"/> (<c>WORK-FEAT-745</c>).</summary>
internal sealed class ConsolidateDuplicatePatientsHandler(IPatientIdentityReadStore readStore)
    : ICommandHandler<ConsolidateDuplicatePatients, PatientConsolidationResult>
{
    private const int MaxSupersessionChainDepth = 16;

    public async Task<CommandResult<PatientConsolidationResult>> HandleAsync(
        ConsolidateDuplicatePatients command,
        ICommandContext context,
        CancellationToken cancellationToken)
    {
        if (command.SurvivorParticipantId.IsEmpty
            || command.DuplicateParticipantId.IsEmpty
            || command.SurvivorParticipantId == command.DuplicateParticipantId)
        {
            return PatientIdentityErrors.SelfConsolidationForbidden;
        }

        if (string.IsNullOrWhiteSpace(command.ReasonForChange))
        {
            return PatientIdentityErrors.WithdrawalReasonRequired;
        }

        if (!await context.Work.ExistsAsync<Participant>(command.SurvivorParticipantId, cancellationToken).ConfigureAwait(false)
            || !await context.Work.ExistsAsync<Participant>(command.DuplicateParticipantId, cancellationToken).ConfigureAwait(false))
        {
            return PatientIdentityErrors.PatientNotFound;
        }

        var duplicateState = await readStore.GetStewardshipStateAsync(
            context.TenantId,
            command.DuplicateParticipantId,
            cancellationToken).ConfigureAwait(false);
        if (duplicateState is { IsVoided: true } or { SupersededByParticipantId: not null })
        {
            return PatientIdentityErrors.DuplicateAlreadyVoided;
        }

        var survivorState = await readStore.GetStewardshipStateAsync(
            context.TenantId,
            command.SurvivorParticipantId,
            cancellationToken).ConfigureAwait(false);
        if (survivorState is { IsVoided: true } or { SupersededByParticipantId: not null })
        {
            return PatientIdentityErrors.SurvivorNotActive;
        }

        var cursor = command.SurvivorParticipantId;
        for (var hop = 0; hop < MaxSupersessionChainDepth; hop++)
        {
            var state = hop == 0
                ? survivorState
                : await readStore.GetStewardshipStateAsync(context.TenantId, cursor, cancellationToken).ConfigureAwait(false);
            if (state?.SupersededByParticipantId is not { } next)
            {
                break;
            }

            if (next == command.DuplicateParticipantId)
            {
                return PatientIdentityErrors.ConsolidationCycleForbidden;
            }

            cursor = next;
        }

        var movedLink = PatientMovedLink.Record(
            Guid.CreateVersion7(),
            context.TenantId,
            "ParticipantIdentity",
            command.DuplicateParticipantId.Value,
            command.DuplicateParticipantId,
            command.SurvivorParticipantId,
            context.Actor.Id,
            context.RecordedAt);
        context.Work.Add(movedLink);

        const int movedLinkCount = 1;

        context.Work.StageVaultWrite(new PutPatientStewardshipState(
            command.DuplicateParticipantId,
            IsVoided: true,
            SupersededByParticipantId: command.SurvivorParticipantId,
            VoidReason: command.ReasonForChange.Trim(),
            VoidedAt: context.RecordedAt));
        context.Work.Raise(new DuplicatePatientsConsolidated(
            context.TenantId,
            command.SurvivorParticipantId,
            command.DuplicateParticipantId,
            movedLinkCount));

        return CommandResult<PatientConsolidationResult>.Success(
            new PatientConsolidationResult(command.SurvivorParticipantId, command.DuplicateParticipantId, movedLinkCount));
    }
}

/// <summary>
/// Handles <see cref="RevealPatientIdentity"/> (<c>WORK-AMB-716</c>, 21 CFR Part 11): verifies the patient and
/// vault record exist, raises <see cref="PatientIdentityRevealed"/>, and commits an immutable audit entry before
/// the API endpoint unseals the patient's direct identity.
/// </summary>
internal sealed class RevealPatientIdentityHandler(IdentitySealer sealer, IIdentityVaultStore vaultStore)
    : ICommandHandler<RevealPatientIdentity, IdentityRevealReceipt>
{
    public async Task<CommandResult<IdentityRevealReceipt>> HandleAsync(
        RevealPatientIdentity command,
        ICommandContext context,
        CancellationToken cancellationToken)
    {
        if (await VaultChecks.ResidencyAsync(context, sealer, cancellationToken).ConfigureAwait(false) is { } residencyError)
        {
            return residencyError;
        }

        if (!await context.Work.ExistsAsync<Participant>(command.ParticipantId, cancellationToken).ConfigureAwait(false))
        {
            return PatientIdentityErrors.PatientNotFound;
        }

        var stored = await vaultStore.FindAsync(
            context.TenantId,
            IdentityLayer.Person,
            command.ParticipantId.Value,
            cancellationToken).ConfigureAwait(false);
        if (stored is null)
        {
            return IdentityVaultErrors.NotRecorded;
        }

        if (stored.IsErased)
        {
            return IdentityVaultErrors.Erased;
        }

        context.Work.Raise(new PatientIdentityRevealed(context.TenantId, command.ParticipantId));
        return CommandResult<IdentityRevealReceipt>.Success(
            new IdentityRevealReceipt(IdentityLayer.Person, command.ParticipantId.Value));
    }
}
