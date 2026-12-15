using System;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Events;
using Cadence.Kernel.Explanations;
using Cadence.Kernel.Governance;
using Cadence.Kernel.Identity;
using Cadence.Kernel.Modules;
using Cadence.Kernel.References;

namespace Cadence.Kernel.Application.Identity;

/// <summary>Handles <see cref="RegisterPersonalFieldInventory"/> (<c>CORE-NFR-714</c>).</summary>
internal sealed class RegisterPersonalFieldInventoryHandler(IPrivacyGovernanceStore privacyStore)
    : ICommandHandler<RegisterPersonalFieldInventory, PersonalFieldInventoryEntry>
{
    public async Task<CommandResult<PersonalFieldInventoryEntry>> HandleAsync(
        RegisterPersonalFieldInventory command,
        ICommandContext context,
        CancellationToken cancellationToken)
    {
        string fieldKey = command.FieldKey?.Trim() ?? string.Empty;
        string dataDomain = command.DataDomain?.Trim() ?? string.Empty;
        string purpose = command.ProcessingPurpose?.Trim() ?? string.Empty;
        string regime = command.RegulatoryRegime?.Trim() ?? string.Empty;
        string? gdprBasis = string.IsNullOrWhiteSpace(command.GdprLawfulBasis) ? null : command.GdprLawfulBasis.Trim();
        string? hipaaRef = string.IsNullOrWhiteSpace(command.HipaaAuthorizationRef) ? null : command.HipaaAuthorizationRef.Trim();
        string retentionPeriod = command.RetentionPeriod?.Trim() ?? string.Empty;
        string retentionTrigger = command.RetentionTrigger?.Trim() ?? string.Empty;
        string accessCapability = command.RequiredAccessCapability?.Trim() ?? string.Empty;
        string dispositionMethod = command.DispositionMethod?.Trim() ?? string.Empty;

        if (fieldKey.Length is 0 or > 256
            || !PrivacyDataDomains.All.Contains(dataDomain)
            || purpose.Length is 0 or > 1000
            || !PrivacyRegulatoryRegimes.All.Contains(regime)
            || retentionPeriod.Length is 0 or > 256
            || retentionTrigger.Length is 0 or > 256
            || accessCapability.Length is 0 or > 128
            || !PrivacyDispositionMethods.All.Contains(dispositionMethod))
        {
            return PrivacyGovernanceErrors.FieldInventoryInvalid;
        }

        if (regime is PrivacyRegulatoryRegimes.Gdpr or PrivacyRegulatoryRegimes.GdprAndHipaa && gdprBasis is null)
        {
            return PrivacyGovernanceErrors.FieldInventoryInvalid.WithMessage("GDPR lawful basis is required when regulatory regime includes GDPR.");
        }

        if (regime is PrivacyRegulatoryRegimes.Hipaa or PrivacyRegulatoryRegimes.GdprAndHipaa && hipaaRef is null)
        {
            return PrivacyGovernanceErrors.FieldInventoryInvalid.WithMessage("HIPAA authorization reference is required when regulatory regime includes HIPAA.");
        }

        if ((gdprBasis is not null && gdprBasis.Length > 256) || (hipaaRef is not null && hipaaRef.Length > 256))
        {
            return PrivacyGovernanceErrors.FieldInventoryInvalid;
        }

        Guid entryId = command.EntryId == Guid.Empty ? Guid.CreateVersion7() : command.EntryId;
        var existingEntries = await privacyStore.ListPersonalFieldInventoryAsync(context.TenantId, dataDomain, cancellationToken).ConfigureAwait(false);
        int nextVersion = 1;
        foreach (var existing in existingEntries)
        {
            if (string.Equals(existing.FieldKey, fieldKey, StringComparison.Ordinal))
            {
                entryId = existing.Id;
                nextVersion = existing.VersionIndex + 1;
                break;
            }
        }

        context.Work.StageVaultWrite(new PutPersonalFieldInventoryWrite(
            entryId,
            fieldKey,
            dataDomain,
            purpose,
            regime,
            gdprBasis,
            hipaaRef,
            retentionPeriod,
            retentionTrigger,
            accessCapability,
            dispositionMethod,
            context.Actor.Id,
            context.RecordedAt));
        context.Work.Raise(new PersonalFieldInventoryRecorded(context.TenantId, entryId, dataDomain, fieldKey, regime));

        return CommandResult<PersonalFieldInventoryEntry>.Success(new PersonalFieldInventoryEntry(
            entryId,
            context.TenantId,
            fieldKey,
            dataDomain,
            purpose,
            regime,
            gdprBasis,
            hipaaRef,
            retentionPeriod,
            retentionTrigger,
            accessCapability,
            dispositionMethod,
            nextVersion,
            context.Actor.Id,
            context.RecordedAt));
    }
}

/// <summary>Handles <see cref="CreatePrivacyDisposition"/> (<c>CORE-NFR-714</c>).</summary>
internal sealed class CreatePrivacyDispositionHandler(IPrivacyGovernanceStore privacyStore)
    : ICommandHandler<CreatePrivacyDisposition, PrivacyDispositionRecord>
{
    public async Task<CommandResult<PrivacyDispositionRecord>> HandleAsync(
        CreatePrivacyDisposition command,
        ICommandContext context,
        CancellationToken cancellationToken)
    {
        if (command.SubjectId == Guid.Empty
            || !Enum.IsDefined(command.RequestType)
            || !Enum.IsDefined(command.SubjectKind)
            || !Enum.IsDefined(command.JurisdictionalFramework))
        {
            return PrivacyGovernanceErrors.DispositionInvalid;
        }

        IdentityLayer layer = command.SubjectKind == DsarSubjectKind.Person ? IdentityLayer.Person : IdentityLayer.SiteLocal;
        if (!await VaultChecks.ExistsAsync(context, layer, command.SubjectId, cancellationToken).ConfigureAwait(false))
        {
            return IdentityVaultErrors.SubjectUnknown;
        }

        Guid dispositionId = command.DispositionId == Guid.Empty ? Guid.CreateVersion7() : command.DispositionId;
        if (command.DispositionId != Guid.Empty
            && await privacyStore.FindDispositionAsync(context.TenantId, dispositionId, cancellationToken).ConfigureAwait(false) is not null)
        {
            return PrivacyGovernanceErrors.DispositionAlreadyExists;
        }

        context.Work.StageVaultWrite(new InsertPrivacyDispositionWrite(
            dispositionId,
            command.RequestType.ToString(),
            command.SubjectKind.ToString(),
            command.SubjectId,
            command.JurisdictionalFramework.ToString(),
            DsarLegalHoldStatus.Pending.ToString(),
            DsarDispositionStatus.Requested.ToString(),
            context.Actor.Id,
            context.RecordedAt));
        context.Work.Raise(new PrivacyDispositionCreated(
            context.TenantId,
            dispositionId,
            command.RequestType.ToString(),
            command.SubjectKind.ToString(),
            command.SubjectId,
            command.JurisdictionalFramework.ToString()));

        return CommandResult<PrivacyDispositionRecord>.Success(new PrivacyDispositionRecord(
            dispositionId,
            context.TenantId,
            command.RequestType,
            command.SubjectKind,
            command.SubjectId,
            command.JurisdictionalFramework,
            DsarLegalHoldStatus.Pending,
            DsarDispositionStatus.Requested,
            context.Actor.Id,
            context.RecordedAt,
            Receipt: null));
    }
}

/// <summary>Handles <see cref="CompletePrivacyDisposition"/> (<c>CORE-NFR-714</c>).</summary>
internal sealed class CompletePrivacyDispositionHandler(
    IPrivacyGovernanceStore privacyStore,
    IIdentityVaultStore vaultStore,
    IdentitySealer sealer,
    ILegalHoldGuard? legalHoldGuard = null) : ICommandHandler<CompletePrivacyDisposition, PrivacyDispositionRecord>
{
    public async Task<CommandResult<PrivacyDispositionRecord>> HandleAsync(
        CompletePrivacyDisposition command,
        ICommandContext context,
        CancellationToken cancellationToken)
    {
        if (command.DispositionId == Guid.Empty
            || command.OutcomeStatus is not (DsarDispositionStatus.Completed or DsarDispositionStatus.RefusedLegalHold or DsarDispositionStatus.RefusedJurisdiction))
        {
            return PrivacyGovernanceErrors.DispositionInvalid;
        }

        string? notes = string.IsNullOrWhiteSpace(command.OutcomeNotes) ? null : command.OutcomeNotes.Trim();
        if (notes is not null && notes.Length > 1000)
        {
            return PrivacyGovernanceErrors.DispositionInvalid.WithMessage("Outcome notes must be 1000 characters or fewer.");
        }

        PrivacyDispositionRecord? existing = await privacyStore
            .FindDispositionAsync(context.TenantId, command.DispositionId, cancellationToken)
            .ConfigureAwait(false);
        if (existing is null)
        {
            return PrivacyGovernanceErrors.DispositionNotFound;
        }

        if (existing.Status is DsarDispositionStatus.Completed or DsarDispositionStatus.RefusedLegalHold or DsarDispositionStatus.RefusedJurisdiction)
        {
            return PrivacyGovernanceErrors.DispositionAlreadyTerminal;
        }

        IdentityLayer layer = existing.SubjectKind == DsarSubjectKind.Person ? IdentityLayer.Person : IdentityLayer.SiteLocal;
        if (command.OutcomeStatus == DsarDispositionStatus.Completed
            && existing.RequestType != DsarRequestType.Erasure
            && await VaultChecks.ResidencyAsync(context, sealer, cancellationToken).ConfigureAwait(false) is { } residencyError)
        {
            return residencyError;
        }

        DsarLegalHoldStatus holdStatus = existing.LegalHoldStatus;
        if (existing.RequestType == DsarRequestType.Erasure && command.OutcomeStatus != DsarDispositionStatus.RefusedJurisdiction)
        {
            (DsarLegalHoldStatus evaluatedStatus, KernelError? holdError) = await EvaluateLegalHoldAsync(
                context, layer, existing.SubjectId, cancellationToken).ConfigureAwait(false);
            holdStatus = evaluatedStatus;

            if (command.OutcomeStatus == DsarDispositionStatus.Completed)
            {
                if (holdError is not null)
                {
                    return holdError;
                }

                StoredIdentity? stored = await vaultStore
                    .FindAsync(context.TenantId, layer, existing.SubjectId, cancellationToken)
                    .ConfigureAwait(false);
                if (stored is { IsErased: false })
                {
                    context.Work.StageVaultWrite(new ShredIdentityRecord(layer, existing.SubjectId));
                    context.Work.Raise(new IdentityErased(context.TenantId, layer, existing.SubjectId));
                }
            }
        }

        DsarFulfillmentMode fulfillmentMode = ResolveFulfillmentMode(command.OutcomeStatus, existing.RequestType);

        string linkedAuditEventId = (context.ActivityId != Guid.Empty ? context.ActivityId : Guid.CreateVersion7()).ToString("D");
        string digest = ComputeVerificationDigest(
            context.TenantId,
            existing,
            command.OutcomeStatus,
            holdStatus,
            fulfillmentMode,
            context.Actor.Id,
            context.RecordedAt,
            linkedAuditEventId);

        context.Work.StageVaultWrite(new CompletePrivacyDispositionWrite(
            existing.Id,
            holdStatus.ToString(),
            command.OutcomeStatus.ToString(),
            context.Actor.Id,
            context.RecordedAt,
            digest,
            linkedAuditEventId,
            notes,
            fulfillmentMode.ToString()));
        context.Work.Raise(new PrivacyDispositionCompleted(
            context.TenantId,
            existing.Id,
            command.OutcomeStatus.ToString(),
            holdStatus.ToString(),
            digest));

        var receipt = new PrivacyDispositionReceipt(digest, context.RecordedAt, context.Actor.Id, linkedAuditEventId, notes, fulfillmentMode);
        return CommandResult<PrivacyDispositionRecord>.Success(existing with
        {
            LegalHoldStatus = holdStatus,
            Status = command.OutcomeStatus,
            Receipt = receipt,
        });
    }

    private async Task<(DsarLegalHoldStatus Status, KernelError? BlockingError)> EvaluateLegalHoldAsync(
        ICommandContext context,
        IdentityLayer layer,
        Guid subjectId,
        CancellationToken cancellationToken)
    {
        NodeRef subjectRef = layer == IdentityLayer.Person
            ? NodeRef.For(PersonId.FromGuid(subjectId))
            : NodeRef.For(ParticipantId.FromGuid(subjectId));

        if (legalHoldGuard is null)
        {
            return (DsarLegalHoldStatus.Unconfirmed, BuildLegalHoldError(
                LegalHoldErrors.HoldStateUnconfirmed,
                "Legal-hold guard is not configured; erasure disposition is blocked fail-closed.",
                subjectRef));
        }

        LegalHoldCheckRequest request = layer == IdentityLayer.Person
            ? new LegalHoldCheckRequest(
                context.TenantId,
                LegalHoldScope.Subject,
                $"person:{subjectId:D}",
                "CompletePrivacyDisposition",
                RecordClass: "PersonIdentity",
                PersonId: PersonId.FromGuid(subjectId))
            : new LegalHoldCheckRequest(
                context.TenantId,
                LegalHoldScope.Subject,
                $"participant:{subjectId:D}",
                "CompletePrivacyDisposition",
                RecordClass: "SiteLocalIdentity",
                ParticipantId: ParticipantId.FromGuid(subjectId));

        LegalHoldEvaluation evaluation = await legalHoldGuard.EvaluateAsync(request, cancellationToken).ConfigureAwait(false);
        if (evaluation.Decision == LegalHoldDecision.BlockedActive)
        {
            return (DsarLegalHoldStatus.BlockedActive, BuildLegalHoldError(
                LegalHoldErrors.DispositionBlocked,
                evaluation.Reason,
                subjectRef));
        }

        if (evaluation.Decision != LegalHoldDecision.Clear || !evaluation.HoldStateConfirmed)
        {
            return (DsarLegalHoldStatus.Unconfirmed, BuildLegalHoldError(
                LegalHoldErrors.HoldStateUnconfirmed,
                evaluation.Reason,
                subjectRef));
        }

        return (DsarLegalHoldStatus.Clear, null);
    }

    private static KernelError BuildLegalHoldError(KernelError error, string reason, NodeRef subjectRef)
    {
        var condition = new EvaluatedCondition("legal_hold.clear", reason, Met: false, [subjectRef]);
        return error.WithMessage(reason) with
        {
            Explanation = new Explanation(
                subjectRef,
                reason,
                "kernel.legal_hold",
                [new ExplanationStep(reason, [subjectRef])],
                [condition],
                [new NextAction("Release active legal holds or verify legal-hold registry availability before retrying erasure disposition.", "legal_hold.release", subjectRef)]),
        };
    }

    private static DsarFulfillmentMode ResolveFulfillmentMode(DsarDispositionStatus outcomeStatus, DsarRequestType requestType)
    {
        if (outcomeStatus != DsarDispositionStatus.Completed)
        {
            return DsarFulfillmentMode.Refused;
        }

        return requestType == DsarRequestType.Erasure
            ? DsarFulfillmentMode.AutomatedVaultErasure
            : DsarFulfillmentMode.AttestedExternalFulfillment;
    }

    internal static string ComputeVerificationDigest(
        TenantId tenantId,
        PrivacyDispositionRecord record,
        DsarDispositionStatus outcomeStatus,
        DsarLegalHoldStatus legalHoldStatus,
        DsarFulfillmentMode fulfillmentMode,
        string actorId,
        DateTimeOffset completedAtUtc,
        string linkedAuditEventId)
    {
        string canonical = string.Join(
            '|',
            tenantId.Value.ToString("D"),
            record.Id.ToString("D"),
            record.RequestType.ToString(),
            record.SubjectKind.ToString(),
            record.SubjectId.ToString("D"),
            record.JurisdictionalFramework.ToString(),
            outcomeStatus.ToString(),
            legalHoldStatus.ToString(),
            fulfillmentMode.ToString(),
            actorId,
            completedAtUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
            linkedAuditEventId);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
    }
}
