using Cadence.Core.GxP.Security;

namespace Cadence.Products.Blueprint.UnitTests;

internal sealed class AlwaysWritableClinicalLock : IGxPClinicalWriteLock
{
    public static readonly AlwaysWritableClinicalLock Instance = new();

    public Task<bool> IsWritableAsync(
        string studyCode,
        string? siteCode,
        string? subjectCode,
        CancellationToken cancellationToken) => Task.FromResult(true);
}
