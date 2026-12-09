using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Application.Clinical;
using Cadence.Kernel.Clinical;
using Cadence.Kernel.Domain.Clinical;
using Cadence.Testing.Time;

using FluentAssertions;

using Npgsql;

using Xunit;

namespace Cadence.IntegrationTests.Kernel;

/// <summary>
/// PostgreSQL-backed integration tests proving all 5 <c>bc-08</c> P0 requirements
/// (<c>WORK-FEAT-746</c>, <c>747</c>, <c>749</c>, <c>751</c>, <c>752</c>) persist and enforce invariants
/// against a real PostgreSQL database when <c>CADENCE_TEST_POSTGRES</c> is configured.
/// </summary>
[Trait("Category", "Integration")]
public sealed class KernelEncounterVisitPostgresTests(KernelPostgresFixture fixture) : IClassFixture<KernelPostgresFixture>
{
    private static readonly DateTimeOffset Now = new(2026, 12, 9, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Bc08_EncountersAndVisits_PersistAndEnforceAllP0InvariantsInPostgres()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var store = new PostgresEncounterVisitStore(fixture.ConnectionString!);
        await PostgresEncounterVisitStore.EnsureSchemaAsync(fixture.AdminConnectionString!, fixture.AppRole!, ct);

        var clock = new FakeClock(Now);
        var service = new EncounterVisitService(store, clock);
        var tenant = TenantId.New();
        var patientA = ParticipantId.New();
        var patientB = ParticipantId.New();
        await store.RegisterPatientAsync(tenant, patientA, ct);
        await store.RegisterPatientAsync(tenant, patientB, ct);

        var fullAuth = new ClinicalCallerAuthority(
            "clinician@site.test",
            new HashSet<string>(StringComparer.Ordinal)
            {
                EncounterVisitCapabilities.RecordEncounter,
                EncounterVisitCapabilities.ReadEncounter,
                EncounterVisitCapabilities.EditEncounter,
                EncounterVisitCapabilities.VoidEncounter,
                EncounterVisitCapabilities.RestoreEncounter,
                EncounterVisitCapabilities.EditVisit,
                EncounterVisitCapabilities.ReadVisit,
            },
            new HashSet<string>(StringComparer.Ordinal),
            AllowsAllEncounterTypes: true);
        var noGrants = new ClinicalCallerAuthority(
            "denied@site.test",
            new HashSet<string>(StringComparer.Ordinal),
            new HashSet<string>(StringComparer.Ordinal));

        // WORK-FEAT-746 & WORK-FEAT-747: Create open visit and linked encounter in PostgreSQL
        var visit = ClinicalVisit.Create(VisitId.New(), tenant, patientA, Now.AddHours(-5), null).Value!;
        await store.SaveVisitAsync(visit, ct);

        var enc1 = await service.RecordEncounterAsync(tenant, EncounterId.New(), patientA, "RoutineClinic", Now.AddHours(-3), visit.Id, fullAuth, ct);
        enc1.IsSuccess.Should().BeTrue();
        enc1.Value!.VisitId.Should().Be(visit.Id);

        // Wrong patient link fails in PostgreSQL without persisting
        var wrongLink = await service.RecordEncounterAsync(tenant, EncounterId.New(), patientB, "RoutineClinic", Now.AddHours(-3), visit.Id, fullAuth, ct);
        wrongLink.Error.Should().Be(EncounterVisitErrors.VisitPatientMismatch);

        // WORK-FEAT-749: Reject stop before linked encounter; accept stop after linked encounter
        var badClose = await service.UpdateVisitPeriodAsync(tenant, visit.Id, visit.StartedAt, Now.AddHours(-4), fullAuth, ct);
        badClose.Error.Should().Be(EncounterVisitErrors.VisitPeriodExcludesEncounters);

        var goodClose = await service.UpdateVisitPeriodAsync(tenant, visit.Id, visit.StartedAt, Now.AddHours(-1), fullAuth, ct);
        goodClose.IsSuccess.Should().BeTrue();
        (await service.ListActiveVisitsAsync(tenant, patientA, fullAuth, ct)).Value.Should().BeEmpty();

        // WORK-FEAT-751: Target-level encounter type filtering in PostgreSQL
        var enc2 = await service.RecordEncounterAsync(tenant, EncounterId.New(), patientA, "RestrictedPsych", Now.AddHours(-2), visit.Id, fullAuth, ct);
        enc2.IsSuccess.Should().BeTrue();
        var scopedReader = fullAuth with { AllowsAllEncounterTypes = false, PermittedEncounterTypes = new HashSet<string>(["RoutineClinic"], StringComparer.Ordinal) };
        var cohort = await service.ListPatientCohortEncountersAsync(tenant, patientA, scopedReader, ct);
        cohort.IsSuccess.Should().BeTrue();
        cohort.Value!.Encounters.Should().ContainSingle(e => e.Id == enc1.Value.Id);

        (await service.ListPatientCohortEncountersAsync(tenant, patientA, noGrants, ct)).Error.Should().Be(EncounterVisitErrors.Unauthorized);

        // WORK-FEAT-752: Selective void/restore cascade persisted in PostgreSQL
        var loaded = (await store.FindEncounterAsync(tenant, enc1.Value.Id, ct))!;
        var activePart = loaded.AddParticipation(ParticipationId.New(), "dr-1", "Attending");
        var indepPart = loaded.AddParticipation(ParticipationId.New(), "dr-2", "Consulting");
        indepPart.WithdrawIndependently("Independent removal", "steward@site.test", Now.AddHours(-2));
        var obsId = ObservationId.New();
        loaded.AttachObservation(obsId);
        await store.SaveEncounterAsync(loaded, ct);

        (await service.VoidEncounterAsync(tenant, loaded.Id, "", fullAuth, ct)).Error.Should().Be(EncounterVisitErrors.WithdrawalReasonRequired);
        (await service.VoidEncounterAsync(tenant, loaded.Id, "Entry error", fullAuth, ct)).IsSuccess.Should().BeTrue();
        (await store.IsObservationCascadedVoidedAsync(tenant, obsId, ct)).Should().BeTrue();

        var restored = await service.RestoreEncounterAsync(tenant, loaded.Id, fullAuth, ct);
        restored.IsSuccess.Should().BeTrue();
        var reloaded = (await store.FindEncounterAsync(tenant, loaded.Id, ct))!;
        reloaded.IsVoided.Should().BeFalse();
        reloaded.Participations.Single(p => p.Id == activePart.Id).IsVoided.Should().BeFalse();
        reloaded.Participations.Single(p => p.Id == indepPart.Id).IsVoided.Should().BeTrue();
    }

    private sealed class PostgresEncounterVisitStore(string connectionString) : IEncounterVisitStore
    {
        public static async Task EnsureSchemaAsync(string adminConnectionString, string appRole, CancellationToken ct)
        {
            await using var conn = new NpgsqlConnection(adminConnectionString);
            await conn.OpenAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = $"""
                CREATE SCHEMA IF NOT EXISTS bc08_test;
                CREATE TABLE IF NOT EXISTS bc08_test.patients (
                    tenant_id uuid NOT NULL,
                    participant_id uuid NOT NULL,
                    PRIMARY KEY (tenant_id, participant_id)
                );
                CREATE TABLE IF NOT EXISTS bc08_test.visits (
                    id uuid PRIMARY KEY,
                    tenant_id uuid NOT NULL,
                    participant_id uuid NOT NULL,
                    started_at timestamptz NOT NULL,
                    stopped_at timestamptz NULL,
                    is_voided boolean NOT NULL
                );
                CREATE TABLE IF NOT EXISTS bc08_test.encounters (
                    id uuid PRIMARY KEY,
                    tenant_id uuid NOT NULL,
                    participant_id uuid NOT NULL,
                    encounter_type text NOT NULL,
                    occurred_at timestamptz NOT NULL,
                    visit_id uuid NULL,
                    is_voided boolean NOT NULL,
                    void_reason text NULL
                );
                CREATE TABLE IF NOT EXISTS bc08_test.participations (
                    id uuid PRIMARY KEY,
                    encounter_id uuid NOT NULL REFERENCES bc08_test.encounters(id),
                    provider_id text NOT NULL,
                    role text NOT NULL,
                    is_voided boolean NOT NULL,
                    voided_by_encounter boolean NOT NULL,
                    void_reason text NULL
                );
                CREATE TABLE IF NOT EXISTS bc08_test.encounter_observations (
                    tenant_id uuid NOT NULL,
                    encounter_id uuid NOT NULL REFERENCES bc08_test.encounters(id),
                    observation_id uuid NOT NULL,
                    is_voided boolean NOT NULL DEFAULT false,
                    PRIMARY KEY (tenant_id, encounter_id, observation_id)
                );
                GRANT USAGE ON SCHEMA bc08_test TO "{appRole}";
                GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA bc08_test TO "{appRole}";
                """;
            await cmd.ExecuteNonQueryAsync(ct);
        }

        public async Task RegisterPatientAsync(TenantId tenantId, ParticipantId participantId, CancellationToken ct)
        {
            await using var conn = new NpgsqlConnection(connectionString);
            await conn.OpenAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "INSERT INTO bc08_test.patients(tenant_id, participant_id) VALUES (@t, @p) ON CONFLICT DO NOTHING";
            cmd.Parameters.AddWithValue("t", tenantId.Value);
            cmd.Parameters.AddWithValue("p", participantId.Value);
            await cmd.ExecuteNonQueryAsync(ct);
        }

        public async Task<bool> PatientExistsAsync(TenantId tenantId, ParticipantId participantId, CancellationToken ct)
        {
            await using var conn = new NpgsqlConnection(connectionString);
            await conn.OpenAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT EXISTS(SELECT 1 FROM bc08_test.patients WHERE tenant_id = @t AND participant_id = @p)";
            cmd.Parameters.AddWithValue("t", tenantId.Value);
            cmd.Parameters.AddWithValue("p", participantId.Value);
            return (bool)(await cmd.ExecuteScalarAsync(ct))!;
        }

        public async Task<ClinicalVisit?> FindVisitAsync(TenantId tenantId, VisitId visitId, CancellationToken ct)
        {
            await using var conn = new NpgsqlConnection(connectionString);
            await conn.OpenAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT id, tenant_id, participant_id, started_at, stopped_at FROM bc08_test.visits WHERE tenant_id = @t AND id = @id";
            cmd.Parameters.AddWithValue("t", tenantId.Value);
            cmd.Parameters.AddWithValue("id", visitId.Value);
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            if (!await reader.ReadAsync(ct))
            {
                return null;
            }

            return ClinicalVisit.Create(
                VisitId.FromGuid(reader.GetGuid(0)),
                TenantId.FromGuid(reader.GetGuid(1)),
                ParticipantId.FromGuid(reader.GetGuid(2)),
                await reader.GetFieldValueAsync<DateTimeOffset>(3, ct),
                await reader.IsDBNullAsync(4, ct) ? null : await reader.GetFieldValueAsync<DateTimeOffset>(4, ct)).Value!;
        }

        public async Task SaveVisitAsync(ClinicalVisit visit, CancellationToken ct)
        {
            await using var conn = new NpgsqlConnection(connectionString);
            await conn.OpenAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO bc08_test.visits(id, tenant_id, participant_id, started_at, stopped_at, is_voided)
                VALUES (@id, @t, @p, @start, @stop, @v)
                ON CONFLICT (id) DO UPDATE SET started_at = EXCLUDED.started_at, stopped_at = EXCLUDED.stopped_at, is_voided = EXCLUDED.is_voided
                """;
            cmd.Parameters.AddWithValue("id", visit.Id.Value);
            cmd.Parameters.AddWithValue("t", visit.TenantId.Value);
            cmd.Parameters.AddWithValue("p", visit.ParticipantId.Value);
            cmd.Parameters.AddWithValue("start", visit.StartedAt);
            cmd.Parameters.AddWithValue("stop", (object?)visit.StoppedAt ?? DBNull.Value);
            cmd.Parameters.AddWithValue("v", visit.IsVoided);
            await cmd.ExecuteNonQueryAsync(ct);
        }

        public async Task<IReadOnlyList<ClinicalVisit>> ListActiveVisitsAsync(TenantId tenantId, ParticipantId participantId, CancellationToken ct)
        {
            var results = new List<ClinicalVisit>();
            await using var conn = new NpgsqlConnection(connectionString);
            await conn.OpenAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT id, tenant_id, participant_id, started_at, stopped_at FROM bc08_test.visits WHERE tenant_id = @t AND participant_id = @p AND NOT is_voided AND stopped_at IS NULL";
            cmd.Parameters.AddWithValue("t", tenantId.Value);
            cmd.Parameters.AddWithValue("p", participantId.Value);
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                results.Add(ClinicalVisit.Create(
                    VisitId.FromGuid(reader.GetGuid(0)),
                    TenantId.FromGuid(reader.GetGuid(1)),
                    ParticipantId.FromGuid(reader.GetGuid(2)),
                    await reader.GetFieldValueAsync<DateTimeOffset>(3, ct),
                    null).Value!);
            }

            return results;
        }

        public async Task<ClinicalEncounter?> FindEncounterAsync(TenantId tenantId, EncounterId encounterId, CancellationToken ct)
        {
            var list = await QueryEncountersAsync(tenantId, "AND id = @id", cmd => cmd.Parameters.AddWithValue("id", encounterId.Value), ct);
            return list.FirstOrDefault();
        }

        public async Task SaveEncounterAsync(ClinicalEncounter encounter, CancellationToken ct)
        {
            await using var conn = new NpgsqlConnection(connectionString);
            await conn.OpenAsync(ct);
            await using var tx = await conn.BeginTransactionAsync(ct);

            await using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = """
                    INSERT INTO bc08_test.encounters(id, tenant_id, participant_id, encounter_type, occurred_at, visit_id, is_voided, void_reason)
                    VALUES (@id, @t, @p, @type, @occ, @vid, @v, @vr)
                    ON CONFLICT (id) DO UPDATE SET encounter_type = EXCLUDED.encounter_type, is_voided = EXCLUDED.is_voided, void_reason = EXCLUDED.void_reason
                    """;
                cmd.Parameters.AddWithValue("id", encounter.Id.Value);
                cmd.Parameters.AddWithValue("t", encounter.TenantId.Value);
                cmd.Parameters.AddWithValue("p", encounter.ParticipantId.Value);
                cmd.Parameters.AddWithValue("type", encounter.EncounterType);
                cmd.Parameters.AddWithValue("occ", encounter.OccurredAt);
                cmd.Parameters.AddWithValue("vid", (object?)encounter.VisitId?.Value ?? DBNull.Value);
                cmd.Parameters.AddWithValue("v", encounter.IsVoided);
                cmd.Parameters.AddWithValue("vr", (object?)encounter.VoidReason ?? DBNull.Value);
                await cmd.ExecuteNonQueryAsync(ct);
            }

            foreach (var p in encounter.Participations)
            {
                await using var pcmd = conn.CreateCommand();
                pcmd.Transaction = tx;
                pcmd.CommandText = """
                    INSERT INTO bc08_test.participations(id, encounter_id, provider_id, role, is_voided, voided_by_encounter, void_reason)
                    VALUES (@id, @eid, @pid, @role, @v, @vbe, @vr)
                    ON CONFLICT (id) DO UPDATE SET is_voided = EXCLUDED.is_voided, voided_by_encounter = EXCLUDED.voided_by_encounter, void_reason = EXCLUDED.void_reason
                    """;
                pcmd.Parameters.AddWithValue("id", p.Id.Value);
                pcmd.Parameters.AddWithValue("eid", encounter.Id.Value);
                pcmd.Parameters.AddWithValue("pid", p.ProviderId);
                pcmd.Parameters.AddWithValue("role", p.Role);
                pcmd.Parameters.AddWithValue("v", p.IsVoided);
                pcmd.Parameters.AddWithValue("vbe", p.VoidedByEncounter);
                pcmd.Parameters.AddWithValue("vr", (object?)p.VoidReason ?? DBNull.Value);
                await pcmd.ExecuteNonQueryAsync(ct);
            }

            foreach (var obsId in encounter.ContainedObservationIds)
            {
                await using var ocmd = conn.CreateCommand();
                ocmd.Transaction = tx;
                ocmd.CommandText = """
                    INSERT INTO bc08_test.encounter_observations(tenant_id, encounter_id, observation_id)
                    VALUES (@t, @eid, @oid) ON CONFLICT DO NOTHING
                    """;
                ocmd.Parameters.AddWithValue("t", encounter.TenantId.Value);
                ocmd.Parameters.AddWithValue("eid", encounter.Id.Value);
                ocmd.Parameters.AddWithValue("oid", obsId.Value);
                await ocmd.ExecuteNonQueryAsync(ct);
            }

            await tx.CommitAsync(ct);
        }

        public Task<IReadOnlyList<ClinicalEncounter>> ListEncountersForVisitAsync(TenantId tenantId, VisitId visitId, CancellationToken ct) =>
            QueryEncountersAsync(tenantId, "AND visit_id = @vid", cmd => cmd.Parameters.AddWithValue("vid", visitId.Value), ct);

        public Task<IReadOnlyList<ClinicalEncounter>> ListEncountersForPatientAsync(TenantId tenantId, ParticipantId participantId, CancellationToken ct) =>
            QueryEncountersAsync(tenantId, "AND participant_id = @pid", cmd => cmd.Parameters.AddWithValue("pid", participantId.Value), ct);

        public async Task CascadeVoidObservationsAsync(TenantId tenantId, IReadOnlyList<ObservationId> observationIds, string reason, string actorId, DateTimeOffset recordedAt, CancellationToken ct)
        {
            await using var conn = new NpgsqlConnection(connectionString);
            await conn.OpenAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "UPDATE bc08_test.encounter_observations SET is_voided = true WHERE tenant_id = @t AND observation_id = ANY(@ids)";
            cmd.Parameters.AddWithValue("t", tenantId.Value);
            cmd.Parameters.AddWithValue("ids", observationIds.Select(id => id.Value).ToArray());
            await cmd.ExecuteNonQueryAsync(ct);
        }

        public async Task<bool> IsObservationCascadedVoidedAsync(TenantId tenantId, ObservationId observationId, CancellationToken ct)
        {
            await using var conn = new NpgsqlConnection(connectionString);
            await conn.OpenAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT COALESCE(bool_and(is_voided), false) FROM bc08_test.encounter_observations WHERE tenant_id = @t AND observation_id = @oid";
            cmd.Parameters.AddWithValue("t", tenantId.Value);
            cmd.Parameters.AddWithValue("oid", observationId.Value);
            return (bool)(await cmd.ExecuteScalarAsync(ct))!;
        }

        private async Task<IReadOnlyList<ClinicalEncounter>> QueryEncountersAsync(
            TenantId tenantId,
            string filterSql,
            Action<NpgsqlCommand> bind,
            CancellationToken ct)
        {
            var rows = new List<(EncounterId Id, ParticipantId Patient, string Type, DateTimeOffset Occurred, VisitId? Visit, bool Voided, string? Reason)>();
            await using var conn = new NpgsqlConnection(connectionString);
            await conn.OpenAsync(ct);
            await using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = $"SELECT id, participant_id, encounter_type, occurred_at, visit_id, is_voided, void_reason FROM bc08_test.encounters WHERE tenant_id = @t {filterSql}";
                cmd.Parameters.AddWithValue("t", tenantId.Value);
                bind(cmd);
                await using var reader = await cmd.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                {
                    rows.Add((
                        EncounterId.FromGuid(reader.GetGuid(0)),
                        ParticipantId.FromGuid(reader.GetGuid(1)),
                        reader.GetString(2),
                        await reader.GetFieldValueAsync<DateTimeOffset>(3, ct),
                        await reader.IsDBNullAsync(4, ct) ? null : VisitId.FromGuid(reader.GetGuid(4)),
                        reader.GetBoolean(5),
                        await reader.IsDBNullAsync(6, ct) ? null : reader.GetString(6)));
                }
            }

            var encounters = new List<ClinicalEncounter>();
            foreach (var r in rows)
            {
                ClinicalVisit? visit = r.Visit is { } vid ? await FindVisitAsync(tenantId, vid, ct) : null;
                var enc = ClinicalEncounter.Record(r.Id, tenantId, r.Patient, r.Type, r.Occurred, Now, visit).Value!;

                await using (var pcmd = conn.CreateCommand())
                {
                    pcmd.CommandText = "SELECT id, provider_id, role, is_voided, voided_by_encounter, void_reason FROM bc08_test.participations WHERE encounter_id = @eid";
                    pcmd.Parameters.AddWithValue("eid", r.Id.Value);
                    await using var preader = await pcmd.ExecuteReaderAsync(ct);
                    while (await preader.ReadAsync(ct))
                    {
                        var part = enc.AddParticipation(ParticipationId.FromGuid(preader.GetGuid(0)), preader.GetString(1), preader.GetString(2));
                        if (preader.GetBoolean(3) && !preader.GetBoolean(4))
                        {
                            part.WithdrawIndependently(await preader.IsDBNullAsync(5, ct) ? "Withdrawn" : preader.GetString(5), "steward@site.test", Now);
                        }
                    }
                }

                await using (var ocmd = conn.CreateCommand())
                {
                    ocmd.CommandText = "SELECT observation_id FROM bc08_test.encounter_observations WHERE tenant_id = @t AND encounter_id = @eid";
                    ocmd.Parameters.AddWithValue("t", tenantId.Value);
                    ocmd.Parameters.AddWithValue("eid", r.Id.Value);
                    await using var oreader = await ocmd.ExecuteReaderAsync(ct);
                    while (await oreader.ReadAsync(ct))
                    {
                        enc.AttachObservation(ObservationId.FromGuid(oreader.GetGuid(0)));
                    }
                }

                if (r.Voided)
                {
                    enc.VoidWithReason(r.Reason ?? "Voided", "steward@site.test", Now);
                }

                encounters.Add(enc);
            }

            return encounters;
        }
    }
}
