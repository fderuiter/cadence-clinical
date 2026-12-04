using System.Threading;
using System.Threading.Tasks;

namespace Cadence.Core.GxP.Security;

/// <summary>Checks whether the Clinical Kernel permits writes to the requested clinical scope.</summary>
public interface IGxPClinicalWriteLock
{
    /// <summary>Returns true only when the authenticated caller can verify the scope is writable.</summary>
    Task<bool> IsWritableAsync(
        string studyCode,
        string? siteCode,
        string? subjectCode,
        CancellationToken cancellationToken);
}

internal sealed class UnavailableClinicalWriteLock : IGxPClinicalWriteLock
{
    public Task<bool> IsWritableAsync(
        string studyCode,
        string? siteCode,
        string? subjectCode,
        CancellationToken cancellationToken) => Task.FromResult(false);
}
