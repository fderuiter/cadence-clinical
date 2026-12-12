using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Governance;
using Cadence.Kernel.Modules;

using Microsoft.Extensions.DependencyInjection;

namespace Cadence.Kernel.Application.Governance;

/// <summary>
/// Handles <see cref="PlaceLegalHold"/> (<c>PLAT-FEAT-703</c> Req 8): records an insert-only active hold in
/// <c>kernel.legal_holds</c> and, when scoped to a <see cref="LegalHoldScope.Study"/>, updates
/// <c>kernel.studies.legal_hold_active</c> directly through <see cref="Study.SetLegalHold"/> so study hold state is
/// never duplicated.
/// </summary>
internal sealed class PlaceLegalHoldHandler : ICommandHandler<PlaceLegalHold, LegalHoldRecord>
{
    public async Task<CommandResult<LegalHoldRecord>> HandleAsync(
        PlaceLegalHold command,
        ICommandContext context,
        CancellationToken cancellationToken)
    {
        string scopeKey = (command.ScopeKey ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(scopeKey))
        {
            return LegalHoldErrors.ScopeKeyRequired;
        }

        if (command.Scope == LegalHoldScope.Study)
        {
            if (!TryParseStudyId(scopeKey, out StudyId studyId))
            {
                return LegalHoldErrors.ScopeKeyRequired.WithMessage($"Study scope key '{scopeKey}' must be a valid study UUID or NodeRef.");
            }

            Study? study = await context.Work.FindAsync<Study>(studyId, cancellationToken).ConfigureAwait(false);
            if (study is null)
            {
                return LegalHoldErrors.StudyNotFound;
            }

            await context.Work.LockAsync<Study>(studyId, cancellationToken).ConfigureAwait(false);
            study.SetLegalHold(true);
            scopeKey = $"study:{studyId.Value:D}";
        }

        Guid holdId = command.HoldId == Guid.Empty ? Guid.CreateVersion7() : command.HoldId;
        string trimmedReason = command.ReasonForChange.Trim();
        var record = new LegalHoldRecord(
            holdId,
            context.TenantId,
            command.Scope,
            scopeKey,
            LegalHoldStatus.Active,
            trimmedReason,
            context.Actor.Id,
            context.RecordedAt);

        context.Work.StageLegalHoldWrite(new StageLegalHoldEvent(
            Guid.CreateVersion7(),
            holdId,
            context.TenantId,
            command.Scope,
            scopeKey,
            LegalHoldStatus.Active,
            trimmedReason,
            context.Actor.Id,
            context.RecordedAt));

        return CommandResult<LegalHoldRecord>.Success(record);
    }

    internal static bool TryParseStudyId(string scopeKey, out StudyId studyId)
    {
        string trimmed = (scopeKey ?? string.Empty).Trim();
        if (trimmed.StartsWith("study:", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed["study:".Length..];
        }

        if (Guid.TryParse(trimmed, out Guid guid) && guid != Guid.Empty)
        {
            studyId = StudyId.FromGuid(guid);
            return true;
        }

        studyId = default;
        return false;
    }
}

/// <summary>
/// Handles <see cref="ReleaseLegalHold"/> (<c>PLAT-FEAT-703</c> Req 8): stages an immutable release event in
/// <c>kernel.legal_holds</c> within the command transaction and clears <c>kernel.studies.legal_hold_active</c> only
/// when no other active hold (including any withdrawal-time hold) targets that study.
/// </summary>
internal sealed class ReleaseLegalHoldHandler(ILegalHoldRegistry registry) : ICommandHandler<ReleaseLegalHold, LegalHoldRecord>
{
    public async Task<CommandResult<LegalHoldRecord>> HandleAsync(
        ReleaseLegalHold command,
        ICommandContext context,
        CancellationToken cancellationToken)
    {
        var history = await registry.ListHistoryAsync(context.TenantId, cancellationToken: cancellationToken).ConfigureAwait(false);
        LegalHoldRecord? existing = null;
        foreach (LegalHoldRecord item in history)
        {
            if (item.HoldId == command.HoldId)
            {
                existing = item;
                break;
            }
        }

        if (existing is null)
        {
            return LegalHoldErrors.HoldNotFound;
        }

        if (existing.Status == LegalHoldStatus.Released)
        {
            return LegalHoldErrors.HoldAlreadyReleased;
        }

        string trimmedReason = command.ReasonForChange.Trim();
        var released = existing with
        {
            Status = LegalHoldStatus.Released,
            ReleasedBy = context.Actor.Id,
            ReleasedAtUtc = context.RecordedAt,
            ReleaseReason = trimmedReason,
        };

        if (released.Scope == LegalHoldScope.Study
            && PlaceLegalHoldHandler.TryParseStudyId(released.ScopeKey, out StudyId studyId))
        {
            bool stillHeld = await registry.HasOtherActiveStudyHoldAsync(
                context.TenantId,
                studyId,
                released.HoldId,
                cancellationToken).ConfigureAwait(false);
            if (!stillHeld
                && await context.Work.FindAsync<Study>(studyId, cancellationToken).ConfigureAwait(false) is { } study
                && !ShouldPreserveWithdrawnStudyHold(study, released, history))
            {
                await context.Work.LockAsync<Study>(studyId, cancellationToken).ConfigureAwait(false);
                study.SetLegalHold(false);
            }
        }

        context.Work.StageLegalHoldWrite(new StageLegalHoldEvent(
            Guid.CreateVersion7(),
            released.HoldId,
            context.TenantId,
            released.Scope,
            released.ScopeKey,
            LegalHoldStatus.Released,
            trimmedReason,
            context.Actor.Id,
            context.RecordedAt));

        return CommandResult<LegalHoldRecord>.Success(released);
    }

    /// <summary>
    /// Defense-in-depth guard: if a study is already <see cref="StudyStatus.Withdrawn"/> with
    /// <see cref="Study.LegalHoldActive"/> set, releasing an unrelated secondary study hold must never clear the
    /// withdrawal hold when withdrawal-hold provenance is missing from <c>kernel.legal_holds</c>. Only an explicit
    /// release of a withdrawal-originated hold (or a study whose withdrawal hold was already explicitly released) may
    /// clear <c>kernel.studies.legal_hold_active</c>.
    /// </summary>
    private static bool ShouldPreserveWithdrawnStudyHold(
        Study study,
        LegalHoldRecord released,
        IReadOnlyList<LegalHoldRecord> history)
    {
        if (study.Status != StudyStatus.Withdrawn || !study.LegalHoldActive)
        {
            return false;
        }

        if (IsWithdrawalOriginatedHold(released, study.Id))
        {
            return false;
        }

        foreach (LegalHoldRecord item in history)
        {
            if (item.HoldId != released.HoldId
                && item.Status == LegalHoldStatus.Released
                && IsWithdrawalOriginatedHold(item, study.Id))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsWithdrawalOriginatedHold(LegalHoldRecord record, StudyId studyId) =>
        record.Scope == LegalHoldScope.Study
        && PlaceLegalHoldHandler.TryParseStudyId(record.ScopeKey, out StudyId recordStudyId)
        && recordStudyId == studyId
        && (record.HoldId == studyId.Value
            || record.Reason.StartsWith("Study withdrawal legal hold:", StringComparison.OrdinalIgnoreCase)
            || record.Reason.StartsWith("Backfilled pre-upgrade study", StringComparison.OrdinalIgnoreCase));
}

internal static class GovernanceCommandRegistration
{
    public static IServiceCollection AddKernelGovernanceHandlers(this IServiceCollection services)
    {
        services.AddTransient<ICommandHandler<PlaceLegalHold, LegalHoldRecord>, PlaceLegalHoldHandler>();
        services.AddTransient<ICommandHandler<ReleaseLegalHold, LegalHoldRecord>, ReleaseLegalHoldHandler>();
        return services;
    }
}
