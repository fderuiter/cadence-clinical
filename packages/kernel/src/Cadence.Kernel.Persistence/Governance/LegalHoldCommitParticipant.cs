using System;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Application.Governance;
using Cadence.Kernel.Persistence.Commands;
using Cadence.Kernel.Time;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Kernel.Persistence.Governance;

/// <summary>
/// Applies staged <see cref="ILegalHoldWrite"/> inserts into <c>kernel.legal_holds</c> inside
/// <see cref="KernelCommandTransaction"/> after <c>KernelDbContext.SaveChangesAsync</c> and before
/// <see cref="CommitStage.VaultWritten"/>.
/// </summary>
internal sealed class LegalHoldCommitParticipant : IKernelTransactionCommitParticipant
{
    public int Order => 20;

    public async Task AfterSaveBeforeVaultFenceAsync(
        KernelTransactionCommitContext context,
        CancellationToken cancellationToken)
    {
        foreach (var holdWrite in context.LegalHoldWrites)
        {
            if (holdWrite is StageLegalHoldEvent ev)
            {
                DateTimeOffset storedAt = KernelTimestamps.ToStoredPrecision(ev.RecordedAtUtc);
                string scopeText = ev.Scope.ToString();
                string scopeKey = ev.ScopeKey.Trim();
                string statusText = ev.Status.ToString();
                string reason = ev.Reason.Trim();
                string actorId = ev.ActorId.Trim();
                await context.Db.Database.ExecuteSqlAsync(
                    $"""
                    INSERT INTO kernel.legal_holds (
                        event_id, hold_id, tenant_id, scope, scope_key, status, reason, actor_id, recorded_at_utc)
                    VALUES (
                        {ev.EventId}, {ev.HoldId}, {ev.TenantId.Value}, {scopeText}, {scopeKey},
                        {statusText}, {reason}, {actorId}, {storedAt})
                    """,
                    cancellationToken).ConfigureAwait(false);
            }
        }
    }
}
