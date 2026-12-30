using System;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Products.Assure.Contracts;

namespace Cadence.Products.Assure.Quality;

/// <summary>
/// Scoped service assembling, persisting, retrieving, streaming, and tamper-verifying
/// archival PDF/A-2b regulatory inspection evidence binders backed by RFC 6962 Merkle proofs
/// and 21 CFR Part 11 electronic signatures.
/// </summary>
public interface IAssureInspectionBinderService
{
    Task<InspectionEvidenceBinder> AssembleInspectionBinderAsync(
        GxPCallerContext caller,
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        string signerDisplayName,
        string reasonForChange,
        CancellationToken cancellationToken = default);

    Task<InspectionBinderSummary> AssemblePersistedBinderAsync(
        GxPCallerContext caller,
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        string? studyCode,
        string signerDisplayName,
        string reasonForChange,
        string? signatureTokenId = null,
        CancellationToken cancellationToken = default,
        DateTimeOffset? pinnedCutAtUtc = null);

    Task<InspectionBinderListPage> ListInspectionBindersAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        int page = 1,
        int pageSize = 25,
        CancellationToken cancellationToken = default);

    Task<InspectionBinderDetail?> GetInspectionBinderAsync(
        ClinicalTenantId tenantKey,
        Guid binderId,
        CancellationToken cancellationToken = default);

    Task<InspectionBinderMerkleProofPage?> GetInspectionBinderProofsAsync(
        ClinicalTenantId tenantKey,
        Guid binderId,
        int page = 1,
        int pageSize = 50,
        CancellationToken cancellationToken = default);

    Task<InspectionBinderDownload?> DownloadInspectionBinderAsync(
        ClinicalTenantId tenantKey,
        Guid binderId,
        CancellationToken cancellationToken = default);

    Task<InspectionBinderVerificationResult?> VerifyInspectionBinderAsync(
        ClinicalTenantId tenantKey,
        Guid binderId,
        CancellationToken cancellationToken = default);
}
