using System.Threading;
using System.Threading.Tasks;

using Cadence.Apps.Payments.Application;
using Cadence.Database;

namespace Cadence.Apps.Payments.Infrastructure.Persistence;

/// <summary>
/// EF Core implementation of <see cref="IPaymentsUnitOfWork"/> backed by <see cref="PaymentsDbContext"/>.
/// </summary>
public sealed class PaymentsUnitOfWork(PaymentsDbContext dbContext) : IPaymentsUnitOfWork
{
    public Task<int> PersistAuditedChangesAsync(CancellationToken ct = default) =>
        dbContext.PersistAuditedChangesAsync(_ => Task.FromResult(0), ct);
}
