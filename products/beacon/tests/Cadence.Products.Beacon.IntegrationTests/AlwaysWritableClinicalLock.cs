using Cadence.Core.GxP.Security;

namespace Cadence.Products.Beacon.IntegrationTests;

internal sealed class AlwaysWritableClinicalLock : IGxPClinicalWriteLock
{
    public static readonly AlwaysWritableClinicalLock Instance = new();

    public Task<bool> IsWritableAsync(
        string studyCode,
        string? siteCode,
        string? subjectCode,
        CancellationToken cancellationToken) => Task.FromResult(true);
}
