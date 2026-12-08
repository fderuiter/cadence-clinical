using System.Threading;
using System.Threading.Tasks;

namespace Cadence.Apps.Econsent.Application;

public interface IEconsentUnitOfWork
{
    Task<int> PersistAuditedChangesAsync(CancellationToken cancellationToken = default);
}
