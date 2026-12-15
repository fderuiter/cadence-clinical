using System;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Security;
using Cadence.Database.Tenancy;
using Cadence.Kernel;
using Cadence.Kernel.Evidence;

namespace Cadence.Platform.Host;

/// <summary>
/// In-process <see cref="IGxPClinicalWriteLock"/> backed by co-located Clinical Kernel <see cref="ILockRecords"/>
/// so <c>Cadence.Platform.Host</c> enforces live <c>Frozen</c> and <c>Locked</c> assertions without requiring
/// a separate <c>KERNEL_SERVICE_URL</c> hop. Fails closed whenever tenant scope or lock state cannot be verified.
/// </summary>
internal sealed class LocalKernelClinicalWriteLock(
    ILockRecords locks,
    ICurrentTenantAccessor tenantAccessor) : IGxPClinicalWriteLock
{
    public async Task<bool> IsWritableAsync(
        string studyCode,
        string? siteCode,
        string? subjectCode,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(studyCode))
        {
            return false;
        }

        Guid? tenantGuid = await tenantAccessor.GetCurrentTenantIdAsync(cancellationToken).ConfigureAwait(false);
        if (tenantGuid is not { } tenantId || tenantId == Guid.Empty)
        {
            return false;
        }

        try
        {
            ScopeWriteLockCheck check = await locks
                .CheckScopeWriteLockAsync(
                    new TenantId(tenantId),
                    studyCode.Trim(),
                    string.IsNullOrWhiteSpace(siteCode) ? null : siteCode.Trim(),
                    string.IsNullOrWhiteSpace(subjectCode) ? null : subjectCode.Trim(),
                    enrollmentId: null,
                    cancellationToken)
                .ConfigureAwait(false);
            return check.StudyExists && !check.Locked;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
