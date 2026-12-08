using System.Threading;
using System.Threading.Tasks;

using Cadence.Apps.Etmf.Application;
using Cadence.Database;

namespace Cadence.Apps.Etmf.Infrastructure.Persistence;

public sealed class EtmfUnitOfWork(EtmfDbContext dbContext) : IEtmfUnitOfWork
{
    public Task<int> PersistAuditedChangesAsync(CancellationToken cancellationToken = default) =>
        dbContext.PersistAuditedChangesAsync(_ => Task.FromResult(0), cancellationToken);
}
