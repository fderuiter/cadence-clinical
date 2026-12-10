using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.Domain.Audit;
using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Persistence;
using Cadence.Core.GxP.Time;
using Cadence.Database;
using Cadence.Products.Beacon.Contracts;
using Cadence.Products.Beacon.Persistence;
using Cadence.Products.Beacon.Subjects;
using Cadence.Testing;
using Cadence.Testing.Time;

using FluentAssertions;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Npgsql;

using Xunit;

namespace Cadence.IntegrationTests.PlatformHost;

/// <summary>
/// Live-PostgreSQL integration verification for <see cref="Cadence.Platform.Host"/> schemas (<c>beacon</c>, <c>atlas</c>, <c>allocate</c>),
/// enforcing forced tenant RLS under a dedicated <c>NOSUPERUSER NOBYPASSRLS</c> role and Merkle audit chaining.
/// </summary>
[Trait("Category", "Integration")]
public sealed class PlatformHostBeaconAtlasPostgresTests(PlatformHostPostgresFixture fixture)
    : IClassFixture<PlatformHostPostgresFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    [GxPRequirement("PRD-SUB-001")]
    [GxPRequirement("PRD-SUB-003")]
    [GxPRequirement("PRD-SUB-004")]
    [GxPRequirement("PRD-SSU-003")]
    [GxPRequirement("PRD-SYS-001")]
    [GxPRequirement("PRD-SYS-003")]
    [GxPRequirement("PRD-SYS-192")]
    [GxPRequirement("SRS-SYS-005")]
    public async Task BeaconSubjects_EnforceForcedTenantRlsAndMerkleAuditChain_OnLivePostgreSql()
    {
        fixture.SkipIfUnavailable();

        string adminConn = fixture.ConnectionString!;
        var tenantAlpha = ClinicalTenantId.New();
        var tenantBeta = ClinicalTenantId.New();
        var clock = new FakeGxPClock(new DateTimeOffset(2026, 12, 7, 12, 0, 0, TimeSpan.Zero));
        await using ServiceProvider auditServices = new ServiceCollection()
            .AddSingleton<IGxPClock>(clock)
            .AddCadenceCoreGxP()
            .BuildServiceProvider();
        IGxPMerkleAuditService audit = auditServices.GetRequiredService<IGxPMerkleAuditService>();

        string roleName = $"beacon_rls_{Guid.NewGuid():N}";
        await using (var setupConn = new NpgsqlConnection(adminConn))
        {
            await setupConn.OpenAsync(Ct);
            await using NpgsqlCommand roleCmd = setupConn.CreateCommand();
            roleCmd.CommandText = $"""
                DO $$
                BEGIN
                    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = '{roleName}') THEN
                        CREATE ROLE "{roleName}" LOGIN PASSWORD 'test_rls_pw' NOSUPERUSER NOBYPASSRLS;
                    END IF;
                END
                $$;
                GRANT USAGE ON SCHEMA "kernel" TO "{roleName}";
                GRANT EXECUTE ON FUNCTION "kernel".current_tenant_id() TO "{roleName}";
                GRANT USAGE ON SCHEMA "{BeaconDbContext.BeaconSchemaName}" TO "{roleName}";
                GRANT SELECT, INSERT, UPDATE ON ALL TABLES IN SCHEMA "{BeaconDbContext.BeaconSchemaName}" TO "{roleName}";
                """;
            await roleCmd.ExecuteNonQueryAsync(Ct);
        }

        string scopedRoleConn = new NpgsqlConnectionStringBuilder(
            CadenceDatabaseExtensions.WithModuleSchema(adminConn, BeaconDbContext.BeaconSchemaName))
        {
            Username = roleName,
            Password = "test_rls_pw", // pragma: allowlist secret
        }.ConnectionString;

        try
        {
            DbContextOptions<BeaconDbContext> options = new DbContextOptionsBuilder<BeaconDbContext>()
                .UseNpgsql(CadenceDatabaseExtensions.WithModuleSchema(adminConn, BeaconDbContext.BeaconSchemaName))
                .Options;

            await using (var db = new BeaconDbContext(options))
            {
                var alphaSubject = ClinicalSubject.Create(
                    tenantAlpha,
                    new BeaconSubjectCode("SUBJ-RLS-A1"),
                    new BeaconStudyCode("STUDY-RLS-01"),
                    new BeaconSiteCode("SITE-01"),
                    enrollmentIndex: 1,
                    encryptedDemographics: null,
                    stratFactors: null);
                alphaSubject.CreatedAt = clock.UtcNow.UtcDateTime;
                alphaSubject.CreatedBy = "crc-alpha";
                alphaSubject.ReasonForChange = "Live PostgreSQL tenant RLS fixture alpha";

                var betaSubject = ClinicalSubject.Create(
                    tenantBeta,
                    new BeaconSubjectCode("SUBJ-RLS-B1"),
                    new BeaconStudyCode("STUDY-RLS-01"),
                    new BeaconSiteCode("SITE-01"),
                    enrollmentIndex: 1,
                    encryptedDemographics: null,
                    stratFactors: null);
                betaSubject.CreatedAt = clock.UtcNow.UtcDateTime;
                betaSubject.CreatedBy = "crc-beta";
                betaSubject.ReasonForChange = "Live PostgreSQL tenant RLS fixture beta";

                GxPAuditChainEntry alphaChain = await audit.AppendAsync(new GxPAuditEntryInput(tenantAlpha, "crc-alpha", "CREATE", nameof(ClinicalSubject), alphaSubject.Id.ToString(), "Alpha screen", "{}", clock.UtcNow), Ct);
                GxPAuditChainEntry betaChain = await audit.AppendAsync(new GxPAuditEntryInput(tenantBeta, "crc-beta", "CREATE", nameof(ClinicalSubject), betaSubject.Id.ToString(), "Beta screen", "{}", clock.UtcNow), Ct);
                AuditLogEntry alphaAuditEntity = ToAuditLogEntity(alphaChain, "{}");
                AuditLogEntry betaAuditEntity = ToAuditLogEntity(betaChain, "{}");

                db.ClinicalSubjects.AddRange(alphaSubject, betaSubject);
                db.AuditLogEntries.AddRange(alphaAuditEntity, betaAuditEntity);
                db.Entry(alphaAuditEntity).Property("TenantId").CurrentValue = tenantAlpha;
                db.Entry(betaAuditEntity).Property("TenantId").CurrentValue = tenantBeta;
                await db.SaveChangesAsync(Ct);
            }

            await using var rlsConn = new NpgsqlConnection(scopedRoleConn);
            await rlsConn.OpenAsync(Ct);

            await using (NpgsqlCommand setAlpha = rlsConn.CreateCommand())
            {
                setAlpha.CommandText = "SELECT pg_catalog.set_config('cadence.tenant_id', @tenant, false);";
                setAlpha.Parameters.AddWithValue("tenant", tenantAlpha.Value.ToString("D"));
                await setAlpha.ExecuteNonQueryAsync(Ct);
            }

            await using (NpgsqlCommand countAlpha = rlsConn.CreateCommand())
            {
                countAlpha.CommandText = $"SELECT COUNT(*) FROM \"{BeaconDbContext.BeaconSchemaName}\".\"clinical_subjects\";";
                long visibleAlpha = (long)(await countAlpha.ExecuteScalarAsync(Ct))!;
                visibleAlpha.Should().Be(1);
            }

            (await audit.VerifyChainAsync(tenantAlpha, nameof(ClinicalSubject), Ct)).IsValid.Should().BeTrue();
            (await audit.VerifyChainAsync(tenantBeta, nameof(ClinicalSubject), Ct)).IsValid.Should().BeTrue();
        }
        finally
        {
            await using var dropConn = new NpgsqlConnection(adminConn);
            NpgsqlConnection.ClearPool(dropConn);
            await dropConn.OpenAsync(Ct);
            await using NpgsqlCommand dropCmd = dropConn.CreateCommand();
            dropCmd.CommandText = $"""
                REVOKE ALL PRIVILEGES ON ALL TABLES IN SCHEMA "{BeaconDbContext.BeaconSchemaName}" FROM "{roleName}";
                REVOKE ALL PRIVILEGES ON SCHEMA "{BeaconDbContext.BeaconSchemaName}" FROM "{roleName}";
                REVOKE ALL PRIVILEGES ON FUNCTION "kernel".current_tenant_id() FROM "{roleName}";
                REVOKE ALL PRIVILEGES ON SCHEMA "kernel" FROM "{roleName}";
                DROP ROLE IF EXISTS "{roleName}";
                """;
            await dropCmd.ExecuteNonQueryAsync(Ct);
        }
    }

    private static AuditLogEntry ToAuditLogEntity(GxPAuditChainEntry chain, string payloadJson) => new()
    {
        Id = chain.EntryId,
        EntityName = chain.EntityName,
        EntityId = chain.EntityKey,
        Action = chain.Action,
        Timestamp = AuditLogEntry.NormalizeTimestamp(chain.OccurredAtUtc.UtcDateTime),
        UserId = chain.ActorId,
        ReasonForChange = chain.ReasonForChange,
        VersionIndex = 0,
        ChangesJson = payloadJson,
        PredecessorHash = chain.PredecessorHash,
        BlockHash = chain.BlockHash,
    };
}
