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
using Cadence.Core.GxP.Time;
using Cadence.Products.Allocate.Contracts;
using Cadence.Products.Allocate.Persistence;
using Cadence.Products.Allocate.Security;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Cadence.Products.Allocate.Cgt;

/// <summary>
/// Cell and Gene Therapy vein-to-vein chain of custody service persisted in schema <c>allocate</c>.
/// </summary>
internal sealed partial class AllocateCgtService(
    AllocateDbContext db,
    IGxPScopeGuard scope,
    IGxPClock clock,
    IGxPClinicalWriteLock writeLock,
    IOptions<CgtBarcodeProtectionOptions> barcodeOptions,
    AllocateDualSignatureVerifier dualVerifier) : IAllocateCgtService
{
    public const string BedsideVerifyAction = "/api/v1/allocate/rtsm/cgt/bedside-verify";
    public const string BedsideVerifySemanticAction = "allocate.cgt.bedside_verify";
    public const string DestructionCertificateAction = "/api/v1/allocate/rtsm/cgt/destruction-certificate";
    public const string DestructionCertificateSemanticAction = "allocate.cgt.destruction_certificate";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<CgtChainOfCustodyResponse> InitializeApheresisAsync(
        GxPCallerContext caller,
        CgtApheresisCreateRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(request);
        EnsureAccess(caller, request.StudyCode, request.CollectionSiteCode, request.SubjectCode);

        if (!await writeLock.IsWritableAsync(request.StudyCode, request.CollectionSiteCode, request.SubjectCode, ct).ConfigureAwait(false))
        {
            throw new InvalidOperationException($"Participant '{request.SubjectCode}' is currently write-locked.");
        }

        string din = string.IsNullOrWhiteSpace(request.Din)
            ? Isbt128Engine.GenerateDin(defaultYear: clock.UtcNow.Year % 100)
            : request.Din.Trim();
        if (!Isbt128Engine.ValidateDin(din))
        {
            throw new ArgumentException($"Invalid ISBT-128 Donation Identification Number '{din}'.", nameof(request));
        }

        DateTimeOffset nowOffset = clock.UtcNow;
        DateTime nowUtc = nowOffset.UtcDateTime;
        DateTimeOffset collectedAt = request.CollectionTimestamp ?? nowOffset;

        AllocateCgtCustodyChain createdChain = await db.ExecuteGxPProductWriteAsync(async txCt =>
        {
            bool exists = await db.CgtChainsOfCustody
                .AnyAsync(c => c.TenantId == caller.TenantId && c.StudyCode == request.StudyCode && c.SubjectCode == request.SubjectCode, txCt)
                .ConfigureAwait(false);
            if (exists)
            {
                throw new InvalidOperationException($"Chain of custody already exists for subject '{request.SubjectCode}' in study '{request.StudyCode}'.");
            }

            var chain = new AllocateCgtCustodyChain
            {
                Id = Guid.CreateVersion7(),
                TenantId = caller.TenantId,
                StudyCode = request.StudyCode,
                SiteCode = request.CollectionSiteCode,
                SubjectCode = request.SubjectCode,
                Din = din,
                CollectionSiteCode = request.CollectionSiteCode,
                Status = "ACTIVE",
                CurrentStage = "APHERESIS",
                HarvestedAt = collectedAt,
                CreatedAt = nowUtc,
                CreatedBy = caller.ActorId,
                ReasonForChange = string.IsNullOrWhiteSpace(request.Notes) ? "Initialize CGT apheresis custody chain" : request.Notes.Trim(),
                VersionIndex = 1
            };

            var milestone = new AllocateCgtMilestoneEvent
            {
                Id = Guid.CreateVersion7(),
                TenantId = caller.TenantId,
                StudyCode = request.StudyCode,
                ChainOfCustodyId = chain.Id,
                Stage = "APHERESIS",
                MilestoneType = "APHERESIS_COLLECTION",
                Timestamp = collectedAt,
                LocationName = request.CollectionSiteCode,
                FacilityId = request.CollectionSiteCode,
                CustodianId = request.CustodianId ?? caller.ActorId,
                CustodianName = request.CustodianName,
                CustodianRole = request.CustodianRole,
                SealIntact = true,
                Notes = request.Notes ?? $"Bag={request.ApheresisBagIdentifier};VolumeMl={request.VolumeMl};CellsB={request.CellCountBillions}",
                CreatedAt = nowUtc,
                CreatedBy = caller.ActorId,
                ReasonForChange = chain.ReasonForChange,
                VersionIndex = 1
            };

            db.CgtChainsOfCustody.Add(chain);
            db.CgtMilestoneEvents.Add(milestone);
            return chain;
        }, ct).ConfigureAwait(false);

        return MapChain(createdChain);
    }

    public async Task<CgtMilestoneResponse> RecordMilestoneAsync(
        GxPCallerContext caller,
        CgtMilestoneCreateRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(request);

        AllocateCgtCustodyChain chain = await db.CgtChainsOfCustody
            .FirstOrDefaultAsync(c => c.TenantId == caller.TenantId && c.Id == request.ChainOfCustodyId, ct)
            .ConfigureAwait(false)
            ?? throw new KeyNotFoundException($"Chain of custody '{request.ChainOfCustodyId}' not found.");

        EnsureAccess(caller, chain.StudyCode, chain.SiteCode, chain.SubjectCode);
        if (!await writeLock.IsWritableAsync(chain.StudyCode, chain.SiteCode, chain.SubjectCode, ct).ConfigureAwait(false))
        {
            throw new InvalidOperationException($"Chain of custody '{chain.Id}' is write-locked.");
        }

        string? tempStatus = null;
        if (request.TemperatureCelsius.HasValue)
        {
            tempStatus = request.TemperatureCelsius.Value <= -150.0 ? "CRYOGENIC_VALID" : "EXCURSION";
        }

        DateTimeOffset nowOffset = clock.UtcNow;
        DateTime nowUtc = nowOffset.UtcDateTime;
        DateTimeOffset ts = request.Timestamp ?? nowOffset;

        AllocateCgtMilestoneEvent created = await db.ExecuteGxPProductWriteAsync(async txCt =>
        {
            if (tempStatus == "EXCURSION")
            {
                chain.CryoTempExcursionCount += 1;
            }

            if (request.TemperatureCelsius.HasValue && (!chain.LowestTempCelsius.HasValue || request.TemperatureCelsius.Value < chain.LowestTempCelsius.Value))
            {
                chain.LowestTempCelsius = request.TemperatureCelsius.Value;
            }

            chain.CurrentStage = request.Stage;
            if (!request.SealIntact || tempStatus == "EXCURSION")
            {
                chain.Status = "QUARANTINED";
            }

            chain.ReasonForChange = string.IsNullOrWhiteSpace(request.Notes) ? $"Record milestone {request.MilestoneType}" : request.Notes.Trim();

            var milestone = new AllocateCgtMilestoneEvent
            {
                Id = Guid.CreateVersion7(),
                TenantId = caller.TenantId,
                StudyCode = chain.StudyCode,
                ChainOfCustodyId = chain.Id,
                Stage = request.Stage,
                MilestoneType = request.MilestoneType,
                Timestamp = ts,
                LocationName = request.LocationName,
                FacilityId = request.FacilityId,
                Latitude = request.Latitude,
                Longitude = request.Longitude,
                TemperatureCelsius = request.TemperatureCelsius,
                TemperatureStatus = tempStatus,
                CustodianId = request.CustodianId ?? caller.ActorId,
                CustodianName = request.CustodianName,
                CustodianRole = request.CustodianRole,
                Carrier = request.Carrier,
                TrackingNumber = request.TrackingNumber,
                SealIntact = request.SealIntact,
                SealId = request.SealId,
                DryShipperId = request.DryShipperId,
                Notes = request.Notes,
                CreatedAt = nowUtc,
                CreatedBy = caller.ActorId,
                ReasonForChange = chain.ReasonForChange,
                VersionIndex = 1
            };

            db.CgtMilestoneEvents.Add(milestone);
            await Task.CompletedTask;
            return milestone;
        }, ct).ConfigureAwait(false);

        return MapMilestone(created);
    }

    public async Task<CgtChainOfCustodyResponse> BindManufacturingBatchAsync(
        GxPCallerContext caller,
        CgtManufacturingBindRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(request);

        AllocateCgtCustodyChain chain = await db.CgtChainsOfCustody
            .FirstOrDefaultAsync(c => c.TenantId == caller.TenantId && c.Id == request.ChainOfCustodyId, ct)
            .ConfigureAwait(false)
            ?? throw new KeyNotFoundException($"Chain of custody '{request.ChainOfCustodyId}' not found.");

        EnsureAccess(caller, chain.StudyCode, chain.SiteCode, chain.SubjectCode);
        if (!await writeLock.IsWritableAsync(chain.StudyCode, chain.SiteCode, chain.SubjectCode, ct).ConfigureAwait(false))
        {
            throw new InvalidOperationException($"Chain of custody '{chain.Id}' is write-locked.");
        }

        DateTimeOffset nowOffset = clock.UtcNow;
        DateTime nowUtc = nowOffset.UtcDateTime;
        DateTimeOffset ts = request.SynthesisEnd ?? request.SynthesisStart ?? nowOffset;

        await db.ExecuteGxPProductWriteAsync<bool>(async txCt =>
        {
            chain.BatchId = request.BatchId.Trim();
            chain.ManufacturingFacilityId = request.ManufacturingFacilityId.Trim();
            chain.CurrentStage = "MANUFACTURING";
            chain.ReasonForChange = string.IsNullOrWhiteSpace(request.Notes) ? $"Bind manufacturing batch {chain.BatchId}" : request.Notes.Trim();

            db.CgtMilestoneEvents.Add(new AllocateCgtMilestoneEvent
            {
                Id = Guid.CreateVersion7(),
                TenantId = caller.TenantId,
                StudyCode = chain.StudyCode,
                ChainOfCustodyId = chain.Id,
                Stage = "MANUFACTURING",
                MilestoneType = "BATCH_BOUND",
                Timestamp = ts,
                FacilityId = request.ManufacturingFacilityId,
                CustodianId = request.QualifiedPersonSignoffId ?? caller.ActorId,
                SealIntact = true,
                Notes = request.Notes ?? $"Batch={chain.BatchId};QC={request.ReleaseQcStatus}",
                CreatedAt = nowUtc,
                CreatedBy = caller.ActorId,
                ReasonForChange = chain.ReasonForChange,
                VersionIndex = 1
            });
            await Task.CompletedTask;
            return true;
        }, ct).ConfigureAwait(false);

        return MapChain(chain);
    }

    public async Task<CgtBedsideVerificationResponse> VerifyBedsideAsync(
        GxPCallerContext caller,
        CgtBedsideVerificationRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(request);
        EnsureAccess(caller, request.StudyCode, request.SiteCode, request.SubjectCode);

        if (!string.Equals(caller.ActorId.Trim(), request.PrimaryVerifierId.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            throw new UnauthorizedAccessException("SIGNER_MISMATCH: primary_verifier_id must match authenticated caller.");
        }

        if (!await writeLock.IsWritableAsync(request.StudyCode, request.SiteCode, request.SubjectCode, ct).ConfigureAwait(false))
        {
            throw new InvalidOperationException($"Participant '{request.SubjectCode}' is write-locked.");
        }

        dualVerifier.VerifyAndConsumeDual(
            request.PrimarySignatureToken,
            request.PrimaryVerifierId,
            request.SecondarySignatureToken,
            request.SecondaryVerifierId,
            BedsideVerifyAction,
            BedsideVerifySemanticAction,
            request.TargetRecordBindingId());

        byte[] hmacKey = AllocationKeyCodec.Decode(barcodeOptions.Value.KeyBase64, CgtBarcodeProtectionOptions.ConfigurationKey);
        (bool isValid, string? failureReason, _) = CgtBarcodeEngine.VerifyCryptoBarcode(
            request.BagBarcodePayload,
            hmacKey,
            request.SubjectCode,
            request.Din,
            request.BatchId);

        if (!isValid)
        {
            throw new ArgumentException(failureReason ?? "Cryptographic signature verification failed.", nameof(request));
        }

        bool wristbandMatch = string.Equals(request.PatientWristbandId.Trim(), request.SubjectCode.Trim(), StringComparison.OrdinalIgnoreCase);
        DateTimeOffset nowOffset = clock.UtcNow;
        DateTime nowUtc = nowOffset.UtcDateTime;
        string unlockToken = wristbandMatch ? Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(24)) : string.Empty;
        string status = wristbandMatch ? "VERIFIED" : "MISMATCH";

        var verification = new AllocateCgtBedsideVerification
        {
            Id = Guid.CreateVersion7(),
            TenantId = caller.TenantId,
            StudyCode = request.StudyCode,
            SiteCode = request.SiteCode,
            SubjectCode = request.SubjectCode,
            Din = request.Din,
            BatchId = request.BatchId,
            PatientWristbandId = request.PatientWristbandId,
            PrimaryVerifierId = request.PrimaryVerifierId,
            PrimaryVerifierName = request.PrimaryVerifierName,
            PrimaryVerifierRole = request.PrimaryVerifierRole,
            PrimarySignatureToken = HashSignatureToken(request.PrimarySignatureToken),
            SecondaryVerifierId = request.SecondaryVerifierId,
            SecondaryVerifierName = request.SecondaryVerifierName,
            SecondaryVerifierRole = request.SecondaryVerifierRole,
            SecondarySignatureToken = HashSignatureToken(request.SecondarySignatureToken),
            UnlockToken = unlockToken,
            VerifiedAt = nowOffset,
            IsMatch = wristbandMatch,
            Status = status,
            Notes = request.Notes,
            CreatedAt = nowUtc,
            CreatedBy = caller.ActorId,
            ReasonForChange = $"CGT bedside dual verification ({status})",
            VersionIndex = 1
        };

        await db.ExecuteGxPProductWriteAsync<bool>(async txCt =>
        {
            db.CgtBedsideVerifications.Add(verification);

            AllocateCgtCustodyChain? chain = await db.CgtChainsOfCustody
                .FirstOrDefaultAsync(c => c.TenantId == caller.TenantId && c.StudyCode == request.StudyCode && c.SubjectCode == request.SubjectCode, txCt)
                .ConfigureAwait(false);
            if (chain is not null && wristbandMatch)
            {
                chain.UnlockToken = unlockToken;
                chain.CurrentStage = "BEDSIDE_VERIFIED";
                chain.ReasonForChange = "Bedside dual verification passed";
            }
            return true;
        }, ct).ConfigureAwait(false);

        return MapVerification(verification);
    }

    public async Task<CgtChainOfCustodyResponse> ExecuteInfusionAsync(
        GxPCallerContext caller,
        CgtInfusionExecuteRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(request);
        EnsureAccess(caller, request.StudyCode, request.SiteCode, request.SubjectCode);

        AllocateCgtCustodyChain chain = await db.CgtChainsOfCustody
            .FirstOrDefaultAsync(c => c.TenantId == caller.TenantId && c.Id == request.ChainOfCustodyId, ct)
            .ConfigureAwait(false)
            ?? throw new KeyNotFoundException($"Chain of custody '{request.ChainOfCustodyId}' not found.");

        if (!await writeLock.IsWritableAsync(chain.StudyCode, chain.SiteCode, chain.SubjectCode, ct).ConfigureAwait(false))
        {
            throw new InvalidOperationException($"Chain of custody '{chain.Id}' is write-locked.");
        }

        if (string.Equals(chain.Status, "QUARANTINED", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Cannot infuse quarantined CGT product.");
        }

        if (string.IsNullOrWhiteSpace(chain.UnlockToken)
            || !CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(chain.UnlockToken),
                Encoding.UTF8.GetBytes(request.UnlockToken ?? string.Empty)))
        {
            throw new UnauthorizedAccessException("Valid bedside verification unlock token is required before infusion.");
        }

        DateTimeOffset nowOffset = clock.UtcNow;
        DateTime nowUtc = nowOffset.UtcDateTime;
        DateTimeOffset infusedAt = request.InfusionEnd ?? request.InfusionStart ?? nowOffset;

        await db.ExecuteGxPProductWriteAsync<bool>(async txCt =>
        {
            chain.Status = "INFUSED";
            chain.CurrentStage = "INFUSION";
            chain.InfusedAt = infusedAt;
            chain.ReasonForChange = string.IsNullOrWhiteSpace(request.Notes) ? "CGT infusion completed" : request.Notes.Trim();

            db.CgtMilestoneEvents.Add(new AllocateCgtMilestoneEvent
            {
                Id = Guid.CreateVersion7(),
                TenantId = caller.TenantId,
                StudyCode = chain.StudyCode,
                ChainOfCustodyId = chain.Id,
                Stage = "INFUSION",
                MilestoneType = "INFUSION_COMPLETED",
                Timestamp = infusedAt,
                FacilityId = request.SiteCode,
                CustodianId = request.PrimaryVerifierId,
                SealIntact = true,
                Notes = request.Notes ?? $"VolumeInfusedMl={request.VolumeInfusedMl};AdverseEvent={request.AdverseEventObserved}",
                CreatedAt = nowUtc,
                CreatedBy = caller.ActorId,
                ReasonForChange = chain.ReasonForChange,
                VersionIndex = 1
            });
            await Task.CompletedTask;
            return true;
        }, ct).ConfigureAwait(false);

        return MapChain(chain);
    }

    private void EnsureAccess(GxPCallerContext caller, string studyCode, string siteCode, string subjectCode)
    {
        if (caller.TenantId.IsEmpty || string.IsNullOrWhiteSpace(caller.ActorId)
            || !scope.CanAccessStudy(caller, studyCode)
            || !scope.CanAccessSite(caller, siteCode)
            || !scope.CanAccessParticipant(caller, subjectCode))
        {
            throw new UnauthorizedAccessException("Caller is outside clinical study, site, or participant scope.");
        }
    }

    private static string HashSignatureToken(string token) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token ?? string.Empty)));
}
