using System.Threading;
using System.Threading.Tasks;

using Cadence.Apps.Interop.Application;
using Cadence.Database;

namespace Cadence.Apps.Interop.Infrastructure.Persistence;

public sealed class InteropUnitOfWork(InteropDbContext dbContext) : IInteropUnitOfWork
{
    public Task<int> PersistAuditedChangesAsync(CancellationToken cancellationToken = default) =>
        dbContext.PersistAuditedChangesAsync(_ => Task.FromResult(0), cancellationToken);
}
