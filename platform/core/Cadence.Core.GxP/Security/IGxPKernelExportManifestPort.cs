using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;

namespace Cadence.Core.GxP.Security;

/// <summary>
/// Typed cross-module port through which product modules (such as Cadence Assure inspection binders)
/// retrieve canonical, blinded study casebook SHA-256 digests from Cadence Core without violating <c>K-XS-2</c>.
/// </summary>
public interface IGxPKernelExportManifestPort
{
    /// <summary>
    /// Returns deterministically ordered casebook SHA-256 digest references for a study at an optional bitemporal cut.
    /// Never exposes unblinded treatment arm values.
    /// </summary>
    Task<IReadOnlyList<string>> GetStudyCasebookDigestsAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        DateTimeOffset? cutAtUtc = null,
        CancellationToken cancellationToken = default);
}

internal sealed class UnavailableKernelExportManifestPort : IGxPKernelExportManifestPort
{
    public Task<IReadOnlyList<string>> GetStudyCasebookDigestsAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        DateTimeOffset? cutAtUtc = null,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<string>>([]);
}
