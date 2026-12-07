using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;
using Cadence.Products.Allocate.Contracts;
using Cadence.Products.Allocate.Persistence;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Products.Allocate.Devices;

internal sealed partial class AllocateDeviceService
{
    public async Task<IReadOnlyList<DeviceDeficiencyResponse>> ListDeficienciesAsync(
        GxPCallerContext caller,
        string studyCode,
        string? siteCode,
        string? status,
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

        IQueryable<AllocateDeviceDeficiency> query = db.DeviceDeficiencies
            .AsNoTracking()
            .Where(d => d.TenantId == caller.TenantId && d.StudyCode == studyCode);

        if (!string.IsNullOrWhiteSpace(siteCode))
        {
            query = query.Where(d => d.SiteCode == siteCode);
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            query = query.Where(d => d.InvestigationStatus == status);
        }

        List<AllocateDeviceDeficiency> rows = await query.OrderByDescending(d => d.CreatedAt).ToListAsync(ct).ConfigureAwait(false);
        return rows.Where(d => scope.CanAccessSite(caller, d.SiteCode)).Select(MapDeficiency).ToList();
    }

    public async Task<DeviceDeficiencyResponse?> GetDeficiencyByIdAsync(
        GxPCallerContext caller,
        Guid id,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        if (caller.TenantId.IsEmpty)
        {
            return null;
        }

        AllocateDeviceDeficiency? row = await db.DeviceDeficiencies
            .AsNoTracking()
            .FirstOrDefaultAsync(d => d.TenantId == caller.TenantId && d.Id == id, ct)
            .ConfigureAwait(false);

        if (row is null || !scope.CanAccessStudy(caller, row.StudyCode) || !scope.CanAccessSite(caller, row.SiteCode))
        {
            return null;
        }

        return MapDeficiency(row);
    }

    public async Task<DeviceQuarantineResponse> InitiateQuarantineAsync(
        GxPCallerContext caller,
        DeviceQuarantineCreateRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(request);
        EnsureSiteAccess(caller, request.StudyCode, request.SiteCode);

        if (!await writeLock.IsWritableAsync(request.StudyCode, request.SiteCode, null, ct).ConfigureAwait(false))
        {
            throw new InvalidOperationException($"Site '{request.SiteCode}' in study '{request.StudyCode}' is write-locked.");
        }

        DateTimeOffset nowOffset = clock.UtcNow;
        DateTime nowUtc = nowOffset.UtcDateTime;
        string reason = string.IsNullOrWhiteSpace(request.ReasonForChange) ? request.Reason : request.ReasonForChange.Trim();

        var record = new AllocateDeviceQuarantineRecord
        {
            Id = Guid.CreateVersion7(),
            TenantId = caller.TenantId,
            StudyCode = request.StudyCode,
            SiteCode = request.SiteCode,
            DeviceInventoryId = request.DeviceInventoryId,
            Scope = request.Scope,
            LotNumber = request.LotNumber,
            SerialNumber = request.SerialNumber,
            Reason = request.Reason,
            Status = "ACTIVE",
            QuarantinedAt = nowOffset,
            QuarantinedBy = caller.ActorId,
            CreatedAt = nowUtc,
            CreatedBy = caller.ActorId,
            ReasonForChange = reason,
            VersionIndex = 1
        };

        await db.ExecuteGxPProductWriteAsync<bool>(async txCt =>
        {
            db.DeviceQuarantineRecords.Add(record);
            await ApplyDeviceQuarantineFlagsAsync(
                caller.TenantId, request.StudyCode, request.SiteCode, request.Scope,
                request.DeviceInventoryId, request.LotNumber, request.SerialNumber, request.Reason, caller.ActorId, nowOffset, txCt).ConfigureAwait(false);
            return true;
        }, ct).ConfigureAwait(false);

        await eventPublisher.PublishDeviceQuarantinedAsync(
            new DeviceQuarantinedNotification(
                record.Id, record.StudyCode, record.SiteCode, record.Scope, null,
                record.LotNumber, record.SerialNumber, record.Reason, nowOffset, caller.ActorId),
            ct).ConfigureAwait(false);

        return MapQuarantine(record);
    }

    public async Task<IReadOnlyList<DeviceQuarantineResponse>> ListQuarantinesAsync(
        GxPCallerContext caller,
        string studyCode,
        string? siteCode,
        string? status,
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

        IQueryable<AllocateDeviceQuarantineRecord> query = db.DeviceQuarantineRecords
            .AsNoTracking()
            .Where(q => q.TenantId == caller.TenantId && q.StudyCode == studyCode);

        if (!string.IsNullOrWhiteSpace(siteCode))
        {
            query = query.Where(q => q.SiteCode == siteCode);
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            query = query.Where(q => q.Status == status);
        }

        List<AllocateDeviceQuarantineRecord> rows = await query.OrderByDescending(q => q.QuarantinedAt).ToListAsync(ct).ConfigureAwait(false);
        return rows.Where(q => scope.CanAccessSite(caller, q.SiteCode)).Select(MapQuarantine).ToList();
    }

    public async Task<DeviceQuarantineResponse> ReleaseQuarantineAsync(
        GxPCallerContext caller,
        DeviceQuarantineReleaseRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(request);

        if (!Guid.TryParse(request.QuarantineId, out Guid quarantineId))
        {
            throw new ArgumentException("Provide a valid quarantine UUID.", nameof(request));
        }

        AllocateDeviceQuarantineRecord record = await db.DeviceQuarantineRecords
            .FirstOrDefaultAsync(q => q.TenantId == caller.TenantId && q.Id == quarantineId, ct)
            .ConfigureAwait(false)
            ?? throw new KeyNotFoundException($"Quarantine record '{request.QuarantineId}' was not found.");

        EnsureSiteAccess(caller, record.StudyCode, record.SiteCode);
        if (!await writeLock.IsWritableAsync(record.StudyCode, record.SiteCode, null, ct).ConfigureAwait(false))
        {
            throw new InvalidOperationException($"Site '{record.SiteCode}' in study '{record.StudyCode}' is write-locked.");
        }

        if (!string.Equals(record.Status, "ACTIVE", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"Quarantine '{record.Id}' is already '{record.Status}'.");
        }

        DateTimeOffset nowOffset = clock.UtcNow;
        string reason = string.IsNullOrWhiteSpace(request.ReasonForChange) ? request.ReleaseJustification : request.ReasonForChange.Trim();

        await db.ExecuteGxPProductWriteAsync<bool>(async txCt =>
        {
            record.Status = "RELEASED";
            record.ReleasedAt = nowOffset;
            record.ReleasedBy = caller.ActorId;
            record.ReleaseJustification = request.ReleaseJustification;
            record.ReasonForChange = reason;

            List<AllocateDeviceInventoryItem> affected = await ResolveAffectedDevices(
                caller.TenantId, record.StudyCode, record.SiteCode, record.Scope,
                record.DeviceInventoryId, record.LotNumber, record.SerialNumber, txCt).ConfigureAwait(false);

            foreach (AllocateDeviceInventoryItem item in affected.Where(i => i.Status == "QUARANTINED"))
            {
                item.Status = "AVAILABLE";
                item.IsDispensationBlocked = false;
                item.QuarantineReason = null;
                item.ReasonForChange = reason;
            }
            return true;
        }, ct).ConfigureAwait(false);

        return MapQuarantine(record);
    }

    public async Task<DeviceInvestigationSummaryResponse> GetInvestigationSummaryAsync(
        GxPCallerContext caller,
        string studyCode,
        IReadOnlySet<string>? siteFilter = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        if (caller.TenantId.IsEmpty || !scope.CanAccessStudy(caller, studyCode))
        {
            throw new UnauthorizedAccessException("Caller is outside study scope.");
        }

        List<AllocateDeviceInventoryItem> devices = await db.DeviceInventoryItems
            .AsNoTracking()
            .Where(d => d.TenantId == caller.TenantId && d.StudyCode == studyCode)
            .ToListAsync(ct)
            .ConfigureAwait(false);
        List<AllocateDeviceDeficiency> deficiencies = await db.DeviceDeficiencies
            .AsNoTracking()
            .Where(d => d.TenantId == caller.TenantId && d.StudyCode == studyCode)
            .ToListAsync(ct)
            .ConfigureAwait(false);
        List<AllocateDeviceQuarantineRecord> quarantines = await db.DeviceQuarantineRecords
            .AsNoTracking()
            .Where(q => q.TenantId == caller.TenantId && q.StudyCode == studyCode)
            .ToListAsync(ct)
            .ConfigureAwait(false);

        bool InScope(string site) =>
            scope.CanAccessSite(caller, site) && (siteFilter is null || siteFilter.Count == 0 || siteFilter.Contains(site));

        devices = devices.Where(d => InScope(d.SiteCode)).ToList();
        deficiencies = deficiencies.Where(d => InScope(d.SiteCode)).ToList();
        quarantines = quarantines.Where(q => InScope(q.SiteCode)).ToList();

        return new DeviceInvestigationSummaryResponse(
            StudyCode: studyCode,
            TotalDevices: devices.Count,
            AvailableDevices: devices.Count(d => d.Status == "AVAILABLE"),
            DispensedDevices: devices.Count(d => d.Status == "DISPENSED"),
            QuarantinedDevices: devices.Count(d => d.Status == "QUARANTINED"),
            TotalDeficiencies: deficiencies.Count,
            OpenSafetyCases: deficiencies.Count(d => !string.IsNullOrEmpty(d.SafetyCaseCode) && d.InvestigationStatus != "CLOSED"),
            SadeCount: deficiencies.Count(d => d.CouldLeadToSade),
            ActiveQuarantines: quarantines.Count(q => q.Status == "ACTIVE"));
    }

    public async Task<(string StudyCode, string SiteCode)?> GetInventoryScopeAsync(
        GxPCallerContext caller,
        string studyCode,
        string? deviceInventoryId,
        string? scannedBarcode,
        CancellationToken ct = default)
    {
        if (!string.IsNullOrWhiteSpace(deviceInventoryId) && Guid.TryParse(deviceInventoryId, out Guid id))
        {
            var row = await db.DeviceInventoryItems.AsNoTracking()
                .Where(d => d.TenantId == caller.TenantId && d.StudyCode == studyCode && d.Id == id)
                .Select(d => new { d.StudyCode, d.SiteCode })
                .FirstOrDefaultAsync(ct)
                .ConfigureAwait(false);
            if (row is not null)
            {
                return (row.StudyCode, row.SiteCode);
            }
        }

        if (!string.IsNullOrWhiteSpace(scannedBarcode))
        {
            ParsedUdiResponse parsed = UdiParser.Parse(scannedBarcode);
            var row = await db.DeviceInventoryItems.AsNoTracking()
                .Where(d => d.TenantId == caller.TenantId && d.StudyCode == studyCode
                    && (parsed.SerialNumber != null ? d.SerialNumber == parsed.SerialNumber : d.UdiDi == parsed.UdiDi))
                .Select(d => new { d.StudyCode, d.SiteCode })
                .FirstOrDefaultAsync(ct)
                .ConfigureAwait(false);
            if (row is not null)
            {
                return (row.StudyCode, row.SiteCode);
            }
        }

        return null;
    }

    public async Task<DeviceQuarantineResponse?> GetQuarantineByIdAsync(
        GxPCallerContext caller,
        Guid id,
        CancellationToken ct = default)
    {
        AllocateDeviceQuarantineRecord? row = await db.DeviceQuarantineRecords
            .AsNoTracking()
            .FirstOrDefaultAsync(q => q.TenantId == caller.TenantId && q.Id == id, ct)
            .ConfigureAwait(false);
        if (row is null || !scope.CanAccessStudy(caller, row.StudyCode) || !scope.CanAccessSite(caller, row.SiteCode))
        {
            return null;
        }

        return MapQuarantine(row);
    }

    private async Task ApplyDeviceQuarantineFlagsAsync(
        ClinicalTenantId tenantId,
        string studyCode,
        string siteCode,
        string scopeType,
        string? deviceInventoryId,
        string? lotNumber,
        string? serialNumber,
        string reason,
        string actor,
        DateTimeOffset nowOffset,
        CancellationToken ct)
    {
        List<AllocateDeviceInventoryItem> affected = await ResolveAffectedDevices(
            tenantId, studyCode, siteCode, scopeType, deviceInventoryId, lotNumber, serialNumber, ct).ConfigureAwait(false);

        foreach (AllocateDeviceInventoryItem item in affected)
        {
            item.Status = "QUARANTINED";
            item.IsDispensationBlocked = true;
            item.QuarantinedAt = nowOffset;
            item.QuarantinedBy = actor;
            item.QuarantineReason = reason;
            item.ReasonForChange = reason;
        }
    }

    private async Task<List<AllocateDeviceInventoryItem>> ResolveAffectedDevices(
        ClinicalTenantId tenantId,
        string studyCode,
        string siteCode,
        string scopeType,
        string? deviceInventoryId,
        string? lotNumber,
        string? serialNumber,
        CancellationToken ct)
    {
        IQueryable<AllocateDeviceInventoryItem> query = db.DeviceInventoryItems
            .Where(d => d.TenantId == tenantId && d.StudyCode == studyCode);

        if (string.Equals(scopeType, "LOT_ALL_SITES", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(lotNumber))
        {
            return await query.Where(d => d.LotNumber == lotNumber).ToListAsync(ct).ConfigureAwait(false);
        }

        if (string.Equals(scopeType, "LOT_AT_SITE", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(lotNumber))
        {
            return await query.Where(d => d.SiteCode == siteCode && d.LotNumber == lotNumber).ToListAsync(ct).ConfigureAwait(false);
        }

        if (!string.IsNullOrWhiteSpace(deviceInventoryId) && Guid.TryParse(deviceInventoryId, out Guid id))
        {
            return await query.Where(d => d.Id == id).ToListAsync(ct).ConfigureAwait(false);
        }

        if (!string.IsNullOrWhiteSpace(serialNumber))
        {
            return await query.Where(d => d.SiteCode == siteCode && d.SerialNumber == serialNumber).ToListAsync(ct).ConfigureAwait(false);
        }

        return [];
    }

    private static DeviceInventoryResponse MapInventory(AllocateDeviceInventoryItem d) => new(
        d.Id.ToString(), d.StudyCode, d.SiteCode, d.DeviceIdentifier, d.BrandName, d.DeviceModel,
        d.DeviceType, d.DeviceClassification, d.UdiDi, d.UdiPi, d.UdiCarrierFormat, d.LotNumber,
        d.SerialNumber, d.ExpirationDate, d.ManufacturingDate, d.SoftwareVersion, d.Status,
        d.IsDispensationBlocked, d.AllocatedSubjectCode, d.DispensedAt, d.DispensedBy,
        d.QuarantinedAt, d.QuarantinedBy, d.QuarantineReason, d.CreatedAt, d.CreatedBy,
        d.ReasonForChange, d.VersionIndex);

    private static DeviceDeficiencyResponse MapDeficiency(AllocateDeviceDeficiency d) => new(
        d.Id.ToString(), d.StudyCode, d.SiteCode, d.SubjectCode, d.DeviceInventoryId, d.UdiDi,
        d.LotNumber, d.SerialNumber, d.DeviceName, d.DeficiencyType, d.DeficiencyDescription,
        d.IncidentDate, d.AwarenessDate, d.CouldLeadToSade, d.PatientInvolved, d.HealthImpact,
        d.ActionTakenDevice, d.DeviceReturnedToSponsor, d.ReturnTrackingNumber, d.RootCauseAnalysis,
        d.SponsorEvaluation, d.QuarantineTriggered, d.QuarantineScope, d.SafetyCaseCode,
        d.SafetyClassification, d.InvestigationStatus, d.CreatedAt, d.CreatedBy,
        d.ReasonForChange, d.VersionIndex);

    private static DeviceQuarantineResponse MapQuarantine(AllocateDeviceQuarantineRecord q) => new(
        q.Id.ToString(), q.StudyCode, q.SiteCode, q.DeficiencyId, q.DeviceInventoryId, q.Scope,
        q.LotNumber, q.SerialNumber, q.Reason, q.Status, q.QuarantinedAt, q.QuarantinedBy,
        q.ReleasedAt, q.ReleasedBy, q.ReleaseJustification, q.CreatedAt, q.CreatedBy,
        q.ReasonForChange, q.VersionIndex);
}
