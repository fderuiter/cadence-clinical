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

public sealed partial class DeviceApplicationService
{
    public async Task<IReadOnlyList<DeviceDeficiencyResponse>> ListDeficienciesAsync(
        string studyId,
        string? siteId,
        string? status,
        CancellationToken ct = default)
    {
        var list = await repository.ListDeficienciesAsync(studyId, siteId, status, ct).ConfigureAwait(false);
        return list.Select(MapToDeficiencyResponse).ToList();
    }

    public async Task<DeviceDeficiencyResponse?> GetDeficiencyByIdAsync(Guid id, CancellationToken ct = default)
    {
        var item = await repository.GetDeficiencyByIdAsync(id, ct).ConfigureAwait(false);
        return item is null ? null : MapToDeficiencyResponse(item);
    }

    public async Task<DeviceQuarantineResponse> InitiateQuarantineAsync(
        DeviceQuarantineCreateRequest request,
        CancellationToken ct = default)
    {
        string currentUserId = !string.IsNullOrEmpty(auditContext.UserId) ? auditContext.UserId : "svc:execution-quarantine";
        DateTimeOffset now = clock.UtcNow;

        var matchingDevices = await repository.FindMatchingDevicesForQuarantineAsync(
            request.StudyId,
            request.SiteId,
            request.Scope,
            udiDi: string.Empty,
            lotNumber: request.LotNumber ?? string.Empty,
            serialNumber: request.SerialNumber,
            deviceInventoryId: request.DeviceInventoryId,
            ct).ConfigureAwait(false);

        foreach (var dev in matchingDevices)
        {
            dev.Quarantine(request.Reason, currentUserId, now);
        }

        var record = new DeviceQuarantineRecord(
            id: Guid.NewGuid(),
            studyId: request.StudyId,
            siteId: request.SiteId,
            reason: request.Reason,
            scope: request.Scope,
            deviceInventoryId: request.DeviceInventoryId,
            lotNumber: request.LotNumber,
            serialNumber: request.SerialNumber,
            quarantinedBy: currentUserId,
            quarantinedAt: now);

        await repository.AddQuarantineRecordAsync(record, ct).ConfigureAwait(false);

        await publishEndpoint.Publish(new DeviceQuarantinedEvent(
            QuarantineId: record.Id,
            StudyId: record.StudyId,
            SiteId: record.SiteId,
            Scope: record.Scope,
            UdiDi: null,
            LotNumber: record.LotNumber,
            SerialNumber: record.SerialNumber,
            Reason: record.Reason,
            QuarantinedAt: now,
            QuarantinedBy: currentUserId), ct).ConfigureAwait(false);

        await repository.SaveChangesAsync(ct).ConfigureAwait(false);

        return MapToQuarantineResponse(record);
    }

    public async Task<IReadOnlyList<DeviceQuarantineResponse>> ListQuarantinesAsync(
        string studyId,
        string? siteId,
        string? status,
        CancellationToken ct = default)
    {
        var list = await repository.ListQuarantinesAsync(studyId, siteId, status, ct).ConfigureAwait(false);
        return list.Select(MapToQuarantineResponse).ToList();
    }

    public async Task<DeviceQuarantineResponse> ReleaseQuarantineAsync(
        DeviceQuarantineReleaseRequest request,
        CancellationToken ct = default)
    {
        string currentUserId = !string.IsNullOrEmpty(auditContext.UserId) ? auditContext.UserId : "svc:execution-quarantine";
        if (!Guid.TryParse(request.QuarantineId, out var qGuid))
        {
            throw new KeyNotFoundException($"Quarantine record '{request.QuarantineId}' not found.");
        }

        var record = await repository.GetQuarantineByIdAsync(qGuid, ct).ConfigureAwait(false);
        if (record is null)
        {
            throw new KeyNotFoundException($"Quarantine record '{request.QuarantineId}' not found.");
        }

        record.Release(currentUserId, request.ReleaseJustification, clock.UtcNow);

        // Find associated devices and release them
        var matchingDevices = await repository.FindMatchingDevicesForQuarantineAsync(
            record.StudyId,
            record.SiteId,
            record.Scope,
            udiDi: string.Empty,
            lotNumber: record.LotNumber ?? string.Empty,
            serialNumber: record.SerialNumber,
            deviceInventoryId: record.DeviceInventoryId,
            ct).ConfigureAwait(false);

        foreach (var dev in matchingDevices)
        {
            dev.ReleaseQuarantine(currentUserId);
        }

        await repository.SaveChangesAsync(ct).ConfigureAwait(false);
        return MapToQuarantineResponse(record);
    }

    public Task<DeviceInvestigationSummaryResponse> GetInvestigationSummaryAsync(
        string studyId,
        CancellationToken ct = default) =>
        GetInvestigationSummaryAsync(studyId, siteFilter: null, ct);

    public async Task<DeviceInvestigationSummaryResponse> GetInvestigationSummaryAsync(
        string studyId,
        IReadOnlySet<string>? siteFilter,
        CancellationToken ct = default)
    {
        var devices = await repository.ListInventoryAsync(studyId, null, null, null, null, null, ct).ConfigureAwait(false);
        var deficiencies = await repository.ListDeficienciesAsync(studyId, null, null, ct).ConfigureAwait(false);
        var quarantines = await repository.ListQuarantinesAsync(studyId, null, null, ct).ConfigureAwait(false);

        if (siteFilter is not null)
        {
            devices = devices.Where(d => !string.IsNullOrWhiteSpace(d.SiteId) && siteFilter.Contains(d.SiteId.Trim())).ToList();
            deficiencies = deficiencies.Where(d => !string.IsNullOrWhiteSpace(d.SiteId) && siteFilter.Contains(d.SiteId.Trim())).ToList();
            quarantines = quarantines.Where(q => !string.IsNullOrWhiteSpace(q.SiteId) && siteFilter.Contains(q.SiteId.Trim())).ToList();
        }

        int totalDevices = devices.Count;
        int availableDevices = devices.Count(d => d.Status == "AVAILABLE");
        int dispensedDevices = devices.Count(d => d.Status == "DISPENSED");
        int quarantinedDevices = devices.Count(d => d.Status == "QUARANTINED");
        int totalDeficiencies = deficiencies.Count;
        int openSafetyCases = deficiencies.Count(d => !string.IsNullOrEmpty(d.SafetyCaseId) && d.InvestigationStatus != "CLOSED");
        int sadeCount = deficiencies.Count(d => d.CouldLeadToSade);
        int activeQuarantines = quarantines.Count(q => q.Status == "ACTIVE");

        return new DeviceInvestigationSummaryResponse(
            StudyId: studyId,
            TotalDevices: totalDevices,
            AvailableDevices: availableDevices,
            DispensedDevices: dispensedDevices,
            QuarantinedDevices: quarantinedDevices,
            TotalDeficiencies: totalDeficiencies,
            OpenSafetyCases: openSafetyCases,
            SadeCount: sadeCount,
            ActiveQuarantines: activeQuarantines);
    }

    public async Task<(string StudyId, string SiteId)?> GetInventoryScopeAsync(
        string studyId,
        string? deviceInventoryId,
        string? scannedBarcode,
        CancellationToken ct = default)
    {
        DeviceInventoryItem? device = null;
        if (!string.IsNullOrEmpty(deviceInventoryId) && Guid.TryParse(deviceInventoryId, out var devGuid))
        {
            device = await repository.GetInventoryByIdAsync(devGuid, ct).ConfigureAwait(false);
        }
        else if (!string.IsNullOrEmpty(scannedBarcode))
        {
            var parsed = UdiParser.Parse(scannedBarcode);
            device = await repository.GetInventoryBySerialOrDiAsync(studyId, parsed.UdiDi, parsed.SerialNumber, parsed.LotNumber, ct).ConfigureAwait(false);
        }

        return device is null ? null : (device.StudyId, device.SiteId);
    }

    public async Task<DeviceQuarantineResponse?> GetQuarantineByIdAsync(Guid id, CancellationToken ct = default)
    {
        var record = await repository.GetQuarantineByIdAsync(id, ct).ConfigureAwait(false);
        return record is null ? null : MapToQuarantineResponse(record);
    }

    private static ParsedUdiResponse MapToParsedResponse(ParsedUdiResult result) => new(
        RawBarcode: result.RawBarcode,
        UdiCarrierFormat: result.UdiCarrierFormat,
        UdiDi: result.UdiDi,
        LotNumber: result.LotNumber,
        SerialNumber: result.SerialNumber,
        ExpirationDate: result.ExpirationDate,
        ManufacturingDate: result.ManufacturingDate,
        SoftwareVersion: result.SoftwareVersion,
        IsValid: result.IsValid,
        ValidationErrors: result.ValidationErrors);

    private static DeviceInventoryResponse MapToInventoryResponse(DeviceInventoryItem d) => new(
        Id: d.Id.ToString(),
        StudyId: d.StudyId,
        SiteId: d.SiteId,
        DeviceIdentifier: d.DeviceIdentifier,
        BrandName: d.BrandName,
        DeviceModel: d.DeviceModel,
        DeviceType: d.DeviceType,
        DeviceClassification: d.DeviceClassification,
        UdiDi: d.UdiDi,
        UdiPi: d.UdiPi,
        UdiCarrierFormat: d.UdiCarrierFormat,
        LotNumber: d.LotNumber,
        SerialNumber: d.SerialNumber,
        ExpirationDate: d.ExpirationDate,
        ManufacturingDate: d.ManufacturingDate,
        SoftwareVersion: d.SoftwareVersion,
        Status: d.Status,
        IsDispensationBlocked: d.IsDispensationBlocked,
        AllocatedSubjectId: d.AllocatedSubjectId,
        DispensedAt: d.DispensedAt,
        DispensedBy: d.DispensedBy,
        QuarantinedAt: d.QuarantinedAt,
        QuarantinedBy: d.QuarantinedBy,
        QuarantineReason: d.QuarantineReason,
        CreatedAt: d.CreatedAt,
        CreatedBy: d.CreatedBy,
        ReasonForChange: d.ReasonForChange,
        VersionIndex: d.VersionIndex);

    private static DeviceDeficiencyResponse MapToDeficiencyResponse(DeviceDeficiency d) => new(
        Id: d.Id.ToString(),
        StudyId: d.StudyId,
        SiteId: d.SiteId,
        SubjectId: d.SubjectId,
        DeviceInventoryId: d.DeviceInventoryId,
        UdiDi: d.UdiDi,
        LotNumber: d.LotNumber,
        SerialNumber: d.SerialNumber,
        DeviceName: d.DeviceName,
        DeficiencyType: d.DeficiencyType,
        DeficiencyDescription: d.DeficiencyDescription,
        IncidentDate: d.IncidentDate,
        AwarenessDate: d.AwarenessDate,
        CouldLeadToSade: d.CouldLeadToSade,
        PatientInvolved: d.PatientInvolved,
        HealthImpact: d.HealthImpact,
        ActionTakenDevice: d.ActionTakenDevice,
        DeviceReturnedToSponsor: d.DeviceReturnedToSponsor,
        ReturnTrackingNumber: d.ReturnTrackingNumber,
        RootCauseAnalysis: d.RootCauseAnalysis,
        SponsorEvaluation: d.SponsorEvaluation,
        QuarantineTriggered: d.QuarantineTriggered,
        QuarantineScope: d.QuarantineScope,
        SafetyCaseId: d.SafetyCaseId,
        SafetyClassification: d.SafetyClassification,
        InvestigationStatus: d.InvestigationStatus,
        CreatedAt: d.CreatedAt,
        CreatedBy: d.CreatedBy,
        ReasonForChange: d.ReasonForChange,
        VersionIndex: d.VersionIndex);

    private static DeviceQuarantineResponse MapToQuarantineResponse(DeviceQuarantineRecord q) => new(
        Id: q.Id.ToString(),
        StudyId: q.StudyId,
        SiteId: q.SiteId,
        DeficiencyId: q.DeficiencyId,
        DeviceInventoryId: q.DeviceInventoryId,
        Scope: q.Scope,
        LotNumber: q.LotNumber,
        SerialNumber: q.SerialNumber,
        Reason: q.Reason,
        Status: q.Status,
        QuarantinedAt: q.QuarantinedAt,
        QuarantinedBy: q.QuarantinedBy,
        ReleasedAt: q.ReleasedAt,
        ReleasedBy: q.ReleasedBy,
        ReleaseJustification: q.ReleaseJustification,
        CreatedAt: q.CreatedAt,
        CreatedBy: q.CreatedBy,
        ReasonForChange: q.ReasonForChange,
        VersionIndex: q.VersionIndex);
}
