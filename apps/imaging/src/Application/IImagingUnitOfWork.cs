using System.Threading;
using System.Threading.Tasks;

namespace Cadence.Apps.Imaging.Application;

public interface IImagingUnitOfWork
{
    Task<int> PersistAuditedChangesAsync(CancellationToken cancellationToken = default);
}
