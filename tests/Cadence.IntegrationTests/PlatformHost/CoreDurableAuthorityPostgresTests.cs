using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Execution;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Persistence;
using Cadence.Core.GxP.Security;
using Cadence.Database;
using Cadence.Database.Tenancy;
using Cadence.Testing;
using Cadence.Testing.Hosting;
using Cadence.Testing.Security;

using FluentAssertions;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

using Xunit;

namespace Cadence.IntegrationTests.PlatformHost;

/// <summary>
/// Live PostgreSQL 18 integration tests verifying durable <c>core</c> schema persistence for
/// <see cref="PostgresGxPAuthorityStore"/> and <see cref="PostgresGxPEnrollmentService"/> across
/// simulated host restarts, forced Tenant RLS isolation, gap-free enrollment sequencing, and
/// verifiable Merkle audit chains (CORE-NFR-703).
/// </summary>
[Trait("Category", "Integration")]
public sealed class CoreDurableAuthorityPostgresTests(PlatformHostPostgresFixture fixture)
    : IClassFixture<PlatformHostPostgresFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    [GxPRequirement("CORE-NFR-703")]
    [KernelRule("K-AUTH-4")]
    public async Task PostgresGxPAuthorityStore_PersistsGrantsAndRevocationsAcrossHostRestartsAndEnforcesTenantRls()
    {
        fixture.SkipIfUnavailable();
        string conn = fixture.ConnectionString!;
        await MigrateCoreSchemasAsync(conn, Ct);

        ClinicalTenantId tenantA = ClinicalTenantId.New();
        ClinicalTenantId tenantB = ClinicalTenantId.New();
        const string actorId = "pi-durable-01";
        const string capability = "folio.crf.sign";
        const string scopeKey = "study:nfr703-a";

        // Host A: grant on Tenant A and Tenant B.
        await using (WebApplicationFactory<Cadence.Platform.Host.Program> hostA = CreateHostFactory(conn))
        {
            using IServiceScope scope = hostA.Services.CreateScope();
            IGxPAuthorityStore store = scope.ServiceProvider.GetRequiredService<IGxPAuthorityStore>();
            store.Should().BeOfType<PostgresGxPAuthorityStore>();

            store.Grant(tenantA, actorId, capability, scopeKey);
            store.HasGrant(tenantA, actorId, capability, scopeKey).Should().BeTrue();
            store.HasGrant(tenantB, actorId, capability, scopeKey).Should().BeFalse("Tenant B must not see Tenant A's grant under forced Tenant RLS");
        }

        // Host B (fresh host / simulated restart): grant must survive and remain isolated.
        await using (WebApplicationFactory<Cadence.Platform.Host.Program> hostB = CreateHostFactory(conn))
        {
            using IServiceScope scope = hostB.Services.CreateScope();
            IGxPAuthorityStore store = scope.ServiceProvider.GetRequiredService<IGxPAuthorityStore>();

            store.HasGrant(tenantA, actorId, capability, scopeKey)
                .Should().BeTrue("durable authority grant must survive host restart");
            store.HasGrant(tenantB, actorId, capability, scopeKey)
                .Should().BeFalse("Tenant B must remain isolated across host restart");

            // Revoke on Tenant A.
            store.Revoke(tenantA, actorId, capability, scopeKey);
            store.HasGrant(tenantA, actorId, capability, scopeKey).Should().BeFalse();
            store.IsRevoked(tenantA, actorId, capability, scopeKey).Should().BeTrue();
        }

        // Host C (second simulated restart): revocation must remain durable.
        await using (WebApplicationFactory<Cadence.Platform.Host.Program> hostC = CreateHostFactory(conn))
        {
            using IServiceScope scope = hostC.Services.CreateScope();
            IGxPAuthorityStore store = scope.ServiceProvider.GetRequiredService<IGxPAuthorityStore>();

            store.HasGrant(tenantA, actorId, capability, scopeKey)
                .Should().BeFalse("durable revocation must persist across restarts");
            store.IsRevoked(tenantA, actorId, capability, scopeKey)
                .Should().BeTrue("durable revocation state must persist across restarts");
        }
    }

    [Fact]
    [GxPRequirement("CORE-NFR-703")]
    [KernelRule("K-PROV-1")]
    public async Task PostgresGxPEnrollmentService_PersistsGapFreeSequenceAcrossRestartsAndEnforcesRls()
    {
        fixture.SkipIfUnavailable();
        string conn = fixture.ConnectionString!;
        await MigrateCoreSchemasAsync(conn, Ct);

        ClinicalTenantId tenantA = ClinicalTenantId.New();
        ClinicalTenantId tenantB = ClinicalTenantId.New();
        ClinicalStudyId studyId = ClinicalStudyId.New();
        ClinicalSiteId siteId = ClinicalSiteId.New();
        ClinicalParticipantId participant1 = ClinicalParticipantId.New();
        ClinicalParticipantId participant2 = ClinicalParticipantId.New();

        GxPCallerContext callerA = CreateCaller(tenantA, "crc-durable-01");

        Guid enrollment2Id;

        // Host A: screen + enroll participant 1 (EnrollmentNumber = 1), screen participant 2.
        await using (WebApplicationFactory<Cadence.Platform.Host.Program> hostA = CreateHostFactory(conn))
        {
            using IServiceScope scope = hostA.Services.CreateScope();
            IGxPEnrollmentService enrollmentService = scope.ServiceProvider.GetRequiredService<IGxPEnrollmentService>();
            enrollmentService.Should().BeOfType<PostgresGxPEnrollmentService>();

            GxPEnrollmentRecord screened1 = await enrollmentService.ScreenAsync(
                callerA,
                new GxPScreenEnrollmentRequest(tenantA, studyId, siteId, participant1, "SUBJ-001", "Initial screening"),
                Ct);
            screened1.Status.Should().Be(GxPEnrollmentStatus.Screening);
            screened1.EnrollmentNumber.Should().BeNull();

            GxPEnrollmentRecord enrolled1 = await enrollmentService.ChangeStatusAsync(
                callerA,
                new GxPChangeEnrollmentStatusRequest(tenantA, screened1.EnrollmentId, GxPEnrollmentStatus.Enrolled, "Passed inclusion criteria"),
                Ct);
            enrolled1.Status.Should().Be(GxPEnrollmentStatus.Enrolled);
            enrolled1.EnrollmentNumber.Should().Be(1);

            GxPEnrollmentRecord screened2 = await enrollmentService.ScreenAsync(
                callerA,
                new GxPScreenEnrollmentRequest(tenantA, studyId, siteId, participant2, "SUBJ-002", "Second screening"),
                Ct);
            enrollment2Id = screened2.EnrollmentId;
        }

        // Host B (simulated restart): enroll participant 2 -> must receive gap-free EnrollmentNumber = 2,
        // Tenant B must see zero records, and Merkle audit chain in `core` must verify cleanly.
        await using (WebApplicationFactory<Cadence.Platform.Host.Program> hostB = CreateHostFactory(conn))
        {
            using IServiceScope scope = hostB.Services.CreateScope();
            IGxPEnrollmentService enrollmentService = scope.ServiceProvider.GetRequiredService<IGxPEnrollmentService>();

            GxPEnrollmentRecord enrolled2 = await enrollmentService.ChangeStatusAsync(
                callerA,
                new GxPChangeEnrollmentStatusRequest(tenantA, enrollment2Id, GxPEnrollmentStatus.Enrolled, "Enrolled after host restart"),
                Ct);
            enrolled2.Status.Should().Be(GxPEnrollmentStatus.Enrolled);
            enrolled2.EnrollmentNumber.Should().Be(2, "gap-free enrollment sequence must persist in core.study_enrollment_sequences across restarts");

            IReadOnlyList<GxPEnrollmentRecord> tenantARecords = await enrollmentService.ListByStudyAsync(tenantA, studyId, Ct);
            tenantARecords.Should().HaveCount(2);
            tenantARecords.Select(r => r.EnrollmentNumber).Should().BeEquivalentTo([1, 2]);

            IReadOnlyList<GxPEnrollmentRecord> tenantBRecords = await enrollmentService.ListByStudyAsync(tenantB, studyId, Ct);
            tenantBRecords.Should().BeEmpty("Tenant B must not observe Tenant A enrollments under forced Tenant RLS");

            using IDisposable tenantBinding = hostB.Services.GetRequiredService<ITenantScope>().Bind(tenantA.Value);
            IGxPProductAuditVerifier coreVerifier = scope.ServiceProvider
                .GetServices<IGxPProductAuditVerifier>()
                .Single(v => string.Equals(v.SchemaName, CoreAuditDbContext.CoreSchemaName, StringComparison.OrdinalIgnoreCase));
            GxPSchemaAuditVerificationResult verification = await coreVerifier.VerifySchemaAsync(tenantA, cancellationToken: Ct);
            verification.Verified.Should().BeTrue($"core schema Merkle audit chain must verify cleanly (status={verification.Status}, reason={verification.FailureReason})");
            verification.VerifiedCount.Should().BeGreaterThanOrEqualTo(4);
        }
    }

    private static GxPCallerContext CreateCaller(ClinicalTenantId tenantId, string actorId) =>
        new(
            actorId,
            tenantId,
            new HashSet<string>(["crc"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            IsParticipant: false,
            ParticipantSubject: null);

    private static async Task MigrateCoreSchemasAsync(string connectionString, CancellationToken ct)
    {
        string coreConn = CadenceDatabaseExtensions.WithModuleSchema(connectionString, CoreAuditDbContext.CoreSchemaName);
        var auditOptions = new DbContextOptionsBuilder<CoreAuditDbContext>()
            .UseNpgsql(coreConn, npgsql => npgsql.MigrationsHistoryTable(
                CoreAuditDbContext.MigrationsHistoryTableName,
                CoreAuditDbContext.CoreSchemaName))
            .Options;
        await using (var auditDb = new CoreAuditDbContext(auditOptions))
        {
            await auditDb.Database.MigrateAsync(ct);
        }

        var authorityOptions = new DbContextOptionsBuilder<CoreAuthorityDbContext>()
            .UseNpgsql(coreConn, npgsql => npgsql.MigrationsHistoryTable(
                CoreAuthorityDbContext.MigrationsHistoryTableName,
                CoreAuthorityDbContext.CoreSchemaName))
            .Options;
        await using var authorityDb = new CoreAuthorityDbContext(authorityOptions);
        await authorityDb.Database.MigrateAsync(ct);
    }

    private static WebApplicationFactory<Cadence.Platform.Host.Program> CreateHostFactory(string connectionString) =>
        new WebApplicationFactory<Cadence.Platform.Host.Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development")
                .UseTestPlatformHostSettings()
                .UseTestDemographicsKey()
                .UseTestRandomizationKey()
                .UseTestCgtBarcodeKey()
                .UseTestBiometricLivenessKey()
                .UseTestBeaconComprehensionKey()
                .UseSetting("PlatformHost:EnableKernelPersistence", "false")
                .UseSetting("ConnectionStrings:cadence", connectionString)
                .UseSetting("GATEWAY_SECRET", TestSecurityContext.GatewaySecret)
                .UseSetting("AUDIT_LOG_SECRET_KEY", TestSecurityContext.AuditLogSecretKey);
            builder.ConfigureTestServices(services => services.RemoveAll<IHostedService>());
        });
}
