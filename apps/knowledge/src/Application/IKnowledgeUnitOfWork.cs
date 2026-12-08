using System.Threading;
using System.Threading.Tasks;

namespace Cadence.Apps.Knowledge.Application;

public interface IKnowledgeUnitOfWork
{
    Task<int> PersistAuditedChangesAsync(CancellationToken cancellationToken = default);
}
