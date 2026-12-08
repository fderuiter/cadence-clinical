using System.Threading;
using System.Threading.Tasks;

using Cadence.Apps.Econsent.Application;
using Cadence.Database;

namespace Cadence.Apps.Econsent.Infrastructure.Persistence;

public sealed class EconsentUnitOfWork(EconsentDbContext dbContext) : IEconsentUnitOfWork
{
    public Task<int> PersistAuditedChangesAsync(CancellationToken cancellationToken = default) =>
        GxPProductWriteTransaction.PersistAuditedChangesAsync(
            dbContext,
            static _ => Task.FromResult(0),
            cancellationToken);
}
