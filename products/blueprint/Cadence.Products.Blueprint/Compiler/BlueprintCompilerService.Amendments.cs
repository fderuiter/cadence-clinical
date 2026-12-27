using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Database.Tenancy;
using Cadence.Products.Blueprint.Contracts;
using Cadence.Products.Blueprint.Persistence;

using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace Cadence.Products.Blueprint.Compiler;

public sealed partial class BlueprintCompilerService
{
    /// <summary>
    /// Saves a record and its Merkle audit entry in one transaction, so neither exists without the other.
    /// </summary>
    private async Task<string> WriteWithAuditAsync(
        GxPAuditEntryInput auditInput,
        Action<string> addRecord,
        Func<CancellationToken, Task>? beforeWrite,
        CancellationToken cancellationToken)
    {
        try
        {
            return await _db.ExecuteGxPProductWriteAsync(
                async ct =>
                {
                    if (beforeWrite is not null)
                    {
                        await beforeWrite(ct).ConfigureAwait(false);
                    }

                    GxPAuditChainEntry auditEntry = await _auditService.StageAppendAsync(_db, auditInput, ct).ConfigureAwait(false);
                    addRecord(auditEntry.BlockHash);
                    return auditEntry.BlockHash;
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            // Drop the staged entry and record so a retry on this context does not save them twice.
            _db.ChangeTracker.Clear();
            throw;
        }
    }

    private async Task EnsureStudyWritableAsync(ClinicalStudyId studyKey, CancellationToken cancellationToken)
    {
        if (_writeLock is not null
            && !await _writeLock.IsWritableAsync(studyKey.ToString(), null, null, cancellationToken).ConfigureAwait(false))
        {
            throw new BlueprintSimulationException(
                BlueprintStudyWriteLock.ErrorCode,
                StatusCodes.Status423Locked,
                BlueprintStudyWriteLock.Message);
        }
    }

    /// <summary>
    /// Finds the Kernel versions an assessment is about. An amended build named by id must belong to the study and carry
    /// the target label; without one, the newest promoted build with the target label is used.
    /// </summary>
    private async Task<BlueprintAmendmentScope> ResolveAmendmentScopeAsync(
        AmendmentImpactRequest request,
        string baselineVersion,
        string targetVersion,
        CancellationToken cancellationToken)
    {
        Guid? requested = request.KernelProtocolVersionId is { } explicitId && explicitId != Guid.Empty ? explicitId : null;
        bool namesBuild = false;
        if (request.TargetBuildId is { } buildId && buildId != Guid.Empty)
        {
            namesBuild = true;
            var build = await _db.ProtocolBuilds
                .AsNoTracking()
                .Where(b => b.TenantId == request.TenantKey && b.StudyKey == request.StudyKey && b.Id == buildId)
                .Select(b => new { b.ProtocolVersion, b.KernelProtocolVersionId })
                .FirstOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false)
                ?? throw new BlueprintSimulationException(
                    "BLUEPRINT.BUILD_NOT_FOUND",
                    StatusCodes.Status404NotFound,
                    $"Blueprint compilation build '{buildId:D}' was not found.");
            if (!string.Equals(build.ProtocolVersion, targetVersion, StringComparison.Ordinal))
            {
                throw BlueprintAmendmentScope.Mismatch(
                    "BLUEPRINT.AMENDMENT_TARGET_MISMATCH",
                    $"Build '{buildId:D}' is version '{build.ProtocolVersion}', not target version '{targetVersion}'.");
            }

            if (requested is not null && requested != build.KernelProtocolVersionId)
            {
                throw BlueprintAmendmentScope.Mismatch(
                    "BLUEPRINT.AMENDMENT_TARGET_MISMATCH",
                    $"Build '{buildId:D}' was not promoted to the requested Kernel protocol version.");
            }

            requested = build.KernelProtocolVersionId;
        }

        var promoted = await _db.ProtocolBuilds
            .AsNoTracking()
            .Where(b => b.TenantId == request.TenantKey
                && b.StudyKey == request.StudyKey
                && b.KernelProtocolVersionId != null
                && (b.ProtocolVersion == baselineVersion || b.ProtocolVersion == targetVersion))
            .OrderByDescending(b => b.PromotedAtUtc)
            .ThenByDescending(b => b.CompiledAtUtc)
            .ThenByDescending(b => b.Id)
            .Select(b => new { b.ProtocolVersion, KernelVersionId = b.KernelProtocolVersionId!.Value })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        List<Guid> targets = [.. promoted.Where(b => b.ProtocolVersion == targetVersion).Select(b => b.KernelVersionId)];
        if (requested is null && !namesBuild && targets.Count > 0)
        {
            requested = targets[0];
        }

        return new BlueprintAmendmentScope(
            requested,
            promoted.Where(b => b.ProtocolVersion == baselineVersion).Select(b => b.KernelVersionId).ToHashSet(),
            targets.ToHashSet());
    }

    /// <summary>Reads each assessment's reasons from the audit entry it committed with, keyed by block hash.</summary>
    private async Task<Dictionary<string, IReadOnlyList<string>>> ReadRecordedRiskReasonsAsync(
        ClinicalTenantId tenantKey,
        List<BlueprintAmendmentImpact> rows,
        CancellationToken cancellationToken)
    {
        string[] hashes = [.. rows.Select(static r => r.AuditBlockHash)];
        var entries = await _db.AuditLogEntries
            .AsNoTracking()
            .Where(e => EF.Property<ClinicalTenantId>(e, StandaloneTenantModelExtensions.TenantPropertyName) == tenantKey
                && hashes.Contains(e.BlockHash))
            .Select(e => new { e.BlockHash, e.ChangesJson })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var reasons = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            if (string.IsNullOrWhiteSpace(entry.ChangesJson))
            {
                continue;
            }

            using JsonDocument payload = JsonDocument.Parse(entry.ChangesJson);
            if (payload.RootElement.TryGetProperty("evidence_risk_reasons", out JsonElement recorded))
            {
                reasons[entry.BlockHash] = recorded.Deserialize<string[]>() ?? [];
            }
        }

        return reasons;
    }

    /// <summary>
    /// The reasons recorded with an assessment. One saved before reasons were recorded may have claimed preservation
    /// with nothing examined, or with collected values depending on the change, so its verdict is never repeated.
    /// </summary>
    private static IReadOnlyList<string> RiskReasonsOf(
        BlueprintAmendmentImpact row,
        Dictionary<string, IReadOnlyList<string>> recordedReasons)
    {
        if (recordedReasons.TryGetValue(row.AuditBlockHash, out IReadOnlyList<string>? recorded))
        {
            return recorded;
        }

        return row.SimulationResultHash is null ? [BlueprintEvidenceRisk.NotAssessed] : [BlueprintEvidenceRisk.EarlierRule];
    }
}
