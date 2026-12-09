using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Time;
using Cadence.Products.Allocate.Contracts;
using Cadence.Products.Allocate.Persistence;
using Cadence.Products.Allocate.Security;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Products.Allocate.SupplyCustody;

/// <summary>
/// RTSM investigational product kit inventory, barcode validation, and signed batch reconciliation service.
/// </summary>
internal sealed class AllocateIpKitService(
    AllocateDbContext db,
    IGxPScopeGuard scope,
    IGxPClock clock,
    IGxPClinicalWriteLock writeLock,
    IAllocationProtector protector) : IAllocateIpKitService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    internal static string BuildKitArmPurpose(
        ClinicalTenantId tenantId,
        string studyCode,
        string siteCode,
        string kitNumber) =>
        $"allocate:kit_arm:v1:{tenantId.Value:D}:{studyCode}:{siteCode}:{kitNumber}";

    internal static string? ProtectKitArm(
        IAllocationProtector allocationProtector,
        ClinicalTenantId tenantId,
        string studyCode,
        string siteCode,
        string kitNumber,
        string? treatmentArm) =>
        string.IsNullOrWhiteSpace(treatmentArm)
            ? null
            : allocationProtector.Protect(
                treatmentArm.Trim(),
                BuildKitArmPurpose(tenantId, studyCode, siteCode, kitNumber));

    internal static string RevealKitArm(
        IAllocationProtector allocationProtector,
        ClinicalTenantId tenantId,
        string studyCode,
        string siteCode,
        string kitNumber,
        string storedTreatmentArm) =>
        allocationProtector.Reveal(
            storedTreatmentArm,
            BuildKitArmPurpose(tenantId, studyCode, siteCode, kitNumber));

    public async Task<IpKitScanValidateResponse> ValidateScannedBarcodeAsync(
        GxPCallerContext caller,
        IpKitScanValidateRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(request);
        EnsureSiteAccess(caller, request.StudyCode, request.SiteCode);

        AllocateIpKitItem? kit = await db.IpKitInventoryItems
            .AsNoTracking()
            .FirstOrDefaultAsync(
                k => k.TenantId == caller.TenantId
                    && k.StudyCode == request.StudyCode
                    && k.SiteCode == request.SiteCode
                    && k.KitNumber == request.KitNumber,
                ct)
            .ConfigureAwait(false);

        if (kit is null)
        {
            return new IpKitScanValidateResponse(
                request.KitNumber,
                string.Empty,
                request.ScannedLotNumber,
                false,
                false,
                "NOT_FOUND",
                $"Kit '{request.KitNumber}' is not registered at site '{request.SiteCode}'.");
        }

        DateTimeOffset now = clock.UtcNow;
        bool isLotMatch = string.IsNullOrWhiteSpace(request.ScannedLotNumber)
            || string.Equals(kit.LotNumber, request.ScannedLotNumber.Trim(), StringComparison.OrdinalIgnoreCase);
        bool isExpired = kit.ExpirationDate <= now;
        bool isAvailable = string.Equals(kit.Status, "AVAILABLE", StringComparison.OrdinalIgnoreCase);

        if (!isLotMatch)
        {
            return new IpKitScanValidateResponse(
                kit.KitNumber,
                kit.LotNumber,
                request.ScannedLotNumber,
                false,
                false,
                "LOT_MISMATCH",
                $"Lot mismatch for kit '{kit.KitNumber}': expected '{kit.LotNumber}', scanned '{request.ScannedLotNumber}'.");
        }

        if (isExpired)
        {
            return new IpKitScanValidateResponse(
                kit.KitNumber,
                kit.LotNumber,
                request.ScannedLotNumber,
                true,
                false,
                "EXPIRED",
                $"Kit '{kit.KitNumber}' expired on {kit.ExpirationDate:yyyy-MM-dd}.");
        }

        if (!isAvailable)
        {
            return new IpKitScanValidateResponse(
                kit.KitNumber,
                kit.LotNumber,
                request.ScannedLotNumber,
                true,
                false,
                kit.Status,
                $"Kit '{kit.KitNumber}' is not available (status: {kit.Status}).");
        }

        return new IpKitScanValidateResponse(
            kit.KitNumber,
            kit.LotNumber,
            request.ScannedLotNumber,
            true,
            true,
            kit.Status,
            "Kit scan validated and ready for clinical use.");
    }

    public async Task<IpKitReconciliationBatchResponse> ProcessBatchReconciliationAsync(
        GxPCallerContext caller,
        IpKitBatchReconciliationRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(request);
        EnsureSiteAccess(caller, request.StudyCode, request.SiteCode);

        if (request.Items is null || request.Items.Count == 0)
        {
            throw new ArgumentException("At least one kit reconciliation item is required.", nameof(request));
        }

        if (!await writeLock.IsWritableAsync(request.StudyCode, request.SiteCode, null, ct).ConfigureAwait(false))
        {
            throw new InvalidOperationException($"Site '{request.SiteCode}' in study '{request.StudyCode}' is locked for reconciliation writes.");
        }

        DateTimeOffset nowOffset = clock.UtcNow;
        DateTime nowUtc = nowOffset.UtcDateTime;
        string actor = string.IsNullOrWhiteSpace(request.ProcessedBy) ? caller.ActorId : request.ProcessedBy.Trim();
        string reason = string.IsNullOrWhiteSpace(request.ReasonForChange) ? "Batch IP kit reconciliation" : request.ReasonForChange.Trim();

        Guid batchId = Guid.CreateVersion7();
        string batchNumber = $"IPB-{nowUtc:yyyyMMdd}-{batchId.ToString("N")[..8].ToUpperInvariant()}";
        string certificateId = $"IPC-{nowUtc:yyyyMMdd}-{Guid.CreateVersion7().ToString("N")[..8].ToUpperInvariant()}";

        var itemResponses = new List<IpKitItemResponse>(request.Items.Count);
        int quarantinedCount = 0;

        await db.ExecuteGxPProductWriteAsync<bool>(async txCt =>
        {
            List<string> requestedKits = request.Items.Select(i => i.KitNumber.Trim()).Distinct(StringComparer.Ordinal).ToList();
            Dictionary<string, AllocateIpKitItem> inventoryByKit = await db.IpKitInventoryItems
                .Where(k => k.TenantId == caller.TenantId
                    && k.StudyCode == request.StudyCode
                    && k.SiteCode == request.SiteCode
                    && requestedKits.Contains(k.KitNumber))
                .ToDictionaryAsync(k => k.KitNumber, StringComparer.Ordinal, txCt)
                .ConfigureAwait(false);

            foreach (IpKitItemReconcileRequest item in request.Items)
            {
                string kitNum = item.KitNumber.Trim();
                bool lotMismatch = !string.Equals(item.LotNumber.Trim(), item.ExpectedLotNumber.Trim(), StringComparison.OrdinalIgnoreCase);
                bool isQuarantined = lotMismatch
                    || string.Equals(item.Disposition, "QUARANTINED", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(item.Disposition, "DAMAGED", StringComparison.OrdinalIgnoreCase);

                string effectiveDisposition = isQuarantined ? "QUARANTINED" : item.Disposition.Trim().ToUpperInvariant();
                if (isQuarantined)
                {
                    quarantinedCount++;
                }

                if (inventoryByKit.TryGetValue(kitNum, out AllocateIpKitItem? kit))
                {
                    kit.Status = effectiveDisposition;
                    kit.ResidualVolumeMl = item.ResidualVolumeMl;
                    kit.ResidualVolumePercentage = item.ResidualVolumePercentage;
                    kit.DispositionReason = item.DispositionReason;
                    kit.LastReconciledBatchId = batchNumber;
                    kit.LastReconciledAt = nowOffset;
                    kit.LastReconciledBy = actor;
                    kit.ReasonForChange = reason;
                }

                itemResponses.Add(new IpKitItemResponse(
                    kitNum,
                    item.LotNumber.Trim(),
                    item.ExpectedLotNumber.Trim(),
                    item.ResidualVolumeMl,
                    item.ResidualVolumePercentage,
                    effectiveDisposition,
                    item.DispositionReason,
                    isQuarantined));
            }

            List<string> kitNumbers = itemResponses.Select(i => i.KitNumber).ToList();
            string signature = ComputeCertificateSignature(certificateId, batchNumber, request.StudyCode, request.SiteCode, actor, nowOffset, kitNumbers);

            db.IpKitReconciliationBatches.Add(new AllocateIpKitBatch
            {
                Id = batchId,
                TenantId = caller.TenantId,
                BatchNumber = batchNumber,
                StudyCode = request.StudyCode,
                SiteCode = request.SiteCode,
                ProcessedBy = actor,
                ProcessedAt = nowOffset,
                TotalKits = itemResponses.Count,
                QuarantinedKits = quarantinedCount,
                CertificateId = certificateId,
                Notes = request.Notes,
                ItemsJson = JsonSerializer.Serialize(itemResponses, JsonOptions),
                CreatedAt = nowUtc,
                CreatedBy = caller.ActorId,
                ReasonForChange = reason,
                VersionIndex = 1
            });

            db.IpKitReconciliationCertificates.Add(new AllocateIpKitCertificate
            {
                Id = Guid.CreateVersion7(),
                TenantId = caller.TenantId,
                CertificateId = certificateId,
                BatchId = batchId.ToString(),
                BatchNumber = batchNumber,
                StudyCode = request.StudyCode,
                SiteCode = request.SiteCode,
                IssuedBy = actor,
                IssuedAt = nowOffset,
                KitNumbersJson = JsonSerializer.Serialize(kitNumbers, JsonOptions),
                SummaryJson = JsonSerializer.Serialize(new { total_kits = itemResponses.Count, quarantined_kits = quarantinedCount }, JsonOptions),
                DigitalSignature = signature,
                CreatedAt = nowUtc,
                CreatedBy = caller.ActorId,
                ReasonForChange = reason,
                VersionIndex = 1
            });
            return true;
        }, ct).ConfigureAwait(false);

        List<string> finalKits = itemResponses.Select(i => i.KitNumber).ToList();
        string sig = ComputeCertificateSignature(certificateId, batchNumber, request.StudyCode, request.SiteCode, actor, nowOffset, finalKits);
        var certResponse = new IpKitCertificateResponse(
            certificateId,
            batchId.ToString(),
            batchNumber,
            request.StudyCode,
            request.SiteCode,
            actor,
            nowOffset,
            finalKits,
            sig);

        return new IpKitReconciliationBatchResponse(
            batchId.ToString(),
            batchNumber,
            request.StudyCode,
            request.SiteCode,
            actor,
            nowOffset,
            itemResponses.Count,
            quarantinedCount,
            certificateId,
            itemResponses,
            certResponse);
    }

    public async Task<IpKitCertificateResponse?> GetCertificateAsync(
        GxPCallerContext caller,
        string certificateId,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        if (caller.TenantId.IsEmpty || string.IsNullOrWhiteSpace(certificateId))
        {
            return null;
        }

        AllocateIpKitCertificate? cert = await db.IpKitReconciliationCertificates
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.TenantId == caller.TenantId && c.CertificateId == certificateId, ct)
            .ConfigureAwait(false);

        if (cert is null || !scope.CanAccessStudy(caller, cert.StudyCode) || !scope.CanAccessSite(caller, cert.SiteCode))
        {
            return null;
        }

        List<string> kits = JsonSerializer.Deserialize<List<string>>(cert.KitNumbersJson, JsonOptions) ?? [];
        return new IpKitCertificateResponse(
            cert.CertificateId,
            cert.BatchId,
            cert.BatchNumber,
            cert.StudyCode,
            cert.SiteCode,
            cert.IssuedBy,
            cert.IssuedAt,
            kits,
            cert.DigitalSignature);
    }

    public async Task<IReadOnlyList<IpKitInventoryResponse>> GetSiteInventoryAsync(
        GxPCallerContext caller,
        string studyCode,
        string siteCode,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        EnsureSiteAccess(caller, studyCode, siteCode);

        List<AllocateIpKitItem> rows = await db.IpKitInventoryItems
            .AsNoTracking()
            .Where(k => k.TenantId == caller.TenantId && k.StudyCode == studyCode && k.SiteCode == siteCode)
            .OrderBy(k => k.KitNumber)
            .ToListAsync(ct)
            .ConfigureAwait(false);

        return rows.Select(MapInventory).ToList();
    }

    public async Task<IReadOnlyList<IpKitInventoryResponse>> SeedSiteInventoryAsync(
        GxPCallerContext caller,
        string studyCode,
        string siteCode,
        IReadOnlyList<IpKitSeedItem> kits,
        string reasonForChange,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(kits);
        EnsureSiteAccess(caller, studyCode, siteCode);

        if (!await writeLock.IsWritableAsync(studyCode, siteCode, null, ct).ConfigureAwait(false))
        {
            throw new InvalidOperationException($"Site '{siteCode}' in study '{studyCode}' is locked.");
        }

        DateTime nowUtc = clock.UtcNow.UtcDateTime;
        string reason = string.IsNullOrWhiteSpace(reasonForChange) ? "Seed IP kit inventory" : reasonForChange.Trim();
        var created = new List<AllocateIpKitItem>(kits.Count);

        await db.ExecuteGxPProductWriteAsync<bool>(async txCt =>
        {
            foreach (IpKitSeedItem item in kits)
            {
                string kitNum = item.KitNumber.Trim();
                AllocateIpKitItem? existing = await db.IpKitInventoryItems
                    .FirstOrDefaultAsync(
                        k => k.TenantId == caller.TenantId && k.StudyCode == studyCode && k.SiteCode == siteCode && k.KitNumber == kitNum,
                        txCt)
                    .ConfigureAwait(false);

                string? encryptedArm = string.IsNullOrWhiteSpace(item.TreatmentArm)
                    ? null
                    : protector.Protect(
                        item.TreatmentArm.Trim(),
                        BuildKitArmPurpose(caller.TenantId, studyCode, siteCode, kitNum));

                if (existing is not null)
                {
                    existing.LotNumber = item.LotNumber.Trim();
                    existing.ExpirationDate = item.ExpirationDate;
                    existing.Status = string.IsNullOrWhiteSpace(item.Status) ? existing.Status : item.Status.Trim().ToUpperInvariant();
                    existing.ResidualVolumeMl = item.ResidualVolumeMl;
                    existing.ResidualVolumePercentage = item.ResidualVolumePercentage;
                    existing.TreatmentArm = encryptedArm;
                    existing.ReasonForChange = reason;
                    created.Add(existing);
                }
                else
                {
                    var entity = new AllocateIpKitItem
                    {
                        Id = Guid.CreateVersion7(),
                        TenantId = caller.TenantId,
                        KitNumber = kitNum,
                        StudyCode = studyCode,
                        SiteCode = siteCode,
                        LotNumber = item.LotNumber.Trim(),
                        ExpirationDate = item.ExpirationDate,
                        Status = string.IsNullOrWhiteSpace(item.Status) ? "AVAILABLE" : item.Status.Trim().ToUpperInvariant(),
                        ResidualVolumeMl = item.ResidualVolumeMl,
                        ResidualVolumePercentage = item.ResidualVolumePercentage,
                        TreatmentArm = encryptedArm,
                        CreatedAt = nowUtc,
                        CreatedBy = caller.ActorId,
                        ReasonForChange = reason,
                        VersionIndex = 1
                    };
                    db.IpKitInventoryItems.Add(entity);
                    created.Add(entity);
                }
            }
            return true;
        }, ct).ConfigureAwait(false);

        return created.Select(MapInventory).ToList();
    }

    public async Task<IReadOnlyList<string>> GetExistingKitSitesAsync(
        GxPCallerContext caller,
        string studyCode,
        IEnumerable<string> kitNumbers,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        if (caller.TenantId.IsEmpty)
        {
            return [];
        }

        List<string> numbers = kitNumbers.Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n.Trim()).Distinct(StringComparer.Ordinal).ToList();
        if (numbers.Count == 0)
        {
            return [];
        }

        return await db.IpKitInventoryItems
            .AsNoTracking()
            .Where(k => k.TenantId == caller.TenantId && k.StudyCode == studyCode && numbers.Contains(k.KitNumber))
            .Select(k => k.SiteCode)
            .Distinct()
            .ToListAsync(ct)
            .ConfigureAwait(false);
    }

    private void EnsureSiteAccess(GxPCallerContext caller, string studyCode, string siteCode)
    {
        if (caller.TenantId.IsEmpty || string.IsNullOrWhiteSpace(caller.ActorId)
            || !scope.CanAccessStudy(caller, studyCode)
            || !scope.CanAccessSite(caller, siteCode))
        {
            throw new UnauthorizedAccessException("Caller is outside study or site scope.");
        }
    }

    private static IpKitInventoryResponse MapInventory(AllocateIpKitItem k) => new(
        k.KitNumber,
        k.StudyCode,
        k.SiteCode,
        k.LotNumber,
        k.ExpirationDate,
        k.Status,
        k.ResidualVolumeMl,
        k.ResidualVolumePercentage);

    private static string ComputeCertificateSignature(
        string certificateId,
        string batchNumber,
        string studyCode,
        string siteCode,
        string issuedBy,
        DateTimeOffset issuedAt,
        IReadOnlyList<string> kits)
    {
        string canonical = $"{certificateId}|{batchNumber}|{studyCode}|{siteCode}|{issuedBy}|{issuedAt:O}|{string.Join(',', kits)}";
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
    }
}
