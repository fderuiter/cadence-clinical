using System;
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
internal sealed class PlaceLegalHoldHandler(ILegalHoldRegistry registry) : ICommandHandler<PlaceLegalHold, LegalHoldRecord>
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
        var record = new LegalHoldRecord(
            holdId,
            context.TenantId,
            command.Scope,
            scopeKey,
            LegalHoldStatus.Active,
            command.ReasonForChange.Trim(),
            context.Actor.Id,
            context.RecordedAt);

        LegalHoldRecord persisted = await registry.RecordPlacedAsync(record, cancellationToken).ConfigureAwait(false);
        return CommandResult<LegalHoldRecord>.Success(persisted);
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
/// Handles <see cref="ReleaseLegalHold"/> (<c>PLAT-FEAT-703</c> Req 8): appends an immutable release event in
/// <c>kernel.legal_holds</c> and clears <c>kernel.studies.legal_hold_active</c> when no other active hold targets
/// that study.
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

        LegalHoldRecord? released = await registry.RecordReleasedAsync(
            context.TenantId,
            command.HoldId,
            context.Actor.Id,
            context.RecordedAt,
            command.ReasonForChange,
            cancellationToken).ConfigureAwait(false);
        if (released is null)
        {
            return LegalHoldErrors.HoldNotFound;
        }

        if (released.Scope == LegalHoldScope.Study
            && PlaceLegalHoldHandler.TryParseStudyId(released.ScopeKey, out StudyId studyId))
        {
            bool stillHeld = await registry.HasOtherActiveStudyHoldAsync(
                context.TenantId,
                studyId,
                released.HoldId,
                cancellationToken).ConfigureAwait(false);
            if (!stillHeld && await context.Work.FindAsync<Study>(studyId, cancellationToken).ConfigureAwait(false) is { } study)
            {
                await context.Work.LockAsync<Study>(studyId, cancellationToken).ConfigureAwait(false);
                study.SetLegalHold(false);
            }
        }

        return CommandResult<LegalHoldRecord>.Success(released);
    }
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
