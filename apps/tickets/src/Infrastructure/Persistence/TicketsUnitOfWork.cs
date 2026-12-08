using System.Threading;
using System.Threading.Tasks;

using Cadence.Apps.Tickets.Application;
using Cadence.Database;

namespace Cadence.Apps.Tickets.Infrastructure.Persistence;

public sealed class TicketsUnitOfWork(TicketsDbContext dbContext) : ITicketsUnitOfWork
{
    public Task<int> PersistAuditedChangesAsync(CancellationToken cancellationToken = default) =>
        dbContext.PersistAuditedChangesAsync(_ => Task.FromResult(0), cancellationToken);
}
