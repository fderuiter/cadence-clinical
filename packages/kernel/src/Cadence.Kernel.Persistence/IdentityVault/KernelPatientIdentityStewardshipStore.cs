using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Application.Identity;
using Cadence.Kernel.Domain.Clinical;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Identity;
using Cadence.Kernel.Persistence.Tenancy;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Kernel.Persistence.IdentityVault;

/// <summary>
/// Real PostgreSQL persistence backing <see cref="IPatientIdentityReadStore"/> and
/// <see cref="IPatientIdentityStewardshipStore"/> (<c>WORK-FEAT-739..745</c>).
/// Accesses <c>identity_vault.*</c> exclusively through <c>SECURITY DEFINER</c> functions and queries
/// <c>kernel.identifier_types</c> and <c>kernel.patient_moved_links</c> separately with zero cross-schema SQL joins.
/// </summary>
internal sealed class KernelPatientIdentityStewardshipStore(
    KernelTenantDbContextFactory contexts,
    IdentitySealer sealer)
    : IPatientIdentityReadStore, IPatientIdentityStewardshipStore
{
    public async Task<IReadOnlyList<IdentifierTypePolicyView>> ListIdentifierTypesAsync(
        TenantId tenant,
        CancellationToken cancellationToken)
    {
        await using var db = contexts.Create(tenant);
        var rows = await db.IdentifierTypes
            .AsNoTracking()
            .OrderBy(t => t.Code)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return [.. rows.Select(r => r.ToView())];
    }

    public async Task<IdentifierTypePolicyView?> FindIdentifierTypeByCodeAsync(
        TenantId tenant,
        string code,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return null;
        }

        var normalized = code.Trim().ToUpperInvariant();
        await using var db = contexts.Create(tenant);
        var entity = await db.IdentifierTypes
            .AsNoTracking()
            .SingleOrDefaultAsync(t => t.Code == normalized, cancellationToken)
            .ConfigureAwait(false);
        return entity?.ToView();
    }

    public async Task<IReadOnlyList<StoredPatientIdentifier>> ListIdentifiersForPatientAsync(
        TenantId tenant,
        ParticipantId participantId,
        CancellationToken cancellationToken)
    {
        await using var db = contexts.Create(tenant);
        var rows = await db.Database
            .SqlQuery<IdentifierRow>(
                $"""
                SELECT id AS "Id", participant_id AS "ParticipantId", identifier_type_id AS "IdentifierTypeId",
                       location_id AS "LocationId", uniqueness_scope AS "UniquenessScope",
                       key_id AS "KeyId", wrapped_data_key AS "WrappedDataKey", ciphertext AS "Ciphertext",
                       is_preferred AS "IsPreferred", is_voided AS "IsVoided", void_reason AS "VoidReason",
                       voided_by AS "VoidedBy", voided_at AS "VoidedAt", recorded_at AS "RecordedAt", erased_at AS "ErasedAt"
                FROM identity_vault.list_patient_identifiers({participantId.Value})
                """)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return [.. rows.Select(ToStored)];
    }

    public async Task<StoredPatientIdentifier?> FindIdentifierAsync(
        TenantId tenant,
        Guid identifierId,
        CancellationToken cancellationToken)
    {
        await using var db = contexts.Create(tenant);
        var row = await db.Database
            .SqlQuery<IdentifierRow>(
                $"""
                SELECT id AS "Id", participant_id AS "ParticipantId", identifier_type_id AS "IdentifierTypeId",
                       location_id AS "LocationId", uniqueness_scope AS "UniquenessScope",
                       key_id AS "KeyId", wrapped_data_key AS "WrappedDataKey", ciphertext AS "Ciphertext",
                       is_preferred AS "IsPreferred", is_voided AS "IsVoided", void_reason AS "VoidReason",
                       voided_by AS "VoidedBy", voided_at AS "VoidedAt", recorded_at AS "RecordedAt", erased_at AS "ErasedAt"
                FROM identity_vault.get_patient_identifier({identifierId})
                """)
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        return row is null ? null : ToStored(row);
    }

    public async Task<ParticipantId?> FindActiveDuplicateIdentifierAsync(
        TenantId tenant,
        Guid identifierTypeId,
        IdentifierUniquenessScope scope,
        Guid? locationId,
        byte[] valueBlindIndex,
        CancellationToken cancellationToken)
    {
        if (scope == IdentifierUniquenessScope.None)
        {
            return null;
        }

        var scopeToken = scope == IdentifierUniquenessScope.Global ? "global" : "location";
        await using var db = contexts.Create(tenant);
        var found = await db.Database
            .SqlQuery<Guid?>(
                $"SELECT identity_vault.find_active_duplicate_identifier({identifierTypeId}, {scopeToken}, {locationId}, {valueBlindIndex}) AS \"Value\"")
            .SingleAsync(cancellationToken)
            .ConfigureAwait(false);
        return found is { } id ? ParticipantId.FromGuid(id) : null;
    }

    public async Task<StoredPatientStewardshipState?> GetStewardshipStateAsync(
        TenantId tenant,
        ParticipantId participantId,
        CancellationToken cancellationToken)
    {
        await using var db = contexts.Create(tenant);
        var row = await db.Database
            .SqlQuery<StewardshipRow>(
                $"""
                SELECT participant_id AS "ParticipantId", is_voided AS "IsVoided",
                       superseded_by_participant_id AS "SupersededByParticipantId",
                       void_reason AS "VoidReason", voided_at AS "VoidedAt"
                FROM identity_vault.get_patient_stewardship_state({participantId.Value})
                """)
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (row is null)
        {
            return null;
        }

        var supersededBy = row.SupersededByParticipantId is { } sup ? ParticipantId.FromGuid(sup) : (ParticipantId?)null;
        return new StoredPatientStewardshipState(
            ParticipantId.FromGuid(row.ParticipantId),
            row.IsVoided,
            supersededBy,
            row.VoidReason,
            row.VoidedAt);
    }

    public async Task<ParticipantId> ResolveCanonicalParticipantAsync(
        TenantId tenant,
        ParticipantId participantId,
        CancellationToken cancellationToken)
    {
        await using var db = contexts.Create(tenant);
        var current = participantId;
        var visited = new HashSet<ParticipantId> { current };

        for (var hop = 0; hop < 16; hop++)
        {
            var next = await db.PatientMovedLinks
                .AsNoTracking()
                .Where(l => l.RecordKind == "ParticipantIdentity" && l.FromParticipantId == current)
                .OrderByDescending(l => l.MovedAt)
                .Select(l => (ParticipantId?)l.ToParticipantId)
                .FirstOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);

            if (next is not { } target || !visited.Add(target))
            {
                break;
            }

            current = target;
        }

        return current;
    }

    public async Task<IReadOnlyList<ParticipantId>> SearchActivePatientsAsync(
        TenantId tenant,
        IReadOnlyList<byte[]> nameTokenHashes,
        IReadOnlyList<byte[]> identifierHashes,
        Guid? identifierTypeId,
        Guid? locationId,
        int limit,
        CancellationToken cancellationToken)
    {
        var nameArray = nameTokenHashes.Count > 0 ? nameTokenHashes.ToArray() : null;
        var idArray = identifierHashes.Count > 0 ? identifierHashes.ToArray() : null;
        if (nameArray is null && idArray is null)
        {
            return [];
        }

        await using var db = contexts.Create(tenant);
        var ids = await db.Database
            .SqlQuery<Guid>(
                $"""
                SELECT p AS "Value"
                FROM identity_vault.search_active_patients({nameArray}, {idArray}, {identifierTypeId}, {locationId}, {limit}) AS p
                """)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return [.. ids.Select(ParticipantId.FromGuid)];
    }

    async Task<PatientIdentifierRecord?> IPatientIdentityStewardshipStore.FindIdentifierAsync(
        TenantId tenantId,
        Guid identifierId,
        CancellationToken ct)
    {
        var stored = await FindIdentifierAsync(tenantId, identifierId, ct).ConfigureAwait(false);
        if (stored is null || stored.KeyId is null || stored.WrappedDataKey is null || stored.Ciphertext is null)
        {
            return null;
        }

        await using var db = contexts.Create(tenantId);
        var policy = await db.IdentifierTypes
            .AsNoTracking()
            .SingleOrDefaultAsync(p => p.Id == stored.IdentifierTypeId, ct)
            .ConfigureAwait(false);
        var unsealed = sealer.UnsealPatientIdentifier(
            tenantId,
            stored.IdentifierId,
            stored.KeyId,
            stored.WrappedDataKey,
            stored.Ciphertext);
        var record = new PatientIdentifierRecord(
            stored.IdentifierId,
            tenantId,
            stored.ParticipantId,
            policy?.Code ?? stored.IdentifierTypeId.ToString("D"),
            unsealed);
        if (stored.IsVoided && stored.VoidedAt is { } at)
        {
            record.Withdraw(stored.VoidReason ?? string.Empty, stored.VoidedBy ?? string.Empty, at);
        }

        return record;
    }

    async Task<ParticipantId?> IPatientIdentityStewardshipStore.FindActivePatientByIdentifierAsync(
        TenantId tenantId,
        string identifierType,
        string value,
        CancellationToken ct)
    {
        var policy = await FindIdentifierTypeByCodeAsync(tenantId, identifierType, ct).ConfigureAwait(false);
        if (policy is null || string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var hash = sealer.IdentifierBlindIndex(tenantId, policy.Id, IdentifierValueValidator.Normalize(value));
        var matches = await SearchActivePatientsAsync(tenantId, [], [hash], policy.Id, locationId: null, limit: 1, ct)
            .ConfigureAwait(false);
        return matches.Count > 0 ? matches[0] : null;
    }

    async Task<PatientStewardshipRecord?> IPatientIdentityStewardshipStore.FindPatientAsync(
        TenantId tenantId,
        ParticipantId participantId,
        CancellationToken ct)
    {
        await using var db = contexts.Create(tenantId);
        var exists = await db.Participants
            .AsNoTracking()
            .AnyAsync(p => p.Id == participantId, ct)
            .ConfigureAwait(false);
        if (!exists)
        {
            return null;
        }

        var state = await GetStewardshipStateAsync(tenantId, participantId, ct).ConfigureAwait(false);
        var record = new PatientStewardshipRecord(tenantId, participantId);
        if (state is { IsVoided: true, SupersededByParticipantId: { } sup, VoidedAt: { } at })
        {
            record.SupersedeBy(sup, state.VoidReason ?? string.Empty, at);
        }

        return record;
    }

    Task<IReadOnlyList<ClinicalVisit>> IPatientIdentityStewardshipStore.ListVisitsForPatientAsync(
        TenantId tenantId,
        ParticipantId participantId,
        CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<ClinicalVisit>>([]);

    Task<IReadOnlyList<ClinicalEncounter>> IPatientIdentityStewardshipStore.ListEncountersForPatientAsync(
        TenantId tenantId,
        ParticipantId participantId,
        CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<ClinicalEncounter>>([]);

    Task<IReadOnlyList<PatientObservationLink>> IPatientIdentityStewardshipStore.ListObservationsForPatientAsync(
        TenantId tenantId,
        ParticipantId participantId,
        CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<PatientObservationLink>>([]);

    async Task IPatientIdentityStewardshipStore.SaveIdentifierAsync(PatientIdentifierRecord identifier, CancellationToken ct)
    {
        if (!identifier.IsVoided)
        {
            return;
        }

        await using var db = contexts.Create(identifier.TenantId);
        await db.Database.ExecuteSqlAsync(
            $"SELECT identity_vault.withdraw_patient_identifier({identifier.Id}, {identifier.VoidReason}, {identifier.VoidedBy}, {identifier.VoidedAt})",
            ct).ConfigureAwait(false);
    }

    async Task IPatientIdentityStewardshipStore.CommitConsolidationAsync(
        TenantId tenantId,
        PatientStewardshipRecord duplicate,
        IReadOnlyList<ClinicalVisit> movedVisits,
        IReadOnlyList<ClinicalEncounter> movedEncounters,
        IReadOnlyList<PatientObservationLink> movedObservations,
        IReadOnlyList<MovedRecordLink> movedLinks,
        CancellationToken ct)
    {
        await using var db = contexts.Create(tenantId);
#pragma warning disable RS0030 // Kernel contexts register no retrying execution strategy (KernelDatabase.UseKernelNpgsql).
        await using var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
#pragma warning restore RS0030
        foreach (var link in movedLinks)
        {
            var id = Guid.CreateVersion7();
            var createdAt = link.MovedAt.UtcDateTime;
            const string reason = "Duplicate patient consolidation";
            const long versionIndex = 1L;
            await db.Database.ExecuteSqlAsync(
                $"""
                INSERT INTO kernel.patient_moved_links
                    (id, tenant_id, record_kind, record_id, from_participant_id, to_participant_id,
                     moved_by, moved_at, created_at, created_by, reason_for_change, version_index)
                VALUES
                    ({id}, {tenantId.Value}, {link.RecordKind}, {link.RecordId},
                     {link.FromParticipantId.Value}, {link.ToParticipantId.Value},
                     {link.MovedBy}, {link.MovedAt}, {createdAt}, {link.MovedBy}, {reason}, {versionIndex})
                """,
                ct).ConfigureAwait(false);
        }

        await db.Database.ExecuteSqlAsync(
            $"SELECT identity_vault.put_patient_stewardship_state({duplicate.ParticipantId.Value}, {duplicate.IsVoided}, {duplicate.SupersededByParticipantId?.Value}, {duplicate.VoidReason}, {duplicate.VoidedAt})",
            ct).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
    }

    private static StoredPatientIdentifier ToStored(IdentifierRow r) =>
        new(
            r.Id,
            ParticipantId.FromGuid(r.ParticipantId),
            r.IdentifierTypeId,
            r.LocationId,
            r.UniquenessScope,
            r.KeyId,
            r.WrappedDataKey,
            r.Ciphertext,
            r.IsPreferred,
            r.IsVoided,
            r.VoidReason,
            r.VoidedBy,
            r.VoidedAt,
            r.RecordedAt,
            r.ErasedAt);

    private sealed record IdentifierRow(
        Guid Id,
        Guid ParticipantId,
        Guid IdentifierTypeId,
        Guid? LocationId,
        string UniquenessScope,
        string? KeyId,
        byte[]? WrappedDataKey,
        byte[]? Ciphertext,
        bool IsPreferred,
        bool IsVoided,
        string? VoidReason,
        string? VoidedBy,
        DateTimeOffset? VoidedAt,
        DateTimeOffset RecordedAt,
        DateTimeOffset? ErasedAt);

    private sealed record StewardshipRow(
        Guid ParticipantId,
        bool IsVoided,
        Guid? SupersededByParticipantId,
        string? VoidReason,
        DateTimeOffset? VoidedAt);
}
