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

public sealed partial class CgtApplicationService(
    ExecutionDbContext dbContext,
    IClock clock,
    IOptions<CgtBarcodeProtectionOptions> barcodeProtection,
    SigTokenVerifier sigTokenVerifier,
    IOptionsMonitor<GatewayAuthenticationOptions> gatewayAuthentication,
    ICurrentAuditContextAccessor? auditContext = null) : ICgtApplicationService
{
    public const string BedsideVerifyAction = "/api/v1/execution/rtsm/cgt/bedside-verify";
    public const string BedsideVerifySemanticAction = "execution.cgt.bedside_verify";
    public const string DestructionCertificateAction = "/api/v1/execution/rtsm/cgt/destruction-certificate";
    public const string DestructionCertificateSemanticAction = "execution.cgt.destruction_certificate";

    private readonly ExecutionDbContext _dbContext = dbContext;
    private readonly IClock _clock = clock;
    private readonly byte[] _barcodeHmacKey = FieldProtectionKey.Decode(
        barcodeProtection.Value.KeyBase64,
        CgtBarcodeProtectionOptions.ConfigurationKey);
    private readonly SigTokenVerifier _sigTokenVerifier = sigTokenVerifier;
    private readonly IOptionsMonitor<GatewayAuthenticationOptions> _gatewayAuthentication = gatewayAuthentication;

    private string ResolveActor(string? callerUserId, string? explicitActor)
    {
        if (!string.IsNullOrWhiteSpace(callerUserId))
        {
            return callerUserId.Trim();
        }

        if (!string.IsNullOrWhiteSpace(explicitActor))
        {
            return explicitActor.Trim();
        }

        return auditContext?.UserId
            ?? Cadence.Database.Audit.AmbientAuditActorScope.Current?.Actor
            ?? throw new AuditActorUnresolvedException();
    }

    public async Task<CgtChainOfCustodyResponse> InitializeApheresisAsync(
        CgtApheresisCreateRequest request,
        string? callerUserId = null,
        CancellationToken cancellationToken = default)
    {
        string actorId = ResolveActor(callerUserId, request.CustodianId);
        string din = request.Din ?? string.Empty;
        if (string.IsNullOrWhiteSpace(din))
        {
            din = Isbt128Engine.GenerateDin(
                facilityCode: request.CollectionSiteId,
                year: _clock.UtcNow.Year % 100);
        }
        else if (!Isbt128Engine.ValidateDin(din))
        {
            throw new InvalidDinException($"Invalid ISBT 128 Donation Identification Number (DIN): '{din}'. Failed ISO 7064 Mod 37-2 verification.");
        }

        var coc = new CgtChainOfCustody(
            id: Guid.NewGuid(),
            studyId: request.StudyId,
            siteId: request.CollectionSiteId,
            subjectId: request.SubjectId,
            din: din,
            collectionSiteId: request.CollectionSiteId,
            harvestedAt: request.CollectionTimestamp ?? _clock.UtcNow,
            createdBy: actorId,
            reasonForChange: request.Notes ?? "Apheresis harvest initialized");

        _dbContext.CGTChainsOfCustody.Add(coc);

        var milestone = new CgtMilestoneEvent(
            id: Guid.NewGuid(),
            studyId: request.StudyId,
            chainOfCustodyId: coc.Id,
            stage: "APHERESIS",
            milestoneType: "HARVEST_COMPLETED",
            timestamp: request.CollectionTimestamp ?? _clock.UtcNow,
            locationName: "Collection Facility",
            facilityId: request.CollectionSiteId,
            custodianId: request.CustodianId ?? actorId,
            custodianName: request.CustodianName,
            custodianRole: request.CustodianRole,
            notes: request.Notes,
            createdBy: actorId,
            reasonForChange: "Apheresis harvest milestone logged");

        _dbContext.CGTMilestoneEvents.Add(milestone);
        await _dbContext.SaveChangesAsync(cancellationToken);

        return MapCocToResponse(coc);
    }

    public async Task<CgtMilestoneResponse> RecordMilestoneAsync(
        CgtMilestoneCreateRequest request,
        string? callerUserId = null,
        CancellationToken cancellationToken = default)
    {
        string actorId = ResolveActor(callerUserId, request.CustodianId);
        var coc = await _dbContext.CGTChainsOfCustody
            .FirstOrDefaultAsync(x => x.Id == request.ChainOfCustodyId, cancellationToken)
            ?? throw new ChainOfCustodyNotFoundException($"Chain of Custody record '{request.ChainOfCustodyId}' not found.");

        DateTimeOffset timestamp = request.Timestamp ?? _clock.UtcNow;
        bool isExcursion = false;
        string? tempStatus = "OPTIMAL";

        if (request.TemperatureCelsius.HasValue)
        {
            var zone = TemperatureZoneClassifier.ClassifyZone(request.TemperatureCelsius.Value);
            tempStatus = zone.ToString();
            if (request.TemperatureCelsius.Value > -70.0 || request.TemperatureCelsius.Value < -196.0)
            {
                isExcursion = true;
                tempStatus = "EXCURSION";
            }
        }

        coc.RecordMilestone(
            stage: request.Stage,
            milestoneType: request.MilestoneType,
            tempCelsius: request.TemperatureCelsius,
            isExcursion: isExcursion,
            updatedBy: actorId,
            reasonForChange: request.Notes ?? $"Milestone {request.MilestoneType} logged");

        var milestone = new CgtMilestoneEvent(
            id: Guid.NewGuid(),
            studyId: request.StudyId,
            chainOfCustodyId: coc.Id,
            stage: request.Stage,
            milestoneType: request.MilestoneType,
            timestamp: timestamp,
            locationName: request.LocationName,
            facilityId: request.FacilityId,
            latitude: request.Latitude,
            longitude: request.Longitude,
            temperatureCelsius: request.TemperatureCelsius,
            temperatureStatus: tempStatus,
            custodianId: request.CustodianId ?? actorId,
            custodianName: request.CustodianName,
            custodianRole: request.CustodianRole,
            carrier: request.Carrier,
            trackingNumber: request.TrackingNumber,
            sealIntact: request.SealIntact,
            sealId: request.SealId,
            dryShipperId: request.DryShipperId,
            notes: request.Notes,
            createdBy: actorId,
            reasonForChange: $"Milestone {request.MilestoneType} logged");

        _dbContext.CGTMilestoneEvents.Add(milestone);
        await _dbContext.SaveChangesAsync(cancellationToken);

        return MapMilestoneToResponse(milestone);
    }

    public async Task<CgtChainOfCustodyResponse> BindManufacturingBatchAsync(
        CgtManufacturingBindRequest request,
        string? callerUserId = null,
        CancellationToken cancellationToken = default)
    {
        string actorId = ResolveActor(callerUserId, request.QualifiedPersonSignoffId);
        var coc = await _dbContext.CGTChainsOfCustody
            .FirstOrDefaultAsync(x => x.Id == request.ChainOfCustodyId, cancellationToken)
            ?? throw new ChainOfCustodyNotFoundException($"Chain of Custody record '{request.ChainOfCustodyId}' not found.");

        coc.BindManufacturingBatch(
            batchId: request.BatchId,
            manufacturingFacilityId: request.ManufacturingFacilityId,
            updatedBy: actorId,
            reasonForChange: request.Notes ?? $"Manufacturing batch '{request.BatchId}' bound");

        var milestone = new CgtMilestoneEvent(
            id: Guid.NewGuid(),
            studyId: request.StudyId,
            chainOfCustodyId: coc.Id,
            stage: "MANUFACTURING",
            milestoneType: "BATCH_SYNTHESIS_BOUND",
            timestamp: request.SynthesisEnd ?? _clock.UtcNow,
            facilityId: request.ManufacturingFacilityId,
            custodianId: request.QualifiedPersonSignoffId ?? actorId,
            notes: request.Notes,
            createdBy: actorId,
            reasonForChange: $"Batch '{request.BatchId}' bound");

        _dbContext.CGTMilestoneEvents.Add(milestone);
        await _dbContext.SaveChangesAsync(cancellationToken);

        return MapCocToResponse(coc);
    }

    public async Task<CgtBedsideVerificationResponse> VerifyBedsideAsync(
        CgtBedsideVerificationRequest request,
        string callerUserId,
        CancellationToken cancellationToken = default)
    {
        string primaryVerifierId = request.PrimaryVerifierId?.Trim() ?? string.Empty;
        string secondaryVerifierId = request.SecondaryVerifierId?.Trim() ?? string.Empty;

        if (string.Equals(primaryVerifierId, secondaryVerifierId, StringComparison.OrdinalIgnoreCase))
        {
            throw new DuplicateVerifierException(
                $"GxP Compliance Violation: Bedside verification requires dual signatures from two distinct staff members. " +
                $"Primary verifier ({request.PrimaryVerifierId}) and secondary verifier ({request.SecondaryVerifierId}) cannot be the same user.");
        }

        string verifiedCallerId = RequireMatchingCaller(callerUserId, primaryVerifierId, "primary_verifier_id");

        var binding = new SigTokenBinding(
            BedsideVerifyAction,
            BedsideVerifySemanticAction,
            request.TargetRecordBindingId());
        await _sigTokenVerifier.VerifyAndConsumeAsync(
            request.PrimarySignatureToken,
            verifiedCallerId,
            request.SecondarySignatureToken,
            secondaryVerifierId,
            binding,
            GetGatewaySecretBytes(),
            cancellationToken).ConfigureAwait(false);

        var (isValid, failureReason, _) = CgtBarcodeEngine.VerifyCryptoBarcode(
            barcodePayload: request.BagBarcodePayload,
            secretKey: _barcodeHmacKey,
            expectedSubjectId: request.SubjectId,
            expectedDin: request.Din,
            expectedBatchId: request.BatchId);

        if (!isValid)
        {
            throw new BarcodeVerificationException($"Bedside verification failed: {failureReason}");
        }

        if (!string.Equals(request.PatientWristbandId?.Trim(), request.SubjectId?.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            throw new BarcodeVerificationException(
                $"Bedside verification failed: patient wristband ID '{request.PatientWristbandId}' does not match expected subject ID '{request.SubjectId}'.");
        }

        DateTimeOffset now = _clock.UtcNow;
        string unlockToken = $"UNLOCK-{Guid.NewGuid():N}"[..24].ToUpperInvariant();

        var verification = new CgtBedsideVerification(
            id: Guid.NewGuid(),
            studyId: request.StudyId ?? "",
            siteId: request.SiteId ?? "",
            subjectId: request.SubjectId ?? "",
            din: request.Din ?? "",
            batchId: request.BatchId,
            patientWristbandId: request.PatientWristbandId ?? "",
            primaryVerifierId: verifiedCallerId,
            primaryVerifierName: request.PrimaryVerifierName,
            primaryVerifierRole: request.PrimaryVerifierRole,
            primarySignatureToken: request.PrimarySignatureToken ?? "",
            secondaryVerifierId: secondaryVerifierId,
            secondaryVerifierName: request.SecondaryVerifierName,
            secondaryVerifierRole: request.SecondaryVerifierRole,
            secondarySignatureToken: request.SecondarySignatureToken ?? "",
            unlockToken: unlockToken,
            verifiedAt: now,
            isMatch: true,
            notes: request.Notes,
            createdBy: verifiedCallerId,
            reasonForChange: request.Notes ?? "Bedside dual verification completed");

        _dbContext.CGTBedsideVerifications.Add(verification);

        var coc = await _dbContext.CGTChainsOfCustody
            .FirstOrDefaultAsync(x => x.StudyId == request.StudyId && x.SubjectId == request.SubjectId, cancellationToken);

        coc?.SetBedsideVerified(unlockToken, verifiedCallerId, "Bedside verification completed");

        await _dbContext.SaveChangesAsync(cancellationToken);

        return new CgtBedsideVerificationResponse(
            VerificationId: verification.Id,
            StudyId: request.StudyId ?? "",
            SiteId: request.SiteId ?? "",
            SubjectId: request.SubjectId ?? "",
            Din: request.Din ?? "",
            BatchId: request.BatchId,
            PatientWristbandId: request.PatientWristbandId ?? "",
            PrimaryVerifierId: verifiedCallerId,
            SecondaryVerifierId: secondaryVerifierId,
            UnlockToken: unlockToken,
            VerifiedAt: now,
            IsMatch: true,
            Status: "BEDSIDE_VERIFIED");
    }

    public async Task<CgtChainOfCustodyResponse> ExecuteInfusionAsync(
        CgtInfusionExecuteRequest request,
        string callerUserId,
        CancellationToken cancellationToken = default)
    {
        string verifiedCallerId = RequireMatchingCaller(
            callerUserId,
            request.PrimaryVerifierId?.Trim() ?? string.Empty,
            "primary_verifier_id");

        var coc = await _dbContext.CGTChainsOfCustody
            .FirstOrDefaultAsync(x => x.Id == request.ChainOfCustodyId, cancellationToken)
            ?? throw new ChainOfCustodyNotFoundException($"Chain of Custody record '{request.ChainOfCustodyId}' not found.");

        if (!string.Equals(coc.UnlockToken, request.UnlockToken, StringComparison.Ordinal) || coc.Status != "BEDSIDE_VERIFIED")
        {
            throw new InvalidOperationException("Infusion locked: valid two-person bedside verification unlock token is required.");
        }

        DateTimeOffset infusedAt = request.InfusionEnd ?? _clock.UtcNow;
        coc.SetInfused(infusedAt, verifiedCallerId, request.Notes ?? "Drug infusion executed");

        var milestone = new CgtMilestoneEvent(
            id: Guid.NewGuid(),
            studyId: request.StudyId,
            chainOfCustodyId: coc.Id,
            stage: "INFUSION",
            milestoneType: "INFUSION_COMPLETED",
            timestamp: infusedAt,
            custodianId: verifiedCallerId,
            notes: request.Notes,
            createdBy: verifiedCallerId,
            reasonForChange: "Infusion completed");

        _dbContext.CGTMilestoneEvents.Add(milestone);
        await _dbContext.SaveChangesAsync(cancellationToken);

        return MapCocToResponse(coc);
    }

    public async Task<CgtVialReturnReconciliationResponse> LogVialReturnAsync(
        CgtVialReturnReconciliationRequest request,
        string? callerUserId = null,
        CancellationToken cancellationToken = default)
    {
        string actorId = ResolveActor(callerUserId, request.LoggedBy);
        int totalVials = request.IntactVials + request.UsedVials;
        double adherencePct = totalVials > 0 ? Math.Round((request.UsedVials / (double)totalVials) * 100.0, 2) : 100.0;
        DateTimeOffset now = _clock.UtcNow;

        var recon = new CgtVialReturnReconciliation(
            id: Guid.NewGuid(),
            studyId: request.StudyId,
            siteId: request.SiteId,
            subjectId: request.SubjectId,
            kitNumber: request.KitNumber,
            vialIdentifier: request.VialIdentifier,
            returnedQuantity: request.ReturnedQuantity,
            intactVials: request.IntactVials,
            usedVials: request.UsedVials,
            residualVolumeMl: request.ResidualVolumeMl,
            adherencePercentage: adherencePct,
            disposition: "QUARANTINED_FOR_DESTRUCTION",
            loggedBy: actorId,
            loggedAt: now,
            notes: request.Notes,
            createdBy: actorId,
            reasonForChange: request.Notes ?? $"Vial return reconciliation logged for kit {request.KitNumber}");

        _dbContext.CGTVialReturnReconciliations.Add(recon);
        await _dbContext.SaveChangesAsync(cancellationToken);

        return new CgtVialReturnReconciliationResponse(
            Id: recon.Id,
            StudyId: recon.StudyId,
            SiteId: recon.SiteId,
            SubjectId: recon.SubjectId,
            KitNumber: recon.KitNumber,
            VialIdentifier: recon.VialIdentifier,
            ReturnedQuantity: recon.ReturnedQuantity,
            IntactVials: recon.IntactVials,
            UsedVials: recon.UsedVials,
            ResidualVolumeMl: recon.ResidualVolumeMl,
            AdherencePercentage: recon.AdherencePercentage,
            Disposition: recon.Disposition,
            LoggedBy: recon.LoggedBy,
            LoggedAt: recon.LoggedAt,
            CertificateId: recon.CertificateId,
            Notes: recon.Notes);
    }
}
