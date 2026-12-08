using System.Threading;
using System.Threading.Tasks;

using Cadence.Apps.Knowledge.Application;
using Cadence.Database;

namespace Cadence.Apps.Knowledge.Infrastructure.Persistence;

public sealed class KnowledgeUnitOfWork(KnowledgeDbContext dbContext) : IKnowledgeUnitOfWork
{
    public Task<int> PersistAuditedChangesAsync(CancellationToken cancellationToken = default) =>
        dbContext.PersistAuditedChangesAsync(_ => Task.FromResult(0), cancellationToken);
}
