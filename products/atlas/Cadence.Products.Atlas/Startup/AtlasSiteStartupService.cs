using System;
using System.Collections.Concurrent;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Time;
using Cadence.Products.Atlas.Contracts;

namespace Cadence.Products.Atlas.Startup;

/// <summary>
/// Evaluates and certifies 6-facet clinical site startup greenlight readiness with Merkle-chained audit evidence.
/// </summary>
public sealed class AtlasSiteStartupService(
    IGxPClock clock,
    IGxPMerkleAuditService auditService) : IAtlasSiteStartupService
{
    private readonly IGxPClock _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    private readonly IGxPMerkleAuditService _auditService = auditService ?? throw new ArgumentNullException(nameof(auditService));
    private readonly ConcurrentDictionary<string, SiteGreenlightStatus> _statuses = new(StringComparer.Ordinal);

    public Task<SiteGreenlightStatus> EvaluateGreenlightAsync(
        GxPCallerContext caller,
        SiteGreenlightRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        EnsureValidCallerAndTenant(caller, request.TenantKey);
        if (request.StudyKey.IsEmpty)
        {
            throw new ArgumentException("StudyKey must be non-empty.", nameof(request));
        }

        if (request.SiteKey.IsEmpty)
        {
            throw new ArgumentException("SiteKey must be non-empty.", nameof(request));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(request.CountryCode);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ReasonForChange);

        int completedCount =
            (request.RegulatoryApproved ? 1 : 0)
            + (request.ContractExecuted ? 1 : 0)
            + (request.EssentialDocumentsFiled ? 1 : 0)
            + (request.StaffDelegated ? 1 : 0)
            + (request.TrainingComplete ? 1 : 0)
            + (request.SupplyReady ? 1 : 0);

        bool isGreenlit = completedCount == 6;
        string statusText = isGreenlit ? "Greenlit" : "Pending";
        DateTimeOffset evaluatedAtUtc = _clock.UtcNow;
        Guid recordId = Guid.CreateVersion7();
        string normalizedCountry = request.CountryCode.Trim().ToUpperInvariant();

        string payloadJson = JsonSerializer.Serialize(new
        {
            greenlight_record_id = recordId,
            study_key = request.StudyKey.Value,
            site_key = request.SiteKey.Value,
            country_code = normalizedCountry,
            completed_facet_count = completedCount,
            is_greenlit = isGreenlit,
            status = statusText,
        });

        GxPAuditChainEntry audit = _auditService.Append(new GxPAuditEntryInput(
            request.TenantKey,
            caller.ActorId,
            isGreenlit ? "CERTIFY_GREENLIGHT" : "EVALUATE_GREENLIGHT",
            "AtlasSiteGreenlightRecord",
            $"{request.StudyKey.Value:D}:{request.SiteKey.Value:D}",
            request.ReasonForChange.Trim(),
            payloadJson,
            evaluatedAtUtc));

        var result = new SiteGreenlightStatus(
            recordId,
            request.TenantKey,
            request.StudyKey,
            request.SiteKey,
            normalizedCountry,
            completedCount,
            isGreenlit,
            statusText,
            audit.BlockHash,
            evaluatedAtUtc);

        _statuses[BuildKey(request.TenantKey, request.StudyKey, request.SiteKey)] = result;
        return Task.FromResult(result);
    }

    public Task<SiteGreenlightStatus?> GetGreenlightStatusAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalSiteId siteKey,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (tenantKey.IsEmpty || studyKey.IsEmpty || siteKey.IsEmpty)
        {
            return Task.FromResult<SiteGreenlightStatus?>(null);
        }

        _statuses.TryGetValue(BuildKey(tenantKey, studyKey, siteKey), out SiteGreenlightStatus? status);
        return Task.FromResult(status);
    }

    private static string BuildKey(ClinicalTenantId tenantKey, ClinicalStudyId studyKey, ClinicalSiteId siteKey) =>
        $"{tenantKey.Value:D}|{studyKey.Value:D}|{siteKey.Value:D}";

    private static void EnsureValidCallerAndTenant(GxPCallerContext caller, ClinicalTenantId tenantKey)
    {
        if (string.IsNullOrWhiteSpace(caller.ActorId)
            || string.Equals(caller.ActorId.Trim(), "system", StringComparison.OrdinalIgnoreCase))
        {
            throw new UnauthorizedAccessException("Authenticated non-system actor identity is required.");
        }

        if (tenantKey.IsEmpty || caller.TenantId != tenantKey)
        {
            throw new UnauthorizedAccessException("Caller tenant scope does not match the target site greenlight tenant.");
        }
    }
}
