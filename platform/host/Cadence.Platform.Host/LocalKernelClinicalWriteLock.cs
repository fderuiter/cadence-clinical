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
    public Task<bool> IsWritableAsync(
        string studyCode,
        string? siteCode,
        string? subjectCode,
        CancellationToken cancellationToken) =>
        IsWritableAsync(studyCode, siteCode, subjectCode, enrollmentId: null, cancellationToken);

    public Task<bool> IsWritableAsync(
        string studyCode,
        string? siteCode,
        string? subjectCode,
        Guid? enrollmentId,
        CancellationToken cancellationToken) =>
        CheckAsync(studyCode, siteCode, subjectCode, enrollmentId, requireStudyExists: true, cancellationToken);

    public Task<bool> IsWritableOrUnregisteredAsync(
        string studyCode,
        CancellationToken cancellationToken) =>
        CheckAsync(studyCode, siteCode: null, subjectCode: null, enrollmentId: null, requireStudyExists: false, cancellationToken);

    private async Task<bool> CheckAsync(
        string studyCode,
        string? siteCode,
        string? subjectCode,
        Guid? enrollmentId,
        bool requireStudyExists,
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
            Guid? normalizedEnrollmentId = enrollmentId is { } eid && eid != Guid.Empty ? eid : null;
            ScopeWriteLockCheck check = await locks
                .CheckScopeWriteLockAsync(
                    new TenantId(tenantId),
                    studyCode.Trim(),
                    string.IsNullOrWhiteSpace(siteCode) ? null : siteCode.Trim(),
                    string.IsNullOrWhiteSpace(subjectCode) ? null : subjectCode.Trim(),
                    enrollmentId: normalizedEnrollmentId,
                    cancellationToken)
                .ConfigureAwait(false);
            return (!requireStudyExists || check.StudyExists) && !check.Locked;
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
