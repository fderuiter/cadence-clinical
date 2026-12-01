using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Apps.Execution.Application.Abstractions;
using Cadence.Apps.Execution.Domain.Cgt;
using Cadence.Apps.Execution.Domain.Cgt.Errors;
using Cadence.Apps.Execution.Infrastructure.Persistence;
using Cadence.Apps.Execution.Infrastructure.Security;
using Cadence.Core.Domain.Supply;
using Cadence.Kernel.Time;
using Cadence.Security.Authentication;
using Cadence.Security.FieldProtection;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Cadence.Apps.Execution.Application.Cgt;

public sealed partial class CgtApplicationService
{
    public async Task<CgtDestructionCertificateResponse> GenerateDestructionCertificateAsync(
        CgtDestructionCertificateCreateRequest request,
        string callerUserId,
        CancellationToken cancellationToken = default)
    {
        string witness1Id = request.Witness1Id?.Trim() ?? string.Empty;
        string witness2Id = request.Witness2Id?.Trim() ?? string.Empty;

        if (string.Equals(witness1Id, witness2Id, StringComparison.OrdinalIgnoreCase))
        {
            throw new DuplicateWitnessException(
                $"GxP Compliance Violation: Certificate of Destruction requires dual witness signatures from two distinct staff members. " +
                $"Witness 1 ({request.Witness1Id}) and Witness 2 ({request.Witness2Id}) cannot be the same user.");
        }

        string verifiedCallerId = RequireMatchingCaller(callerUserId, witness1Id, "witness_1_id");

        var binding = new SigTokenBinding(
            DestructionCertificateAction,
            DestructionCertificateSemanticAction,
            request.TargetRecordBindingId());
        await _sigTokenVerifier.VerifyAndConsumeAsync(
            request.Witness1SignatureToken,
            verifiedCallerId,
            request.Witness2SignatureToken,
            witness2Id,
            binding,
            GetGatewaySecretBytes(),
            cancellationToken).ConfigureAwait(false);

        DateTimeOffset now = _clock.UtcNow;
        string certNum = $"COD-{now.Year}-{Guid.NewGuid():N}"[..20].ToUpperInvariant();

        var sealData = new
        {
            certificate_number = certNum,
            study_id = request.StudyId,
            site_id = request.SiteId,
            lot_number = request.LotNumber,
            kit_numbers = request.KitNumbers,
            vial_identifiers = request.VialIdentifiers,
            quantity_destroyed = request.QuantityDestroyed,
            witness_1 = verifiedCallerId,
            witness_2 = witness2Id,
            timestamp = now.ToString("o")
        };

        byte[] sealBytes = SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(sealData)));
        string sealHex = Convert.ToHexString(sealBytes).ToLowerInvariant();

        var cert = new CgtDestructionCertificate(
            id: Guid.NewGuid(),
            studyId: request.StudyId ?? "",
            siteId: request.SiteId ?? "",
            certificateNumber: certNum,
            chainOfCustodyId: request.CocId,
            subjectId: request.SubjectId,
            din: request.Din,
            lotNumber: request.LotNumber ?? "",
            kitNumbers: request.KitNumbers,
            vialIdentifiers: request.VialIdentifiers,
            quantityDestroyed: request.QuantityDestroyed,
            residualVolumeMl: request.ResidualVolumeMl,
            destructionReason: request.DestructionReason ?? "",
            destructionMethod: request.DestructionMethod ?? "",
            destructionFacility: request.DestructionFacility ?? "",
            destructionTimestamp: now,
            witness1Id: verifiedCallerId,
            witness1Name: request.Witness1Name,
            witness1Role: request.Witness1Role,
            witness1SignatureToken: request.Witness1SignatureToken ?? "",
            witness2Id: witness2Id,
            witness2Name: request.Witness2Name,
            witness2Role: request.Witness2Role,
            witness2SignatureToken: request.Witness2SignatureToken ?? "",
            cryptographicSeal: sealHex,
            status: "COMPLETED",
            reconciliationNotes: request.Notes,
            createdBy: verifiedCallerId,
            reasonForChange: request.DestructionReason ?? "Certificate of Destruction");

        _dbContext.CGTDestructionCertificates.Add(cert);

        if (request.CocId.HasValue)
        {
            var coc = await _dbContext.CGTChainsOfCustody
                .FirstOrDefaultAsync(x => x.Id == request.CocId.Value, cancellationToken);
            coc?.SetDestroyed(now, verifiedCallerId, request.DestructionReason ?? "Certificate of Destruction");
        }

        if (request.VialIdentifiers != null && request.VialIdentifiers.Count > 0)
        {
            var recons = await _dbContext.CGTVialReturnReconciliations
                .Where(x => x.StudyId == request.StudyId && request.VialIdentifiers.Contains(x.VialIdentifier))
                .ToListAsync(cancellationToken);

            foreach (var recon in recons)
            {
                recon.MarkDestroyed(cert.Id.ToString(), verifiedCallerId, "Destroyed under certificate " + certNum);
            }
        }

        await _dbContext.SaveChangesAsync(cancellationToken);

        return new CgtDestructionCertificateResponse(
            Id: cert.Id,
            CertificateNumber: cert.CertificateNumber,
            StudyId: cert.StudyId,
            SiteId: cert.SiteId,
            ChainOfCustodyId: cert.ChainOfCustodyId,
            SubjectId: cert.SubjectId,
            Din: cert.Din,
            LotNumber: cert.LotNumber,
            KitNumbers: cert.GetKitNumbers(),
            VialIdentifiers: cert.GetVialIdentifiers(),
            QuantityDestroyed: cert.QuantityDestroyed,
            UnitOfMeasure: cert.UnitOfMeasure,
            ResidualVolumeMl: cert.ResidualVolumeMl,
            DestructionReason: cert.DestructionReason,
            DestructionMethod: cert.DestructionMethod,
            DestructionFacility: cert.DestructionFacility,
            DestructionTimestamp: cert.DestructionTimestamp,
            Witness1Id: cert.Witness1Id,
            Witness2Id: cert.Witness2Id,
            CryptographicSeal: cert.CryptographicSeal,
            Status: cert.Status,
            Notes: cert.ReconciliationNotes);
    }

    public CgtBarcodeVerifyResponse VerifyBarcode(CgtBarcodeVerifyRequest request)
    {
        var (isValid, failureReason, decodedData) = CgtBarcodeEngine.VerifyCryptoBarcode(
            barcodePayload: request.BarcodePayload,
            secretKey: _barcodeHmacKey,
            expectedSubjectId: request.ExpectedSubjectId,
            expectedDin: request.ExpectedDin,
            expectedBatchId: request.ExpectedBatchId);

        decodedData.TryGetValue("barcode_id", out var barcodeId);
        decodedData.TryGetValue("study_id", out var studyId);
        decodedData.TryGetValue("site_id", out var siteId);
        decodedData.TryGetValue("subject_id", out var subjectId);
        decodedData.TryGetValue("din", out var din);
        decodedData.TryGetValue("batch_id", out var batchId);

        return new CgtBarcodeVerifyResponse(
            IsValid: isValid,
            FailureReason: failureReason,
            BarcodeId: barcodeId,
            StudyId: studyId,
            SiteId: siteId,
            SubjectId: subjectId,
            Din: din,
            BatchId: batchId);
    }

    public async Task<CgtFullTraceabilityResponse> GetFullTraceabilityAsync(string studyId, string subjectId, CancellationToken cancellationToken = default)
    {
        var coc = await _dbContext.CGTChainsOfCustody
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.StudyId == studyId && x.SubjectId == subjectId, cancellationToken);

        List<CgtMilestoneResponse> milestones = [];
        if (coc != null)
        {
            var msEntities = await _dbContext.CGTMilestoneEvents
                .AsNoTracking()
                .Where(x => x.StudyId == studyId && x.ChainOfCustodyId == coc.Id)
                .OrderBy(x => x.Timestamp)
                .ToListAsync(cancellationToken);

            milestones = msEntities.Select(MapMilestoneToResponse).ToList();
        }

        var verification = await _dbContext.CGTBedsideVerifications
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.StudyId == studyId && x.SubjectId == subjectId, cancellationToken);

        var cert = await _dbContext.CGTDestructionCertificates
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.StudyId == studyId && x.SubjectId == subjectId, cancellationToken);

        return new CgtFullTraceabilityResponse(
            ChainOfCustody: coc != null ? MapCocToResponse(coc) : null,
            Milestones: milestones,
            BedsideVerification: verification != null ? MapVerificationToResponse(verification) : null,
            DestructionCertificate: cert != null ? MapCertificateToResponse(cert) : null);
    }

    public async Task<List<CgtDestructionCertificateResponse>> ListDestructionCertificatesAsync(string studyId, CancellationToken cancellationToken = default)
    {
        var certs = await _dbContext.CGTDestructionCertificates
            .AsNoTracking()
            .Where(x => x.StudyId == studyId)
            .OrderByDescending(x => x.DestructionTimestamp)
            .ToListAsync(cancellationToken);

        return certs.Select(MapCertificateToResponse).ToList();
    }

    public async Task<List<CgtVialReturnReconciliationResponse>> ListVialReconciliationsAsync(string studyId, CancellationToken cancellationToken = default)
    {
        var recons = await _dbContext.CGTVialReturnReconciliations
            .AsNoTracking()
            .Where(x => x.StudyId == studyId)
            .OrderByDescending(x => x.LoggedAt)
            .ToListAsync(cancellationToken);

        return recons.Select(MapReconciliationToResponse).ToList();
    }

    public async Task<(string StudyId, string SiteId)?> GetChainOfCustodyScopeAsync(
        Guid chainOfCustodyId,
        CancellationToken cancellationToken = default)
    {
        var coc = await _dbContext.CGTChainsOfCustody
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == chainOfCustodyId, cancellationToken);

        return coc is null ? null : (coc.StudyId, coc.SiteId);
    }

    public async Task<(string StudyCode, string SiteCode, string SubjectCode)?> GetChainOfCustodyLockScopeAsync(
        Guid chainOfCustodyId,
        CancellationToken cancellationToken = default)
    {
        var coc = await _dbContext.CGTChainsOfCustody
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == chainOfCustodyId, cancellationToken);

        return coc is null ? null : (coc.StudyId, coc.SiteId, coc.SubjectId);
    }

    public async Task<(string StudyId, string SiteId)?> GetSubjectChainOfCustodyScopeAsync(
        string studyId,
        string subjectId,
        CancellationToken cancellationToken = default)
    {
        var coc = await _dbContext.CGTChainsOfCustody
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.StudyId == studyId && x.SubjectId == subjectId, cancellationToken);

        return coc is null ? null : (coc.StudyId, coc.SiteId);
    }

    private static CgtChainOfCustodyResponse MapCocToResponse(CgtChainOfCustody coc) =>
        new(
            Id: coc.Id,
            StudyId: coc.StudyId,
            SiteId: coc.SiteId,
            SubjectId: coc.SubjectId,
            Din: coc.Din,
            BatchId: coc.BatchId,
            CollectionSiteId: coc.CollectionSiteId,
            ManufacturingFacilityId: coc.ManufacturingFacilityId,
            Status: coc.Status,
            CurrentStage: coc.CurrentStage,
            CryoTempExcursionCount: coc.CryoTempExcursionCount,
            LowestTempCelsius: coc.LowestTempCelsius,
            UnlockToken: coc.UnlockToken,
            HarvestedAt: coc.HarvestedAt,
            InfusedAt: coc.InfusedAt,
            ReconciledAt: coc.ReconciledAt,
            CreatedAt: coc.CreatedAt,
            CreatedBy: coc.CreatedBy);

    private static CgtMilestoneResponse MapMilestoneToResponse(CgtMilestoneEvent m) =>
        new(
            Id: m.Id,
            StudyId: m.StudyId,
            ChainOfCustodyId: m.ChainOfCustodyId,
            Stage: m.Stage,
            MilestoneType: m.MilestoneType,
            Timestamp: m.Timestamp,
            LocationName: m.LocationName,
            FacilityId: m.FacilityId,
            Latitude: m.Latitude,
            Longitude: m.Longitude,
            TemperatureCelsius: m.TemperatureCelsius,
            TemperatureStatus: m.TemperatureStatus,
            CustodianId: m.CustodianId,
            CustodianName: m.CustodianName,
            CustodianRole: m.CustodianRole,
            Carrier: m.Carrier,
            TrackingNumber: m.TrackingNumber,
            SealIntact: m.SealIntact,
            SealId: m.SealId,
            DryShipperId: m.DryShipperId,
            Notes: m.Notes);

    private static CgtBedsideVerificationResponse MapVerificationToResponse(CgtBedsideVerification v) =>
        new(
            VerificationId: v.Id,
            StudyId: v.StudyId,
            SiteId: v.SiteId,
            SubjectId: v.SubjectId,
            Din: v.Din,
            BatchId: v.BatchId,
            PatientWristbandId: v.PatientWristbandId,
            PrimaryVerifierId: v.PrimaryVerifierId,
            SecondaryVerifierId: v.SecondaryVerifierId,
            UnlockToken: v.UnlockToken,
            VerifiedAt: v.VerifiedAt,
            IsMatch: v.IsMatch,
            Status: "BEDSIDE_VERIFIED");

    private static CgtDestructionCertificateResponse MapCertificateToResponse(CgtDestructionCertificate c) =>
        new(
            Id: c.Id,
            CertificateNumber: c.CertificateNumber,
            StudyId: c.StudyId,
            SiteId: c.SiteId,
            ChainOfCustodyId: c.ChainOfCustodyId,
            SubjectId: c.SubjectId,
            Din: c.Din,
            LotNumber: c.LotNumber,
            KitNumbers: c.GetKitNumbers(),
            VialIdentifiers: c.GetVialIdentifiers(),
            QuantityDestroyed: c.QuantityDestroyed,
            UnitOfMeasure: c.UnitOfMeasure,
            ResidualVolumeMl: c.ResidualVolumeMl,
            DestructionReason: c.DestructionReason,
            DestructionMethod: c.DestructionMethod,
            DestructionFacility: c.DestructionFacility,
            DestructionTimestamp: c.DestructionTimestamp,
            Witness1Id: c.Witness1Id,
            Witness2Id: c.Witness2Id,
            CryptographicSeal: c.CryptographicSeal,
            Status: c.Status,
            Notes: c.ReconciliationNotes);

    private static CgtVialReturnReconciliationResponse MapReconciliationToResponse(CgtVialReturnReconciliation r) =>
        new(
            Id: r.Id,
            StudyId: r.StudyId,
            SiteId: r.SiteId,
            SubjectId: r.SubjectId,
            KitNumber: r.KitNumber,
            VialIdentifier: r.VialIdentifier,
            ReturnedQuantity: r.ReturnedQuantity,
            IntactVials: r.IntactVials,
            UsedVials: r.UsedVials,
            ResidualVolumeMl: r.ResidualVolumeMl,
            AdherencePercentage: r.AdherencePercentage,
            Disposition: r.Disposition,
            LoggedBy: r.LoggedBy,
            LoggedAt: r.LoggedAt,
            CertificateId: r.CertificateId,
            Notes: r.Notes);

    private static string RequireMatchingCaller(string? callerUserId, string claimedSignerId, string fieldName)
    {
        string trimmedCaller = callerUserId?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(trimmedCaller)
            || string.IsNullOrEmpty(claimedSignerId)
            || !string.Equals(trimmedCaller, claimedSignerId, StringComparison.Ordinal))
        {
            throw new CallerIdentityMismatchException(
                $"ADR-2516 violation: '{fieldName}' ('{claimedSignerId}') must match the authenticated caller ('{trimmedCaller}').");
        }

        return trimmedCaller;
    }

    private byte[] GetGatewaySecretBytes()
    {
        string? secret = _gatewayAuthentication
            .Get(GatewayAuthenticationHandler.SchemeName)
            .GatewaySecret;
        if (string.IsNullOrWhiteSpace(secret))
        {
            throw new UnauthorizedAccessException(SigTokenVerifier.ReauthenticationRequired);
        }

        return GatewayIdentity.EncodeSecret(secret);
    }
}
