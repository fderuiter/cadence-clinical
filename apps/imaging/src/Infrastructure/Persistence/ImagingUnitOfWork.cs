using System.Threading;
using System.Threading.Tasks;

using Cadence.Apps.Imaging.Application;
using Cadence.Database;

namespace Cadence.Apps.Imaging.Infrastructure.Persistence;

public sealed class ImagingUnitOfWork(ImagingDbContext dbContext) : IImagingUnitOfWork
{
    public Task<int> PersistAuditedChangesAsync(CancellationToken cancellationToken = default) =>
        dbContext.PersistAuditedChangesAsync(_ => Task.FromResult(0), cancellationToken);
}
