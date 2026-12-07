using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Time;
using Cadence.Products.Allocate.Contracts;
using Cadence.Products.Allocate.Persistence;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Products.Allocate.Devices;

internal sealed class NullAllocateDeviceEventPublisher : IAllocateDeviceEventPublisher
{
    public Task PublishDeficiencyReportedAsync(DeviceDeficiencyReportedNotification notification, CancellationToken ct = default) => Task.CompletedTask;
    public Task PublishDeviceQuarantinedAsync(DeviceQuarantinedNotification notification, CancellationToken ct = default) => Task.CompletedTask;
}

/// <summary>
/// Investigational medical device inventory, UDI parsing, dispensation gating, deficiency reporting, and quarantine service.
/// </summary>
internal sealed partial class AllocateDeviceService(
    AllocateDbContext db,
    IGxPScopeGuard scope,
    IGxPClock clock,
    IGxPClinicalWriteLock writeLock,
    IAllocateDeviceEventPublisher eventPublisher) : IAllocateDeviceService
{
    public ParsedUdiResponse ParseUdi(UdiParseRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return UdiParser.Parse(request.RawBarcode);
    }

    public async Task<IReadOnlyList<DeviceInventoryResponse>> RegisterInventoryAsync(
        GxPCallerContext caller,
        DeviceInventoryCreateRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(request);
        EnsureSiteAccess(caller, request.StudyCode, request.SiteCode);

        if (!await writeLock.IsWritableAsync(request.StudyCode, request.SiteCode, null, ct).ConfigureAwait(false))
        {
            throw new InvalidOperationException($"Site '{request.SiteCode}' in study '{request.StudyCode}' is write-locked.");
        }

        string udiDi = request.UdiDi;
        string lotNumber = request.LotNumber;
        string? serialNumber = request.SerialNumber;
        string? udiPi = null;
        string carrierFormat = "GS1_HRI";
        DateTimeOffset? expDate = request.ExpirationDate;
        DateTimeOffset? mfgDate = request.ManufacturingDate;
        string? swVersion = request.SoftwareVersion;

        if (!string.IsNullOrWhiteSpace(request.RawBarcode))
        {
            ParsedUdiResponse parsed = UdiParser.Parse(request.RawBarcode);
            if (!parsed.IsValid)
            {
                throw new ArgumentException($"Invalid UDI barcode: {string.Join("; ", parsed.ValidationErrors)}", nameof(request));
            }

            carrierFormat = parsed.UdiCarrierFormat;
            udiDi = string.IsNullOrWhiteSpace(parsed.UdiDi) ? udiDi : parsed.UdiDi;
            lotNumber = string.IsNullOrWhiteSpace(parsed.LotNumber) ? lotNumber : parsed.LotNumber!;
            serialNumber = string.IsNullOrWhiteSpace(parsed.SerialNumber) ? serialNumber : parsed.SerialNumber;
            swVersion = string.IsNullOrWhiteSpace(parsed.SoftwareVersion) ? swVersion : parsed.SoftwareVersion;
            if (expDate is null && DateTimeOffset.TryParse(parsed.ExpirationDate, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTimeOffset parsedExp))
            {
                expDate = parsedExp;
            }
            if (mfgDate is null && DateTimeOffset.TryParse(parsed.ManufacturingDate, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTimeOffset parsedMfg))
            {
                mfgDate = parsedMfg;
            }
            udiPi = request.RawBarcode;
        }

        int qty = Math.Max(1, request.Quantity);
        DateTime nowUtc = clock.UtcNow.UtcDateTime;
        var created = new List<AllocateDeviceInventoryItem>(qty);

        await db.ExecuteGxPProductWriteAsync<bool>(async txCt =>
        {
            for (int i = 0; i < qty; i++)
            {
                string? unitSerial = null;
                if (qty == 1)
                {
                    unitSerial = serialNumber;
                }
                else if (!string.IsNullOrWhiteSpace(serialNumber))
                {
                    unitSerial = $"{serialNumber}-{i + 1}";
                }

                var item = new AllocateDeviceInventoryItem
                {
                    Id = Guid.CreateVersion7(),
                    TenantId = caller.TenantId,
                    StudyCode = request.StudyCode,
                    SiteCode = request.SiteCode,
                    DeviceIdentifier = string.IsNullOrWhiteSpace(request.DeviceIdentifier) ? udiDi : request.DeviceIdentifier,
                    BrandName = request.BrandName,
                    DeviceModel = request.DeviceModel,
                    DeviceType = request.DeviceType,
                    DeviceClassification = request.DeviceClassification,
                    UdiDi = udiDi,
                    UdiPi = udiPi,
                    UdiCarrierFormat = carrierFormat,
                    LotNumber = lotNumber,
                    SerialNumber = unitSerial,
                    ExpirationDate = expDate,
                    ManufacturingDate = mfgDate,
                    SoftwareVersion = swVersion,
                    Status = "AVAILABLE",
                    IsDispensationBlocked = false,
                    CreatedAt = nowUtc,
                    CreatedBy = caller.ActorId,
                    ReasonForChange = string.IsNullOrWhiteSpace(request.ReasonForChange) ? "Register device inventory" : request.ReasonForChange.Trim(),
                    VersionIndex = 1
                };
                db.DeviceInventoryItems.Add(item);
                created.Add(item);
            }
            await Task.CompletedTask;
            return true;
        }, ct).ConfigureAwait(false);

        return created.Select(MapInventory).ToList();
    }

    public async Task<IReadOnlyList<DeviceInventoryResponse>> ListInventoryAsync(
        GxPCallerContext caller,
        string studyCode,
        string? siteCode,
        string? status,
        string? udiDi,
        string? lotNumber,
        string? serialNumber,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        if (caller.TenantId.IsEmpty || !scope.CanAccessStudy(caller, studyCode))
        {
            throw new UnauthorizedAccessException("Caller is outside study scope.");
        }

        if (!string.IsNullOrWhiteSpace(siteCode) && !scope.CanAccessSite(caller, siteCode))
        {
            throw new UnauthorizedAccessException("Caller is outside site scope.");
        }

        IQueryable<AllocateDeviceInventoryItem> query = db.DeviceInventoryItems
            .AsNoTracking()
            .Where(d => d.TenantId == caller.TenantId && d.StudyCode == studyCode);

        if (!string.IsNullOrWhiteSpace(siteCode))
        {
            query = query.Where(d => d.SiteCode == siteCode);
        }
        if (!string.IsNullOrWhiteSpace(status))
        {
            query = query.Where(d => d.Status == status);
        }
        if (!string.IsNullOrWhiteSpace(udiDi))
        {
            query = query.Where(d => d.UdiDi == udiDi);
        }
        if (!string.IsNullOrWhiteSpace(lotNumber))
        {
            query = query.Where(d => d.LotNumber == lotNumber);
        }
        if (!string.IsNullOrWhiteSpace(serialNumber))
        {
            query = query.Where(d => d.SerialNumber == serialNumber);
        }

        List<AllocateDeviceInventoryItem> rows = await query.OrderByDescending(d => d.CreatedAt).ToListAsync(ct).ConfigureAwait(false);
        return rows.Where(d => scope.CanAccessSite(caller, d.SiteCode)).Select(MapInventory).ToList();
    }

    public async Task<DeviceDispensationResponse> DispenseDeviceAsync(
        GxPCallerContext caller,
        DeviceDispensationRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(request);
        EnsureSiteAccess(caller, request.StudyCode, request.SiteCode);
        if (!scope.CanAccessParticipant(caller, request.SubjectCode))
        {
            throw new UnauthorizedAccessException("Caller is outside participant scope.");
        }

        if (!await writeLock.IsWritableAsync(request.StudyCode, request.SiteCode, request.SubjectCode, ct).ConfigureAwait(false))
        {
            throw new InvalidOperationException($"Participant '{request.SubjectCode}' is write-locked.");
        }

        string? scannedSerial = request.SerialNumber;
        string? scannedLot = null;
        string? scannedUdiDi = null;

        if (!string.IsNullOrWhiteSpace(request.ScannedBarcode))
        {
            ParsedUdiResponse parsed = UdiParser.Parse(request.ScannedBarcode);
            if (!parsed.IsValid)
            {
                throw new ArgumentException($"Invalid scanned UDI barcode: {string.Join("; ", parsed.ValidationErrors)}", nameof(request));
            }

            scannedUdiDi = parsed.UdiDi;
            scannedLot = parsed.LotNumber;
            scannedSerial ??= parsed.SerialNumber;
        }

        DateTimeOffset nowOffset = clock.UtcNow;
        AllocateDeviceInventoryItem target = await db.ExecuteGxPProductWriteAsync(async txCt =>
        {
            IQueryable<AllocateDeviceInventoryItem> query = db.DeviceInventoryItems
                .Where(d => d.TenantId == caller.TenantId && d.StudyCode == request.StudyCode && d.SiteCode == request.SiteCode);

            AllocateDeviceInventoryItem? unit = null;
            if (!string.IsNullOrWhiteSpace(request.DeviceInventoryId) && Guid.TryParse(request.DeviceInventoryId, out Guid id))
            {
                unit = await query.FirstOrDefaultAsync(d => d.Id == id, txCt).ConfigureAwait(false);
            }
            else if (!string.IsNullOrWhiteSpace(scannedSerial))
            {
                unit = await query.FirstOrDefaultAsync(d => d.SerialNumber == scannedSerial, txCt).ConfigureAwait(false);
            }
            else if (!string.IsNullOrWhiteSpace(scannedUdiDi))
            {
                unit = await query
                    .Where(d => d.UdiDi == scannedUdiDi && (scannedLot == null || d.LotNumber == scannedLot))
                    .OrderBy(d => d.CreatedAt)
                    .FirstOrDefaultAsync(txCt)
                    .ConfigureAwait(false);
            }

            if (unit is null)
            {
                throw new KeyNotFoundException("Matching investigational medical device unit was not found at this site.");
            }

            if (string.Equals(unit.Status, "QUARANTINED", StringComparison.OrdinalIgnoreCase) || unit.IsDispensationBlocked)
            {
                throw new InvalidOperationException($"Device '{unit.Id}' is quarantined or blocked from dispensation: {unit.QuarantineReason}");
            }

            if (unit.ExpirationDate.HasValue && unit.ExpirationDate.Value <= nowOffset)
            {
                throw new InvalidOperationException($"Device '{unit.Id}' is expired ({unit.ExpirationDate:yyyy-MM-dd}).");
            }

            if (string.Equals(unit.Status, "DISPENSED", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException($"Device '{unit.Id}' has already been dispensed.");
            }

            unit.Status = "DISPENSED";
            unit.AllocatedSubjectCode = request.SubjectCode;
            unit.DispensedAt = nowOffset;
            unit.DispensedBy = caller.ActorId;
            unit.ReasonForChange = string.IsNullOrWhiteSpace(request.ReasonForChange) ? "Dispense investigational device" : request.ReasonForChange.Trim();
            return unit;
        }, ct).ConfigureAwait(false);

        return new DeviceDispensationResponse(
            Status: "DISPENSED",
            Message: $"Device '{target.Id}' dispensed to participant '{request.SubjectCode}'.",
            Device: MapInventory(target),
            DispensedAt: nowOffset);
    }

    public async Task<DeviceDeficiencyResponse> LogDeficiencyAsync(
        GxPCallerContext caller,
        DeviceDeficiencyCreateRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(request);
        EnsureSiteAccess(caller, request.StudyCode, request.SiteCode);

        if (!await writeLock.IsWritableAsync(request.StudyCode, request.SiteCode, request.SubjectCode, ct).ConfigureAwait(false))
        {
            throw new InvalidOperationException($"Site '{request.SiteCode}' in study '{request.StudyCode}' is write-locked.");
        }

        DateTimeOffset nowOffset = clock.UtcNow;
        DateTime nowUtc = nowOffset.UtcDateTime;
        Guid deficiencyId = Guid.CreateVersion7();
        bool triggerQuarantine = string.Equals(request.ActionTakenDevice, "QUARANTINED_AT_SITE", StringComparison.OrdinalIgnoreCase)
            || request.CouldLeadToSade;

        string? safetyCaseCode = request.CouldLeadToSade
            ? $"SADE-{nowUtc:yyyyMMdd}-{deficiencyId.ToString("N")[..6].ToUpperInvariant()}"
            : null;
        string? safetyClassification = request.CouldLeadToSade ? "POTENTIAL_SADE" : null;

        var deficiency = new AllocateDeviceDeficiency
        {
            Id = deficiencyId,
            TenantId = caller.TenantId,
            StudyCode = request.StudyCode,
            SiteCode = request.SiteCode,
            SubjectCode = request.SubjectCode,
            DeviceInventoryId = request.DeviceInventoryId,
            UdiDi = request.UdiDi,
            LotNumber = request.LotNumber,
            SerialNumber = request.SerialNumber,
            DeviceName = request.DeviceName,
            DeficiencyType = request.DeficiencyType,
            DeficiencyDescription = request.DeficiencyDescription,
            IncidentDate = request.IncidentDate,
            AwarenessDate = request.AwarenessDate,
            CouldLeadToSade = request.CouldLeadToSade,
            PatientInvolved = request.PatientInvolved,
            HealthImpact = request.HealthImpact,
            ActionTakenDevice = request.ActionTakenDevice,
            DeviceReturnedToSponsor = request.DeviceReturnedToSponsor,
            ReturnTrackingNumber = request.ReturnTrackingNumber,
            QuarantineTriggered = triggerQuarantine,
            QuarantineScope = request.QuarantineScope,
            SafetyCaseCode = safetyCaseCode,
            SafetyClassification = safetyClassification,
            InvestigationStatus = "OPEN",
            CreatedAt = nowUtc,
            CreatedBy = caller.ActorId,
            ReasonForChange = string.IsNullOrWhiteSpace(request.ReasonForChange) ? "Report device deficiency" : request.ReasonForChange.Trim(),
            VersionIndex = 1
        };

        await db.ExecuteGxPProductWriteAsync<bool>(async txCt =>
        {
            db.DeviceDeficiencies.Add(deficiency);

            if (triggerQuarantine)
            {
                string qReason = $"Auto-quarantine from deficiency {deficiency.Id}: {request.DeficiencyDescription}";
                db.DeviceQuarantineRecords.Add(new AllocateDeviceQuarantineRecord
                {
                    Id = Guid.CreateVersion7(),
                    TenantId = caller.TenantId,
                    StudyCode = request.StudyCode,
                    SiteCode = request.SiteCode,
                    DeficiencyId = deficiency.Id.ToString(),
                    DeviceInventoryId = request.DeviceInventoryId,
                    Scope = request.QuarantineScope,
                    LotNumber = request.LotNumber,
                    SerialNumber = request.SerialNumber,
                    Reason = qReason,
                    Status = "ACTIVE",
                    QuarantinedAt = nowOffset,
                    QuarantinedBy = caller.ActorId,
                    CreatedAt = nowUtc,
                    CreatedBy = caller.ActorId,
                    ReasonForChange = qReason,
                    VersionIndex = 1
                });

                await ApplyDeviceQuarantineFlagsAsync(
                    caller.TenantId, request.StudyCode, request.SiteCode, request.QuarantineScope,
                    request.DeviceInventoryId, request.LotNumber, request.SerialNumber, qReason, caller.ActorId, nowOffset, txCt).ConfigureAwait(false);
            }
            return true;
        }, ct).ConfigureAwait(false);

        await eventPublisher.PublishDeficiencyReportedAsync(
            new DeviceDeficiencyReportedNotification(
                deficiency.Id, deficiency.StudyCode, deficiency.SiteCode, deficiency.SubjectCode,
                deficiency.UdiDi, deficiency.LotNumber, deficiency.SerialNumber, deficiency.DeficiencyType,
                deficiency.DeficiencyDescription, deficiency.CouldLeadToSade, deficiency.SafetyCaseCode,
                nowOffset, caller.ActorId),
            ct).ConfigureAwait(false);

        return MapDeficiency(deficiency);
    }

    private void EnsureSiteAccess(GxPCallerContext caller, string studyCode, string siteCode)
    {
        if (caller.TenantId.IsEmpty || string.IsNullOrWhiteSpace(caller.ActorId)
            || !scope.CanAccessStudy(caller, studyCode)
            || !scope.CanAccessSite(caller, siteCode))
        {
            throw new UnauthorizedAccessException("Caller is outside clinical study or site scope.");
        }
    }
}
