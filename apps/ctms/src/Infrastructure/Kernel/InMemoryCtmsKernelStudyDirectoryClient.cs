using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;

namespace Cadence.Apps.Ctms.Infrastructure.Kernel;

/// <summary>
/// Deterministic in-memory implementation of <see cref="ICtmsKernelStudyDirectoryClient"/> used in isolated CTMS hosts
/// where <c>KERNEL_SERVICE_URL</c> is not configured.
/// </summary>
public sealed class InMemoryCtmsKernelStudyDirectoryClient : ICtmsKernelStudyDirectoryClient
{
    private readonly List<StoredStudySite> _sites = [];
    private readonly object _gate = new();

    public void SeedStudySite(
        string studyCode,
        string siteCode,
        string? siteName = null,
        string countryCode = "US",
        string status = "Selected",
        bool isActive = false,
        TenantId tenantId = default,
        Guid? studySiteUuid = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(studyCode);
        ArgumentException.ThrowIfNullOrWhiteSpace(siteCode);

        string trimmedStudy = studyCode.Trim();
        string trimmedSite = siteCode.Trim();
        string normalizedCountry = string.IsNullOrWhiteSpace(countryCode) ? "US" : countryCode.Trim().ToUpperInvariant();
        string effectiveName = string.IsNullOrWhiteSpace(siteName) ? $"Site {trimmedSite}" : siteName.Trim();

        lock (_gate)
        {
            _sites.RemoveAll(s =>
                s.ScopeTenant == tenantId
                && string.Equals(s.Record.StudyCode, trimmedStudy, StringComparison.Ordinal)
                && string.Equals(s.Record.SiteCode, trimmedSite, StringComparison.Ordinal));

            _sites.Add(new StoredStudySite(
                tenantId,
                new CtmsKernelStudySiteRecord(
                    StudySiteUuid: studySiteUuid ?? Guid.NewGuid(),
                    StudyCode: trimmedStudy,
                    SiteCode: trimmedSite,
                    SiteName: effectiveName,
                    CountryCode: normalizedCountry,
                    Status: string.IsNullOrWhiteSpace(status) ? "Selected" : status.Trim(),
                    IsActive: isActive)));
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            _sites.Clear();
        }
    }

    public Task<IReadOnlyList<CtmsKernelStudySiteRecord>> ListStudySitesAsync(
        TenantId tenantId,
        string? tenantCode,
        string studyCode,
        string actorSubject,
        IReadOnlyList<string> actorRoles,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(studyCode))
        {
            return Task.FromResult<IReadOnlyList<CtmsKernelStudySiteRecord>>([]);
        }

        string trimmedStudy = studyCode.Trim();
        lock (_gate)
        {
            var matches = _sites
                .Where(s =>
                    (s.ScopeTenant.IsEmpty || s.ScopeTenant == tenantId)
                    && string.Equals(s.Record.StudyCode, trimmedStudy, StringComparison.Ordinal))
                .Select(s => s.Record)
                .OrderBy(r => r.SiteCode, StringComparer.Ordinal)
                .ToList();

            return Task.FromResult<IReadOnlyList<CtmsKernelStudySiteRecord>>(matches);
        }
    }

    private sealed record StoredStudySite(TenantId ScopeTenant, CtmsKernelStudySiteRecord Record);
}
