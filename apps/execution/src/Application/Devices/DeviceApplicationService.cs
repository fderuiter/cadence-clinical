using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Apps.Execution.Application.Abstractions;
using Cadence.Apps.Execution.Domain.Devices;
using Cadence.Apps.Execution.Domain.Devices.Errors;
using Cadence.Apps.Execution.Domain.Ports;
using Cadence.Kernel.Time;

using MassTransit;

namespace Cadence.Apps.Execution.Application.Devices;

/// <summary>
/// Application service implementing UDI barcode parsing, serialized inventory intake,
/// dispensation gating, deficiency reporting, and automated RTSM quarantine workflows.
/// @req:PRD-DEV-001
/// @req:PRD-DEV-002
/// @req:PRD-DEV-003
/// </summary>
public sealed partial class DeviceApplicationService(
    IDeviceRepository repository,
    IClock clock,
    ICurrentAuditContextAccessor auditContext,
    IPublishEndpoint publishEndpoint) : IDeviceApplicationService
{
    public ParsedUdiResponse ParseUdi(UdiParseRequest request)
    {
        var result = UdiParser.Parse(request.RawBarcode);
        return MapToParsedResponse(result);
    }

    public async Task<IReadOnlyList<DeviceInventoryResponse>> RegisterInventoryAsync(
        DeviceInventoryCreateRequest request,
        CancellationToken ct = default)
    {
        string currentUserId = !string.IsNullOrEmpty(auditContext.UserId) ? auditContext.UserId : "svc:execution-inventory";
        string reasonForChange = !string.IsNullOrEmpty(request.ReasonForChange) ? request.ReasonForChange : "Investigational medical device inventory intake";

        string udiDi = request.UdiDi;
        string lotNumber = request.LotNumber;
        string? serialNumber = request.SerialNumber;
        string? softwareVer = request.SoftwareVersion;
        string carrierFormat = "GS1_128";

        if (!string.IsNullOrEmpty(request.RawBarcode))
        {
            var parsed = UdiParser.Parse(request.RawBarcode);
            if (parsed.IsValid)
            {
                if (string.IsNullOrEmpty(udiDi)) udiDi = parsed.UdiDi;
                if (string.IsNullOrEmpty(lotNumber)) lotNumber = parsed.LotNumber ?? lotNumber;
                if (string.IsNullOrEmpty(serialNumber)) serialNumber = parsed.SerialNumber ?? serialNumber;
                if (!request.ExpirationDate.HasValue &&
                    !string.IsNullOrEmpty(parsed.ExpirationDate) &&
                    DateTimeOffset.TryParse(parsed.ExpirationDate, CultureInfo.InvariantCulture, out var parsedExp))
                {
                    request = request with { ExpirationDate = parsedExp };
                }
                if (!request.ManufacturingDate.HasValue &&
                    !string.IsNullOrEmpty(parsed.ManufacturingDate) &&
                    DateTimeOffset.TryParse(parsed.ManufacturingDate, CultureInfo.InvariantCulture, out var parsedMfg))
                {
                    request = request with { ManufacturingDate = parsedMfg };
                }
                if (string.IsNullOrEmpty(softwareVer)) softwareVer = parsed.SoftwareVersion;
                carrierFormat = parsed.UdiCarrierFormat;
            }
        }

        var createdItems = new List<DeviceInventoryItem>();
        int count = Math.Max(1, request.Quantity);

        for (int i = 0; i < count; i++)
        {
            string? itemSerial = serialNumber;
            if (count > 1 && !string.IsNullOrEmpty(serialNumber))
            {
                itemSerial = $"{serialNumber}-{(i + 1):D2}";
            }
            else if (count > 1 && string.IsNullOrEmpty(serialNumber))
            {
                itemSerial = $"SN-AUTO-{(i + 1):D4}";
            }

            var item = new DeviceInventoryItem(
                id: Guid.NewGuid(),
                studyId: request.StudyId,
                siteId: request.SiteId,
                brandName: request.BrandName,
                udiDi: udiDi,
                lotNumber: lotNumber,
                serialNumber: itemSerial,
                deviceModel: request.DeviceModel,
                deviceType: request.DeviceType,
                deviceClassification: request.DeviceClassification,
                udiCarrierFormat: carrierFormat,
                expirationDate: request.ExpirationDate,
                manufacturingDate: request.ManufacturingDate,
                softwareVersion: softwareVer,
                createdBy: currentUserId,
                reasonForChange: reasonForChange);

            createdItems.Add(item);
        }

        await repository.AddInventoryRangeAsync(createdItems, ct).ConfigureAwait(false);
        await repository.SaveChangesAsync(ct).ConfigureAwait(false);

        return createdItems.Select(MapToInventoryResponse).ToList();
    }

    public async Task<IReadOnlyList<DeviceInventoryResponse>> ListInventoryAsync(
        string studyId,
        string? siteId,
        string? status,
        string? udiDi,
        string? lotNumber,
        string? serialNumber,
        CancellationToken ct = default)
    {
        var items = await repository.ListInventoryAsync(studyId, siteId, status, udiDi, lotNumber, serialNumber, ct).ConfigureAwait(false);
        return items.Select(MapToInventoryResponse).ToList();
    }

    public async Task<DeviceDispensationResponse> DispenseDeviceAsync(
        DeviceDispensationRequest request,
        CancellationToken ct = default)
    {
        string currentUserId = !string.IsNullOrEmpty(auditContext.UserId) ? auditContext.UserId : "svc:execution-dispensation";

        DeviceInventoryItem? device = null;

        if (!string.IsNullOrEmpty(request.DeviceInventoryId) && Guid.TryParse(request.DeviceInventoryId, out var devGuid))
        {
            device = await repository.GetInventoryByIdAsync(devGuid, ct).ConfigureAwait(false);
        }
        else if (!string.IsNullOrEmpty(request.ScannedBarcode))
        {
            var parsed = UdiParser.Parse(request.ScannedBarcode);
            device = await repository.GetInventoryBySerialOrDiAsync(request.StudyId, parsed.UdiDi, parsed.SerialNumber, parsed.LotNumber, ct).ConfigureAwait(false);
        }
        else if (!string.IsNullOrEmpty(request.SerialNumber))
        {
            var items = await repository.ListInventoryAsync(request.StudyId, request.SiteId, null, null, null, request.SerialNumber, ct).ConfigureAwait(false);
            device = items.FirstOrDefault();
        }

        if (device is null)
        {
            throw DeviceErrors.NotFound(request.DeviceInventoryId ?? request.SerialNumber ?? request.ScannedBarcode ?? "UNKNOWN");
        }

        if (device.Status == "QUARANTINED" || device.IsDispensationBlocked)
        {
            throw DeviceErrors.Quarantined(device.Id.ToString(), device.QuarantineReason ?? "Device is under active quality quarantine.");
        }

        if (device.IsExpired(clock.UtcNow))
        {
            throw DeviceErrors.Expired(device.Id.ToString(), device.ExpirationDate!.Value);
        }

        if (device.Status == "DISPENSED")
        {
            throw DeviceErrors.AlreadyDispensed(device.Id.ToString());
        }

        device.Dispense(request.SubjectId, currentUserId, clock.UtcNow);
        await repository.SaveChangesAsync(ct).ConfigureAwait(false);

        var deviceResp = MapToInventoryResponse(device);
        return new DeviceDispensationResponse(
            Status: "SUCCESS",
            Message: $"Device '{device.DeviceIdentifier}' successfully dispensed to subject '{request.SubjectId}'.",
            Device: deviceResp,
            DispensedAt: clock.UtcNow);
    }

    public async Task<DeviceDeficiencyResponse> LogDeficiencyAsync(
        DeviceDeficiencyCreateRequest request,
        CancellationToken ct = default)
    {
        string currentUserId = !string.IsNullOrEmpty(auditContext.UserId) ? auditContext.UserId : "svc:execution-deficiency";
        DateTimeOffset now = clock.UtcNow;

        string? safetyCaseId = null;
        string? safetyClassification = null;

        if (request.CouldLeadToSade || string.Equals(request.DeficiencyType, "SADE", StringComparison.OrdinalIgnoreCase))
        {
            safetyCaseId = $"CASE-{now:yyyyMMdd}-{Guid.NewGuid().ToString("N").Substring(0, 8).ToUpperInvariant()}";
            safetyClassification = "EXPEDITED_SADE_INVESTIGATION";
        }

        var deficiency = new DeviceDeficiency(
            id: Guid.NewGuid(),
            studyId: request.StudyId,
            siteId: request.SiteId,
            udiDi: request.UdiDi,
            lotNumber: request.LotNumber,
            deficiencyDescription: request.DeficiencyDescription,
            incidentDate: request.IncidentDate,
            awarenessDate: request.AwarenessDate,
            subjectId: request.SubjectId,
            deviceInventoryId: request.DeviceInventoryId,
            serialNumber: request.SerialNumber,
            deviceName: request.DeviceName,
            deficiencyType: request.DeficiencyType,
            couldLeadToSade: request.CouldLeadToSade,
            patientInvolved: request.PatientInvolved,
            healthImpact: request.HealthImpact,
            actionTakenDevice: request.ActionTakenDevice,
            deviceReturnedToSponsor: request.DeviceReturnedToSponsor,
            returnTrackingNumber: request.ReturnTrackingNumber,
            quarantineScope: request.QuarantineScope,
            quarantineTriggered: true,
            safetyCaseId: safetyCaseId,
            safetyClassification: safetyClassification);

        await repository.AddDeficiencyAsync(deficiency, ct).ConfigureAwait(false);

        // Quarantine matching inventory items
        var matchingDevices = await repository.FindMatchingDevicesForQuarantineAsync(
            request.StudyId,
            request.SiteId,
            request.QuarantineScope,
            request.UdiDi,
            request.LotNumber,
            request.SerialNumber,
            request.DeviceInventoryId,
            ct).ConfigureAwait(false);

        string quarantineReason = $"Automated quarantine: {request.DeficiencyType} - {request.DeficiencyDescription}";

        foreach (var dev in matchingDevices)
        {
            dev.Quarantine(quarantineReason, currentUserId, now);
        }

        var quarantineRecord = new DeviceQuarantineRecord(
            id: Guid.NewGuid(),
            studyId: request.StudyId,
            siteId: request.SiteId,
            reason: quarantineReason,
            scope: request.QuarantineScope,
            deficiencyId: deficiency.Id.ToString(),
            deviceInventoryId: request.DeviceInventoryId,
            lotNumber: request.LotNumber,
            serialNumber: request.SerialNumber,
            quarantinedBy: currentUserId,
            quarantinedAt: now);

        await repository.AddQuarantineRecordAsync(quarantineRecord, ct).ConfigureAwait(false);

        // Emit outbox events
        await publishEndpoint.Publish(new DeviceDeficiencyReportedEvent(
            DeficiencyId: deficiency.Id,
            StudyId: deficiency.StudyId,
            SiteId: deficiency.SiteId,
            SubjectId: deficiency.SubjectId,
            UdiDi: deficiency.UdiDi,
            LotNumber: deficiency.LotNumber,
            SerialNumber: deficiency.SerialNumber,
            DeficiencyType: deficiency.DeficiencyType,
            DeficiencyDescription: deficiency.DeficiencyDescription,
            CouldLeadToSade: deficiency.CouldLeadToSade,
            SafetyCaseId: deficiency.SafetyCaseId,
            ReportedAt: now,
            ReportedBy: currentUserId), ct).ConfigureAwait(false);

        await publishEndpoint.Publish(new DeviceQuarantinedEvent(
            QuarantineId: quarantineRecord.Id,
            StudyId: quarantineRecord.StudyId,
            SiteId: quarantineRecord.SiteId,
            Scope: quarantineRecord.Scope,
            UdiDi: deficiency.UdiDi,
            LotNumber: deficiency.LotNumber,
            SerialNumber: deficiency.SerialNumber,
            Reason: quarantineReason,
            QuarantinedAt: now,
            QuarantinedBy: currentUserId), ct).ConfigureAwait(false);

        await repository.SaveChangesAsync(ct).ConfigureAwait(false);

        return MapToDeficiencyResponse(deficiency);
    }
}
