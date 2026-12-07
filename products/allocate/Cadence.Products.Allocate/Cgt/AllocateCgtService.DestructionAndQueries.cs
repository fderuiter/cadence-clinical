using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.Domain.Supply;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;
using Cadence.Products.Allocate.Contracts;
using Cadence.Products.Allocate.Persistence;
using Cadence.Products.Allocate.Security;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Products.Allocate.Cgt;

internal sealed partial class AllocateCgtService
{
    public async Task<CgtVialReturnReconciliationResponse> LogVialReturnAsync(
        GxPCallerContext caller,
        CgtVialReturnReconciliationRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(request);
        EnsureAccess(caller, request.StudyCode, request.SiteCode, request.SubjectCode);

        if (!await writeLock.IsWritableAsync(request.StudyCode, request.SiteCode, request.SubjectCode, ct).ConfigureAwait(false))
        {
            throw new InvalidOperationException($"Participant '{request.SubjectCode}' is write-locked.");
        }

        int total = Math.Max(request.ReturnedQuantity, request.IntactVials + request.UsedVials);
        double adherence = total <= 0 ? 100.0 : Math.Round((double)request.UsedVials / total * 100.0, 2);
        string disposition = request.IntactVials > 0 ? "RETURNED_MIXED" : "RETURNED_USED";
        DateTimeOffset nowOffset = clock.UtcNow;
        DateTime nowUtc = nowOffset.UtcDateTime;
        string actor = string.IsNullOrWhiteSpace(request.LoggedBy) ? caller.ActorId : request.LoggedBy.Trim();

        var record = new AllocateCgtVialReconciliation
        {
            Id = Guid.CreateVersion7(),
            TenantId = caller.TenantId,
            StudyCode = request.StudyCode,
            SiteCode = request.SiteCode,
            SubjectCode = request.SubjectCode,
            KitNumber = request.KitNumber,
            VialIdentifier = request.VialIdentifier,
            ReturnedQuantity = request.ReturnedQuantity,
            IntactVials = request.IntactVials,
            UsedVials = request.UsedVials,
            ResidualVolumeMl = request.ResidualVolumeMl,
            AdherencePercentage = adherence,
            Disposition = disposition,
            LoggedBy = actor,
            LoggedAt = nowOffset,
            Notes = request.Notes,
            CreatedAt = nowUtc,
            CreatedBy = caller.ActorId,
            ReasonForChange = string.IsNullOrWhiteSpace(request.Notes) ? "Log CGT vial return reconciliation" : request.Notes.Trim(),
            VersionIndex = 1
        };

        await db.ExecuteGxPProductWriteAsync<bool>(async txCt =>
        {
            db.CgtVialReturnReconciliations.Add(record);
            AllocateCgtCustodyChain? chain = await db.CgtChainsOfCustody
                .FirstOrDefaultAsync(c => c.TenantId == caller.TenantId && c.StudyCode == request.StudyCode && c.SubjectCode == request.SubjectCode, txCt)
                .ConfigureAwait(false);
            if (chain is not null)
            {
                chain.ReconciledAt = nowOffset;
                chain.ReasonForChange = record.ReasonForChange;
            }
            return true;
        }, ct).ConfigureAwait(false);

        return MapVialReturn(record);
    }

    public async Task<CgtDestructionCertificateResponse> GenerateDestructionCertificateAsync(
        GxPCallerContext caller,
        CgtDestructionCertificateCreateRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(request);

        if (caller.TenantId.IsEmpty || string.IsNullOrWhiteSpace(caller.ActorId)
            || !scope.CanAccessStudy(caller, request.StudyCode)
            || !scope.CanAccessSite(caller, request.SiteCode))
        {
            throw new UnauthorizedAccessException("Caller is outside study or site scope.");
        }

        if (!string.Equals(caller.ActorId.Trim(), request.Witness1Id.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            throw new UnauthorizedAccessException("SIGNER_MISMATCH: witness_1_id must match authenticated caller.");
        }

        if (!await writeLock.IsWritableAsync(request.StudyCode, request.SiteCode, request.SubjectCode, ct).ConfigureAwait(false))
        {
            throw new InvalidOperationException($"Site '{request.SiteCode}' is write-locked.");
        }

        dualVerifier.VerifyAndConsumeDual(
            request.Witness1SignatureToken,
            request.Witness1Id,
            request.Witness2SignatureToken,
            request.Witness2Id,
            DestructionCertificateAction,
            DestructionCertificateSemanticAction,
            request.TargetRecordBindingId());

        DateTimeOffset nowOffset = clock.UtcNow;
        DateTime nowUtc = nowOffset.UtcDateTime;
        string certNumber = $"CGT-DEST-{nowUtc:yyyyMMdd}-{Guid.CreateVersion7().ToString("N")[..8].ToUpperInvariant()}";
        string kitsJson = JsonSerializer.Serialize(request.KitNumbers ?? [], JsonOptions);
        string vialsJson = JsonSerializer.Serialize(request.VialIdentifiers ?? [], JsonOptions);
        string seal = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(
            $"{certNumber}|{request.StudyCode}|{request.SiteCode}|{request.LotNumber}|{request.Witness1Id}|{request.Witness2Id}|{nowOffset:O}")));

        var cert = new AllocateCgtDestructionCertificate
        {
            Id = Guid.CreateVersion7(),
            TenantId = caller.TenantId,
            CertificateNumber = certNumber,
            StudyCode = request.StudyCode,
            SiteCode = request.SiteCode,
            ChainOfCustodyId = request.CocId,
            SubjectCode = request.SubjectCode,
            Din = request.Din,
            LotNumber = request.LotNumber,
            KitNumbersJson = kitsJson,
            VialIdentifiersJson = vialsJson,
            QuantityDestroyed = request.QuantityDestroyed,
            UnitOfMeasure = "vials",
            ResidualVolumeMl = request.ResidualVolumeMl,
            DestructionReason = request.DestructionReason,
            DestructionMethod = request.DestructionMethod,
            DestructionFacility = request.DestructionFacility,
            DestructionTimestamp = nowOffset,
            Witness1Id = request.Witness1Id,
            Witness1Name = request.Witness1Name,
            Witness1Role = request.Witness1Role,
            Witness1SignatureToken = HashSignatureToken(request.Witness1SignatureToken),
            Witness2Id = request.Witness2Id,
            Witness2Name = request.Witness2Name,
            Witness2Role = request.Witness2Role,
            Witness2SignatureToken = HashSignatureToken(request.Witness2SignatureToken),
            CryptographicSeal = seal,
            Status = "ISSUED",
            Notes = request.Notes,
            CreatedAt = nowUtc,
            CreatedBy = caller.ActorId,
            ReasonForChange = $"CGT destruction certificate ({request.DestructionMethod})",
            VersionIndex = 1
        };

        await db.ExecuteGxPProductWriteAsync<bool>(async txCt =>
        {
            db.CgtDestructionCertificates.Add(cert);
            if (!string.IsNullOrWhiteSpace(request.SubjectCode))
            {
                AllocateCgtCustodyChain? chain = await db.CgtChainsOfCustody
                    .FirstOrDefaultAsync(c => c.TenantId == caller.TenantId && c.StudyCode == request.StudyCode && c.SubjectCode == request.SubjectCode, txCt)
                    .ConfigureAwait(false);
                if (chain is not null)
                {
                    chain.Status = "RECONCILED";
                    chain.CurrentStage = "DESTRUCTION";
                    chain.ReconciledAt = nowOffset;
                    chain.ReasonForChange = cert.ReasonForChange;
                }
            }
            return true;
        }, ct).ConfigureAwait(false);

        return MapDestructionCertificate(cert);
    }

    public CgtBarcodeVerifyResponse VerifyBarcode(CgtBarcodeVerifyRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        byte[] hmacKey = AllocationKeyCodec.Decode(barcodeOptions.Value.KeyBase64, CgtBarcodeProtectionOptions.ConfigurationKey);
        (bool isValid, string? failureReason, Dictionary<string, string?> data) = CgtBarcodeEngine.VerifyCryptoBarcode(
            request.BarcodePayload,
            hmacKey,
            request.ExpectedSubjectCode,
            request.ExpectedDin,
            request.ExpectedBatchId);

        data.TryGetValue("barcode_id", out string? barcodeId);
        data.TryGetValue("study_id", out string? studyCode);
        data.TryGetValue("site_id", out string? siteCode);
        data.TryGetValue("subject_id", out string? subjectCode);
        data.TryGetValue("din", out string? din);
        data.TryGetValue("batch_id", out string? batchId);

        return new CgtBarcodeVerifyResponse(isValid, failureReason, barcodeId, studyCode, siteCode, subjectCode, din, batchId);
    }

    public async Task<CgtFullTraceabilityResponse> GetFullTraceabilityAsync(
        GxPCallerContext caller,
        string studyCode,
        string subjectCode,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        if (caller.TenantId.IsEmpty || !scope.CanAccessStudy(caller, studyCode) || !scope.CanAccessParticipant(caller, subjectCode))
        {
            throw new UnauthorizedAccessException("Caller is outside study or participant scope.");
        }

        AllocateCgtCustodyChain? chain = await db.CgtChainsOfCustody
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.TenantId == caller.TenantId && c.StudyCode == studyCode && c.SubjectCode == subjectCode, ct)
            .ConfigureAwait(false);

        if (chain is not null && !scope.CanAccessSite(caller, chain.SiteCode))
        {
            throw new UnauthorizedAccessException("Caller is outside site scope.");
        }

        List<CgtMilestoneResponse> milestones = chain is null
            ? []
            : (await db.CgtMilestoneEvents.AsNoTracking()
                .Where(m => m.TenantId == caller.TenantId && m.ChainOfCustodyId == chain.Id)
                .OrderBy(m => m.Timestamp)
                .ToListAsync(ct)
                .ConfigureAwait(false))
                .Select(MapMilestone)
                .ToList();

        AllocateCgtBedsideVerification? verification = await db.CgtBedsideVerifications
            .AsNoTracking()
            .Where(v => v.TenantId == caller.TenantId && v.StudyCode == studyCode && v.SubjectCode == subjectCode)
            .OrderByDescending(v => v.VerifiedAt)
            .FirstOrDefaultAsync(ct)
            .ConfigureAwait(false);

        AllocateCgtDestructionCertificate? cert = await db.CgtDestructionCertificates
            .AsNoTracking()
            .Where(c => c.TenantId == caller.TenantId && c.StudyCode == studyCode && c.SubjectCode == subjectCode)
            .OrderByDescending(c => c.DestructionTimestamp)
            .FirstOrDefaultAsync(ct)
            .ConfigureAwait(false);

        return new CgtFullTraceabilityResponse(
            chain is null ? null : MapChain(chain),
            milestones,
            verification is null ? null : MapVerification(verification),
            cert is null ? null : MapDestructionCertificate(cert));
    }

    public async Task<IReadOnlyList<CgtDestructionCertificateResponse>> ListDestructionCertificatesAsync(
        GxPCallerContext caller,
        string studyCode,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        if (caller.TenantId.IsEmpty || !scope.CanAccessStudy(caller, studyCode))
        {
            throw new UnauthorizedAccessException("Caller is outside study scope.");
        }

        List<AllocateCgtDestructionCertificate> rows = await db.CgtDestructionCertificates
            .AsNoTracking()
            .Where(c => c.TenantId == caller.TenantId && c.StudyCode == studyCode)
            .OrderByDescending(c => c.DestructionTimestamp)
            .ToListAsync(ct)
            .ConfigureAwait(false);

        return rows.Where(r => scope.CanAccessSite(caller, r.SiteCode)).Select(MapDestructionCertificate).ToList();
    }

    public async Task<IReadOnlyList<CgtVialReturnReconciliationResponse>> ListVialReconciliationsAsync(
        GxPCallerContext caller,
        string studyCode,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        if (caller.TenantId.IsEmpty || !scope.CanAccessStudy(caller, studyCode))
        {
            throw new UnauthorizedAccessException("Caller is outside study scope.");
        }

        List<AllocateCgtVialReconciliation> rows = await db.CgtVialReturnReconciliations
            .AsNoTracking()
            .Where(r => r.TenantId == caller.TenantId && r.StudyCode == studyCode)
            .OrderByDescending(r => r.LoggedAt)
            .ToListAsync(ct)
            .ConfigureAwait(false);

        return rows.Where(r => scope.CanAccessSite(caller, r.SiteCode)).Select(MapVialReturn).ToList();
    }

    public async Task<(string StudyCode, string SiteCode)?> GetChainOfCustodyScopeAsync(
        GxPCallerContext caller,
        Guid chainOfCustodyId,
        CancellationToken ct = default)
    {
        var row = await db.CgtChainsOfCustody.AsNoTracking()
            .Where(c => c.TenantId == caller.TenantId && c.Id == chainOfCustodyId)
            .Select(c => new { c.StudyCode, c.SiteCode })
            .FirstOrDefaultAsync(ct)
            .ConfigureAwait(false);
        return row is null ? null : (row.StudyCode, row.SiteCode);
    }

    public async Task<(string StudyCode, string SiteCode, string SubjectCode)?> GetChainOfCustodyLockScopeAsync(
        GxPCallerContext caller,
        Guid chainOfCustodyId,
        CancellationToken ct = default)
    {
        var row = await db.CgtChainsOfCustody.AsNoTracking()
            .Where(c => c.TenantId == caller.TenantId && c.Id == chainOfCustodyId)
            .Select(c => new { c.StudyCode, c.SiteCode, c.SubjectCode })
            .FirstOrDefaultAsync(ct)
            .ConfigureAwait(false);
        return row is null ? null : (row.StudyCode, row.SiteCode, row.SubjectCode);
    }

    public async Task<(string StudyCode, string SiteCode)?> GetSubjectChainOfCustodyScopeAsync(
        GxPCallerContext caller,
        string studyCode,
        string subjectCode,
        CancellationToken ct = default)
    {
        var row = await db.CgtChainsOfCustody.AsNoTracking()
            .Where(c => c.TenantId == caller.TenantId && c.StudyCode == studyCode && c.SubjectCode == subjectCode)
            .Select(c => new { c.StudyCode, c.SiteCode })
            .FirstOrDefaultAsync(ct)
            .ConfigureAwait(false);
        return row is null ? null : (row.StudyCode, row.SiteCode);
    }

    private static CgtChainOfCustodyResponse MapChain(AllocateCgtCustodyChain c) => new(
        c.Id, c.StudyCode, c.SiteCode, c.SubjectCode, c.Din, c.BatchId, c.CollectionSiteCode,
        c.ManufacturingFacilityId, c.Status, c.CurrentStage, c.CryoTempExcursionCount,
        c.LowestTempCelsius, c.UnlockToken, c.HarvestedAt, c.InfusedAt, c.ReconciledAt,
        c.CreatedAt, c.CreatedBy);

    private static CgtMilestoneResponse MapMilestone(AllocateCgtMilestoneEvent m) => new(
        m.Id, m.StudyCode, m.ChainOfCustodyId, m.Stage, m.MilestoneType, m.Timestamp,
        m.LocationName, m.FacilityId, m.Latitude, m.Longitude, m.TemperatureCelsius,
        m.TemperatureStatus, m.CustodianId, m.CustodianName, m.CustodianRole, m.Carrier,
        m.TrackingNumber, m.SealIntact, m.SealId, m.DryShipperId, m.Notes);

    private static CgtBedsideVerificationResponse MapVerification(AllocateCgtBedsideVerification v) => new(
        v.Id, v.StudyCode, v.SiteCode, v.SubjectCode, v.Din, v.BatchId, v.PatientWristbandId,
        v.PrimaryVerifierId, v.SecondaryVerifierId, v.UnlockToken, v.VerifiedAt, v.IsMatch, v.Status);

    private static CgtVialReturnReconciliationResponse MapVialReturn(AllocateCgtVialReconciliation r) => new(
        r.Id, r.StudyCode, r.SiteCode, r.SubjectCode, r.KitNumber, r.VialIdentifier, r.ReturnedQuantity,
        r.IntactVials, r.UsedVials, r.ResidualVolumeMl, r.AdherencePercentage, r.Disposition,
        r.LoggedBy, r.LoggedAt, r.CertificateId, r.Notes);

    private static CgtDestructionCertificateResponse MapDestructionCertificate(AllocateCgtDestructionCertificate c) => new(
        c.Id,
        c.CertificateNumber,
        c.StudyCode,
        c.SiteCode,
        c.ChainOfCustodyId,
        c.SubjectCode,
        c.Din,
        c.LotNumber,
        JsonSerializer.Deserialize<List<string>>(c.KitNumbersJson, JsonOptions) ?? [],
        JsonSerializer.Deserialize<List<string>>(c.VialIdentifiersJson, JsonOptions) ?? [],
        c.QuantityDestroyed,
        c.UnitOfMeasure,
        c.ResidualVolumeMl,
        c.DestructionReason,
        c.DestructionMethod,
        c.DestructionFacility,
        c.DestructionTimestamp,
        c.Witness1Id,
        c.Witness2Id,
        c.CryptographicSeal,
        c.Status,
        c.Notes);
}
