using System.Threading;
using System.Threading.Tasks;

namespace Cadence.Apps.Interop.Application;

public interface IInteropUnitOfWork
{
    Task<int> PersistAuditedChangesAsync(CancellationToken cancellationToken = default);
}
