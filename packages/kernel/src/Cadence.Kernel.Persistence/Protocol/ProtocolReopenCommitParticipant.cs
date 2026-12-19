using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.Domain;
using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Persistence.Commands;
using Cadence.Kernel.Protocol;
using Cadence.Kernel.References;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Kernel.Persistence.Protocol;

/// <summary>
/// Steps an <see cref="ProtocolVersionStatus.InReview"/> protocol version back to
/// <see cref="ProtocolVersionStatus.Draft"/> before EF Core saves a study-locked <see cref="ImportProtocolDraft"/>
/// so the PostgreSQL immutability trigger accepts the draft update.
/// </summary>
internal sealed class ProtocolReopenCommitParticipant : IKernelTransactionCommitParticipant
{
    public int Order => 10;

    public async Task<CommitOutcome?> BeforeSaveAsync(
        KernelTransactionCommitContext context,
        CancellationToken cancellationToken)
    {
        if (context.Execution.Command is not ImportProtocolDraft importDraft
            || !context.ScopeLocked
            || context.LockedScope is not { Kind: NodeKinds.Study } scope
            || scope.Id != importDraft.StudyId.Value)
        {
            return null;
        }

        var db = context.Db;
        foreach (var reopened in db.ChangeTracker.Entries<ProtocolVersion>()
            .Where(e => e.State == EntityState.Modified
                && (ProtocolVersionStatus)e.Property(nameof(ProtocolVersion.Status)).OriginalValue! == ProtocolVersionStatus.InReview
                && e.Entity.Status == ProtocolVersionStatus.Draft))
        {
            var schema = SqlIdentifier.Quote(db.Model.FindEntityType(typeof(ProtocolVersion))?.GetSchema() ?? "kernel");
            var reopenSql = string.Concat(
                "UPDATE ",
                schema,
                ".protocol_versions SET status = 'Draft', content_hash = NULL WHERE tenant_id = {0} AND id = {1} AND version_index = {2} AND status = 'InReview'");
            var originalVersionIndex = (long)reopened.Property(nameof(AggregateRootBase.VersionIndex)).OriginalValue!;
            var stepped = await db.Database.ExecuteSqlRawAsync(
                reopenSql,
                [importDraft.TenantId.Value, reopened.Entity.Id.Value, originalVersionIndex],
                cancellationToken).ConfigureAwait(false);
            if (stepped != 1)
            {
                return CommitOutcome.ConcurrencyConflict;
            }
        }

        return null;
    }
}
