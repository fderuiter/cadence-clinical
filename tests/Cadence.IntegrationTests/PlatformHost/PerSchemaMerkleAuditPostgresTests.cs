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
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Time;
using Cadence.Database;
using Cadence.Database.Audit;
using Cadence.Database.Tenancy;
using Cadence.Products.Allocate.Contracts;
using Cadence.Products.Allocate.Persistence;
using Cadence.Products.Allocate.Randomization;
using Cadence.Products.Allocate.Unblinding;
using Cadence.Products.Assure.Contracts;
using Cadence.Products.Assure.Persistence;
using Cadence.Products.Assure.Quality;
using Cadence.Products.Atlas.Persistence;
using Cadence.Products.Beacon.Persistence;
using Cadence.Products.Blueprint.Persistence;
using Cadence.Products.Folio.Persistence;
using Cadence.Products.Lens.Persistence;
using Cadence.Products.Vigil.Persistence;
using Cadence.Testing;
using Cadence.Testing.Hosting;
using Cadence.Testing.Security;
using Cadence.Testing.Time;

using FluentAssertions;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using Npgsql;

using Xunit;

namespace Cadence.IntegrationTests.PlatformHost;

/// <summary>
/// Live-PostgreSQL integration verification for per-schema typed Merkle audit services, advisory-locked
/// fork-free serialization, dual-writer compatibility with <see cref="GxPAuditInterceptor"/>, and
/// self-registering multi-schema durable audit verification across all 8 product schemas + <c>core</c>.
/// </summary>
[Trait("Category", "Integration")]
public sealed class PerSchemaMerkleAuditPostgresTests(PlatformHostPostgresFixture fixture)
    : IClassFixture<PlatformHostPostgresFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly string[] AllProductAndCoreSchemas =
    [
        "allocate",
        "assure",
        "atlas",
        "beacon",
        "blueprint",
        "core",
        "folio",
        "lens",
        "vigil",
    ];

    [Fact]
    [GxPRequirement("PLAT-UNIQUE-002")]
    [GxPRequirement("ASSU-NFR-703")]
    [GxPRequirement("PLAT-NFR-703")]
    [GxPRequirement("CORE-NFR-703")]
    [KernelRule("K-AUTH-4")]
    [KernelRule("K-PROV-1")]
    public async Task AllocateUnblinding_WritesExclusivelyToAllocateSchema_NeverTouchesAssure_AndEnforcesBlindingRls()
    {
        fixture.SkipIfUnavailable();
        string conn = fixture.ConnectionString!;
        await MigrateAllProductAndCoreSchemasAsync(conn, Ct);

        await using WebApplicationFactory<Cadence.Platform.Host.Program> factory = CreateHostFactory(conn);
        using IServiceScope scope = factory.Services.CreateScope();

        ClinicalTenantId tenantId = ClinicalTenantId.New();
        using IDisposable tenantScope = factory.Services.GetRequiredService<ITenantScope>().Bind(tenantId.Value);
        using IDisposable actorScope = scope.ServiceProvider.GetRequiredService<IAuditActorScope>().Begin("svc:allocate-integration-test", "Allocate schema isolation test");
        ClinicalStudyId studyId = ClinicalStudyId.New();
        ClinicalParticipantId participantId = ClinicalParticipantId.New();

        IGxPAuthorityStore authorityStore = scope.ServiceProvider.GetRequiredService<IGxPAuthorityStore>();
        authorityStore.Grant(tenantId, "med-monitor-01", AllocateUnblindingService.EmergencyUnblindCapability, studyId.ToString());

        IAllocateRandomizationService randomization = scope.ServiceProvider.GetRequiredService<IAllocateRandomizationService>();
        IAllocateUnblindingService unblinding = scope.ServiceProvider.GetRequiredService<IAllocateUnblindingService>();
        IAssureInspectionBinderService binderService = scope.ServiceProvider.GetRequiredService<IAssureInspectionBinderService>();
        IGxPMerkleAuditService<AssureDbContext> assureAudit = scope.ServiceProvider.GetRequiredService<IGxPMerkleAuditService<AssureDbContext>>();

        var coordinator = new GxPCallerContext(
            "irt-coord-01",
            tenantId,
            new HashSet<string>(["irt_coordinator"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            IsParticipant: false,
            ParticipantSubject: null);

        var monitor = new GxPCallerContext(
            "med-monitor-01",
            tenantId,
            new HashSet<string>(["medical_monitor"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            IsParticipant: false,
            ParticipantSubject: null);

        var qaLead = new GxPCallerContext(
            "qa-lead-01",
            tenantId,
            new HashSet<string>(["qa_lead"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            IsParticipant: false,
            ParticipantSubject: null);

        RandomizationSchemeSummary scheme = await randomization.RegisterSchemeAsync(
            coordinator,
            new RandomizationSchemeRegistration(
                tenantId,
                studyId,
                "SCHEME-ISO-01",
                BlockSize: 2,
                Arms:
                [
                    new TreatmentArmDefinition("ARM-ACTIVE-SECRET", "Investigational Drug 200mg", 1),
                    new TreatmentArmDefinition("ARM-PLACEBO-SECRET", "Matching Placebo", 1),
                ],
                ReasonForChange: "Initial blinded randomization scheme"),
            Ct);

        RandomizationReceipt allocation = await randomization.AssignParticipantAsync(
            coordinator,
            new RandomizationAssignmentRequest(
                tenantId,
                studyId,
                scheme.SchemeId,
                participantId,
                StratumKey: "STRATUM-1",
                KitReference: "KIT-ISO-001",
                ReasonForChange: "Randomize participant"),
            Ct);

        EmergencyUnblindingReceipt unblinded = await unblinding.ExecuteEmergencyUnblindingAsync(
            monitor,
            new EmergencyUnblindingRequest(
                tenantId,
                studyId,
                allocation.AllocationId,
                "Dr. Safety Monitor",
                "Emergency SAE requiring unblinding",
                "MFA-STEPUP-001",
                "Emergency unblinding"),
            Ct);
        unblinded.AuditBlockHash.Should().HaveLength(64);

        // 1. Allocate entries live exclusively in allocate.audit_log_entries; zero rows in assure.audit_log_entries.
        (await CountAuditRowsAsync(conn, "allocate", tenantId, Ct)).Should().BeGreaterThanOrEqualTo(3);
        (await CountAuditRowsAsync(conn, "assure", tenantId, Ct)).Should().Be(0);

        // 2. Assure inspection binder never includes Allocate entries in Assure's audit chain.
        InspectionBinderSummary binder = await binderService.AssemblePersistedBinderAsync(
            qaLead,
            tenantId,
            studyId,
            "STUDY-ISO-01",
            "Dr. QA Lead",
            "Assemble inspection binder after Allocate activity",
            signatureTokenId: null,
            Ct);
        binder.BinderId.Should().NotBeEmpty();

        IReadOnlyList<GxPAuditChainEntry> assureEntries = await assureAudit.GetChainAsync(tenantId, cancellationToken: Ct);
        assureEntries.Should().NotContain(e => e.EntityName.Contains("Allocate", StringComparison.OrdinalIgnoreCase));

        // 3. RESTRICTIVE blinding RLS on allocate.audit_log_entries hides rows without cadence.blinding_scope='allocate'.
        string roleConn = await CreateAllocateRoleConnectionAsync(conn, Ct);
        await using var rlsConn = new NpgsqlConnection(roleConn);
        await rlsConn.OpenAsync(Ct);
        await using NpgsqlTransaction tx = await rlsConn.BeginTransactionAsync(Ct);
        await using (var setTenant = new NpgsqlCommand("SELECT pg_catalog.set_config('cadence.tenant_id', @tid, true)", rlsConn, tx))
        {
            setTenant.Parameters.AddWithValue("tid", tenantId.Value.ToString("D"));
            await setTenant.ExecuteNonQueryAsync(Ct);
        }

        await using (var withoutScope = new NpgsqlCommand("SELECT COUNT(*) FROM allocate.audit_log_entries WHERE tenant_id = @tid", rlsConn, tx))
        {
            withoutScope.Parameters.AddWithValue("tid", tenantId.Value);
            long hiddenCount = Convert.ToInt64(await withoutScope.ExecuteScalarAsync(Ct));
            hiddenCount.Should().Be(0, "RESTRICTIVE blinding RLS must hide allocate.audit_log_entries when cadence.blinding_scope is unset");
        }

        await using (var setScope = new NpgsqlCommand("SELECT pg_catalog.set_config('cadence.blinding_scope', 'allocate', true)", rlsConn, tx))
        {
            await setScope.ExecuteNonQueryAsync(Ct);
        }

        await using var withScope = new NpgsqlCommand("SELECT COUNT(*) FROM allocate.audit_log_entries WHERE tenant_id = @tid", rlsConn, tx);
        withScope.Parameters.AddWithValue("tid", tenantId.Value);
        long visibleCount = Convert.ToInt64(await withScope.ExecuteScalarAsync(Ct));
        visibleCount.Should().BeGreaterThanOrEqualTo(3, "allocate.audit_log_entries must be readable under cadence.blinding_scope = 'allocate'");
    }

    [Fact]
    [GxPRequirement("ASSU-NFR-703")]
    [GxPRequirement("PLAT-NFR-703")]
    [KernelRule("K-PROV-1")]
    public async Task ConcurrentAuditAppendsAndInterceptorWrites_ProduceForkFreeChain_AndUniqueIndexBlocksSqlForks()
    {
        fixture.SkipIfUnavailable();
        string conn = fixture.ConnectionString!;
        await MigrateAllProductAndCoreSchemasAsync(conn, Ct);

        await using WebApplicationFactory<Cadence.Platform.Host.Program> factory = CreateHostFactory(conn);
        IGxPMerkleAuditService<AssureDbContext> assureAudit = factory.Services.GetRequiredService<IGxPMerkleAuditService<AssureDbContext>>();

        ClinicalTenantId tenantId = ClinicalTenantId.New();
        using IDisposable tenantScope = factory.Services.GetRequiredService<ITenantScope>().Bind(tenantId.Value);
        DateTimeOffset baseUtc = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);

        // 1. Dispatch 12 concurrent AppendAsync calls against the same (tenant_id, EntityName).
        const int concurrentAppends = 12;
        Task<GxPAuditChainEntry>[] appendTasks = Enumerable.Range(0, concurrentAppends)
            .Select(i => assureAudit.AppendAsync(
                new GxPAuditEntryInput(
                    tenantId,
                    $"qa-actor-{i:D2}",
                    "CONCURRENT_APPEND",
                    "ConcurrentAuditEntity",
                    $"item-{i:D2}",
                    $"Concurrent append #{i}",
                    $"{{\"seq\":{i}}}",
                    baseUtc.AddMilliseconds(i * 10)),
                Ct))
            .ToArray();

        GxPAuditChainEntry[] results = await Task.WhenAll(appendTasks);
        results.Should().HaveCount(concurrentAppends);
        results.Select(r => r.PredecessorHash).Distinct(StringComparer.Ordinal).Should().HaveCount(concurrentAppends);

        GxPAuditVerificationResult appendVerify = await assureAudit.VerifyChainAsync(tenantId, "ConcurrentAuditEntity", Ct);
        appendVerify.IsValid.Should().BeTrue(appendVerify.FailureReason);
        appendVerify.VerifiedCount.Should().Be(concurrentAppends);

        // 2. Dispatch 10 concurrent ExecuteGxPProductWriteAsync writes with GxPAuditInterceptor attached.
        const int concurrentInterceptorWrites = 10;
        ClinicalStudyId studyId = ClinicalStudyId.New();
        Task[] interceptorTasks = Enumerable.Range(0, concurrentInterceptorWrites)
            .Select(async i =>
            {
                await using AsyncServiceScope taskScope = factory.Services.CreateAsyncScope();
                using IDisposable taskActor = taskScope.ServiceProvider.GetRequiredService<IAuditActorScope>().Begin($"svc:qa-interceptor-{i:D2}", $"Concurrent interceptor write #{i}");
                AssureDbContext db = taskScope.ServiceProvider.GetRequiredService<AssureDbContext>();
                await db.ExecuteGxPProductWriteAsync(
                    ct =>
                    {
                        db.CtqFactors.Add(new AssureCtqFactor
                        {
                            Id = Guid.CreateVersion7(),
                            TenantId = tenantId,
                            StudyKey = studyId,
                            FactorCode = $"CTQ-CONC-{i:D2}",
                            Title = $"Concurrent CTQ {i}",
                            RiskLevel = "Major",
                            ToleranceLimit = "<= 2%",
                            AuditBlockHash = $"seed-hash-{i:D2}",
                            RegisteredAtUtc = baseUtc.AddSeconds(10 + i),
                            ReasonForChange = $"Concurrent interceptor write #{i}",
                            CreatedBy = $"qa-interceptor-{i:D2}",
                            CreatedAt = baseUtc.AddSeconds(10 + i).UtcDateTime,
                        });
                        return Task.FromResult(true);
                    },
                    Ct);
            })
            .ToArray();

        await Task.WhenAll(interceptorTasks);

        GxPAuditVerificationResult interceptorVerify = await assureAudit.VerifyChainAsync(tenantId, nameof(AssureCtqFactor), Ct);
        interceptorVerify.IsValid.Should().BeTrue(interceptorVerify.FailureReason);
        interceptorVerify.VerifiedCount.Should().Be(concurrentInterceptorWrites);

        // 3. Direct SQL attempting to fork (duplicate tenant_id, EntityName, PredecessorHash) must fail with 23505.
        await using var pg = new NpgsqlConnection(conn);
        await pg.OpenAsync(Ct);
        await using var forkCmd = new NpgsqlCommand(
            """
            INSERT INTO assure.audit_log_entries
                ("Id", "EntityName", "EntityId", "Action", "UserId", "Timestamp", "ReasonForChange", "ChangesJson", "VersionIndex", "PredecessorHash", "BlockHash", tenant_id)
            VALUES
                (@id, 'ConcurrentAuditEntity', 'fork-item', 'FORK', 'attacker', @ts, 'Attempt fork', '{}', 1, '', 'deadbeef', @tid)
            """,
            pg);
        forkCmd.Parameters.AddWithValue("id", Guid.CreateVersion7());
        forkCmd.Parameters.AddWithValue("ts", baseUtc.UtcDateTime);
        forkCmd.Parameters.AddWithValue("tid", tenantId.Value);

        Func<Task> forkAct = () => forkCmd.ExecuteNonQueryAsync(Ct);
        PostgresException ex = (await forkAct.Should().ThrowAsync<PostgresException>()).Which;
        ex.SqlState.Should().Be(PostgresErrorCodes.UniqueViolation, "UX_audit_log_entries_tenant_entity_predecessor must reject forks at the database layer");
    }

    [Fact]
    [GxPRequirement("ASSU-NFR-703")]
    [KernelRule("K-PROV-1")]
    public async Task DualWriters_InterceptorAndMerkleService_CoexistAndVerifyAcrossChainAndBinder()
    {
        fixture.SkipIfUnavailable();
        string conn = fixture.ConnectionString!;
        await MigrateAllProductAndCoreSchemasAsync(conn, Ct);

        await using WebApplicationFactory<Cadence.Platform.Host.Program> factory = CreateHostFactory(conn);
        IGxPMerkleAuditService<AssureDbContext> assureAudit = factory.Services.GetRequiredService<IGxPMerkleAuditService<AssureDbContext>>();
        IGxPDurableAuditVerifier platformVerifier = factory.Services.GetRequiredService<IGxPDurableAuditVerifier>();

        ClinicalTenantId tenantId = ClinicalTenantId.New();
        using IDisposable tenantScope = factory.Services.GetRequiredService<ITenantScope>().Bind(tenantId.Value);
        ClinicalStudyId studyId = ClinicalStudyId.New();
        DateTimeOffset now = new(2026, 12, 10, 14, 0, 0, TimeSpan.Zero);

        // 1. Write AssureIdempotencyRecord + multiple AssureCtqFactor rows with GxPAuditInterceptor attached.
        await using (AsyncServiceScope writeScope = factory.Services.CreateAsyncScope())
        {
            using IDisposable actorScope = writeScope.ServiceProvider.GetRequiredService<IAuditActorScope>().Begin("svc:qa-dual-01", "Dual-writer audit compatibility test");
            AssureDbContext db = writeScope.ServiceProvider.GetRequiredService<AssureDbContext>();
            await db.ExecuteGxPProductWriteAsync(
                ct =>
                {
                    db.IdempotencyRecords.Add(new AssureIdempotencyRecord
                    {
                        Id = Guid.CreateVersion7(),
                        TenantId = tenantId,
                        StudyKey = studyId,
                        EndpointKey = "POST:/api/v1/assure/ctq",
                        IdempotencyKey = "dual-writer-idem-1",
                        StatusCode = 200,
                        ResponseBodyJson = "{}",
                        CreatedAt = now.UtcDateTime,
                        CreatedBy = "qa-dual-01",
                        ReasonForChange = "Seed idempotency record",
                    });
                    for (int i = 1; i <= 3; i++)
                    {
                        db.CtqFactors.Add(new AssureCtqFactor
                        {
                            Id = Guid.CreateVersion7(),
                            TenantId = tenantId,
                            StudyKey = studyId,
                            FactorCode = $"CTQ-DUAL-{i:D2}",
                            Title = $"Dual Writer CTQ {i}",
                            RiskLevel = "Critical",
                            ToleranceLimit = "<= 1%",
                            AuditBlockHash = $"dual-seed-{i:D2}",
                            RegisteredAtUtc = now.AddMinutes(i),
                            ReasonForChange = $"Seed CTQ {i}",
                            CreatedBy = "qa-dual-01",
                            CreatedAt = now.AddMinutes(i).UtcDateTime,
                        });
                    }

                    return Task.FromResult(true);
                },
                Ct);
        }

        // 2. Append via PostgresGxPMerkleAuditService<AssureDbContext> on the SAME EntityName (AssureCtqFactor).
        await assureAudit.AppendAsync(
            new GxPAuditEntryInput(
                tenantId,
                "qa-dual-01",
                "MERKLE_REVIEW",
                nameof(AssureCtqFactor),
                "CTQ-DUAL-01",
                "Manual review via Merkle audit service",
                "{\"reviewed\":true}",
                now.AddMinutes(10)),
            Ct);

        // 3. Verify via GxPAuditChainVerifier, PlatformDurableAuditVerifier, and AssureInspectionBinderService.
        await using (AsyncServiceScope verifyScope = factory.Services.CreateAsyncScope())
        {
            AssureDbContext verifyDb = verifyScope.ServiceProvider.GetRequiredService<AssureDbContext>();
            GxPAuditChainVerificationOutcome directOutcome = await GxPAuditChainVerifier.VerifyDbContextChainAsync(verifyDb, tenantId, cancellationToken: Ct);
            directOutcome.Result.IsValid.Should().BeTrue(directOutcome.Result.FailureReason);
            // 1 AssureIdempotencyRecord + 3 AssureCtqFactor interceptor entries + 1 AssureCtqFactor Merkle append = 5 entries
            directOutcome.Result.VerifiedCount.Should().Be(5);
        }

        GxPDurableAuditVerificationResult durableResult = await platformVerifier.VerifyAsync(tenantId, cancellationToken: Ct);
        durableResult.Verified.Should().BeTrue(durableResult.FailureReason);
        durableResult.Status.Should().Be(GxPAuditVerificationStatus.Verified);

        using IServiceScope scope = factory.Services.CreateScope();
        using IDisposable binderActorScope = scope.ServiceProvider.GetRequiredService<IAuditActorScope>().Begin("svc:qa-dual-01", "Assemble dual-writer binder");
        IAssureInspectionBinderService binderService = scope.ServiceProvider.GetRequiredService<IAssureInspectionBinderService>();
        var qaCaller = new GxPCallerContext(
            "qa-dual-01",
            tenantId,
            new HashSet<string>(["qa_lead"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            IsParticipant: false,
            ParticipantSubject: null);

        InspectionBinderSummary binder = await binderService.AssemblePersistedBinderAsync(
            qaCaller, tenantId, studyId, "STUDY-DUAL-01", "Dr. Dual QA", "Assemble dual-writer binder", signatureTokenId: null, Ct);
        InspectionBinderVerificationResult? binderVerify = await binderService.VerifyInspectionBinderAsync(tenantId, binder.BinderId, Ct);
        binderVerify.Should().NotBeNull();
        binderVerify!.Verified.Should().BeTrue(binderVerify.FailureReason);
        binderVerify.MerkleProofsValid.Should().BeTrue();
    }

    [Fact]
    [GxPRequirement("PLAT-NFR-703")]
    [GxPRequirement("CORE-NFR-703")]
    [GxPRequirement("PLAT-UNIQUE-002")]
    [KernelRule("K-PROV-1")]
    [KernelRule("K-AUTH-4")]
    public async Task PlatformDurableAuditVerifier_VerifiesAllNineSchemas_DetectsTamperPerSchema_AndRedactsAllocateDiagnostics()
    {
        fixture.SkipIfUnavailable();
        string conn = fixture.ConnectionString!;
        await MigrateAllProductAndCoreSchemasAsync(conn, Ct);

        await using WebApplicationFactory<Cadence.Platform.Host.Program> factory = CreateHostFactory(conn);
        IGxPDurableAuditVerifier verifier = factory.Services.GetRequiredService<IGxPDurableAuditVerifier>();

        ClinicalTenantId tenantId = ClinicalTenantId.New();
        using IDisposable tenantScope = factory.Services.GetRequiredService<ITenantScope>().Bind(tenantId.Value);
        DateTimeOffset now = new(2026, 12, 10, 15, 0, 0, TimeSpan.Zero);
        const string blindedArmMarker = "ARM-ACTIVE-BLINDED-999";
        const string blindedParticipantMarker = "SUBJ-BLINDED-777";

        // Populate at least one valid audit entry in every single schema (8 products + core).
        await AppendEntryAsync<AllocateDbContext>(factory.Services, tenantId, "AllocateRandomizationAllocation", blindedParticipantMarker, $"{{\"arm\":\"{blindedArmMarker}\"}}", now, Ct);
        await AppendEntryAsync<AssureDbContext>(factory.Services, tenantId, "AssureCtqFactor", "ctq-1", "{\"ok\":true}", now, Ct);
        await AppendEntryAsync<AtlasDbContext>(factory.Services, tenantId, "AtlasSiteGreenlightRecord", "site-1", "{\"ok\":true}", now, Ct);
        await AppendEntryAsync<BeaconDbContext>(factory.Services, tenantId, "BeaconConsentRecord", "consent-1", "{\"ok\":true}", now, Ct);
        await AppendEntryAsync<BlueprintDbContext>(factory.Services, tenantId, "BlueprintProtocolArtifact", "proto-1", "{\"ok\":true}", now, Ct);
        await AppendEntryAsync<CoreAuditDbContext>(factory.Services, tenantId, "CoreElectronicSignature", "sig-1", "{\"ok\":true}", now, Ct);
        await AppendEntryAsync<FolioDbContext>(factory.Services, tenantId, "FolioESourceRecord", "esrc-1", "{\"ok\":true}", now, Ct);
        await AppendEntryAsync<LensDbContext>(factory.Services, tenantId, "LensLabFlagEvidence", "lab-1", "{\"ok\":true}", now, Ct);
        await AppendEntryAsync<VigilDbContext>(factory.Services, tenantId, "VigilSafetyCaseRecord", "case-1", "{\"ok\":true}", now, Ct);

        // 1. All 9 schemas intact -> Verified = true with deterministic ordinal SchemaResults.
        GxPDurableAuditVerificationResult intact = await verifier.VerifyAsync(tenantId, cancellationToken: Ct);
        intact.Verified.Should().BeTrue(intact.FailureReason);
        intact.Status.Should().Be(GxPAuditVerificationStatus.Verified);
        intact.VerifiedCount.Should().Be(9);
        intact.SchemaResults.Should().NotBeNull();
        intact.SchemaResults!.Select(s => s.SchemaName).Should().Equal(AllProductAndCoreSchemas);
        intact.SchemaResults!.Should().OnlyContain(s => s.Verified && s.Status == GxPAuditVerificationStatus.Verified && s.VerifiedCount == 1);

        // 2. Tamper a non-Assure schema (beacon) -> Status = "tampered", naming "beacon".
        await TamperSchemaAuditRowAsync(conn, "beacon", tenantId, "{\"tampered\":true}", Ct);
        GxPDurableAuditVerificationResult beaconTampered = await verifier.VerifyAsync(tenantId, cancellationToken: Ct);
        beaconTampered.Verified.Should().BeFalse();
        beaconTampered.Status.Should().Be(GxPAuditVerificationStatus.Tampered);
        beaconTampered.Message.Should().Contain("beacon");
        beaconTampered.SchemaResults!.Single(s => s.SchemaName == "beacon").Status.Should().Be(GxPAuditVerificationStatus.Tampered);

        // Restore beacon row before testing allocate tamper redaction.
        await TamperSchemaAuditRowAsync(conn, "beacon", tenantId, "{\"ok\":true}", Ct);
        (await verifier.VerifyAsync(tenantId, cancellationToken: Ct)).Verified.Should().BeTrue();

        // 3. Tamper allocate schema -> Status = "tampered", naming "allocate", with ZERO payload/participant leak.
        await TamperSchemaAuditRowAsync(conn, "allocate", tenantId, $"{{\"arm\":\"{blindedArmMarker}-TAMPERED\"}}", Ct);
        GxPDurableAuditVerificationResult allocateTampered = await verifier.VerifyAsync(tenantId, cancellationToken: Ct);
        allocateTampered.Verified.Should().BeFalse();
        allocateTampered.Status.Should().Be(GxPAuditVerificationStatus.Tampered);
        allocateTampered.Message.Should().Contain("allocate");

        GxPSchemaAuditVerificationResult allocateSchemaResult = allocateTampered.SchemaResults!.Single(s => s.SchemaName == "allocate");
        allocateSchemaResult.Status.Should().Be(GxPAuditVerificationStatus.Tampered);
        allocateSchemaResult.FailureReason.Should().NotBeNullOrWhiteSpace();

        string combinedDiagnostics = string.Join(" | ", allocateTampered.Message, allocateTampered.FailureReason, allocateSchemaResult.FailureReason);
        combinedDiagnostics.Should().NotContain(blindedArmMarker);
        combinedDiagnostics.Should().NotContain(blindedParticipantMarker);
        combinedDiagnostics.Should().NotContain("AllocateRandomizationAllocation");
    }

    [Fact]
    [GxPRequirement("PLAT-NFR-703")]
    [GxPRequirement("CORE-NFR-703")]
    [KernelRule("K-PROV-1")]
    public async Task AuditVerifier_FailsClosedOnMissingStorageAndMissingDbContext_AndAllowsExistingEmptyLedger()
    {
        fixture.SkipIfUnavailable();
        string conn = fixture.ConnectionString!;
        await MigrateAllProductAndCoreSchemasAsync(conn, Ct);

        ClinicalTenantId tenantId = ClinicalTenantId.New();

        // 1. Existing schema with NO audit_log_entries table (PostgreSQL 42P01 UndefinedTable).
        const string missingTableSchema = "audit_missing_table_test";
        await using (var pg = new NpgsqlConnection(conn))
        {
            await pg.OpenAsync(Ct);
            await using var dropSchema = new NpgsqlCommand($"DROP SCHEMA IF EXISTS \"{missingTableSchema}\" CASCADE; CREATE SCHEMA \"{missingTableSchema}\";", pg);
            await dropSchema.ExecuteNonQueryAsync(Ct);
        }

        try
        {
            await using ServiceProvider missingTableProvider = new ServiceCollection()
                .AddDbContext<MissingTableAuditDbContext>(o => o.UseNpgsql(conn))
                .BuildServiceProvider();

            var missingTableVerifier = new PostgresGxPProductAuditVerifier<MissingTableAuditDbContext>(
                missingTableProvider.GetRequiredService<IServiceScopeFactory>(),
                new GxPProductAuditSchema<MissingTableAuditDbContext>(missingTableSchema));

            await using (AsyncServiceScope scope = missingTableProvider.CreateAsyncScope())
            {
                MissingTableAuditDbContext db = scope.ServiceProvider.GetRequiredService<MissingTableAuditDbContext>();
                GxPAuditChainVerificationOutcome directOutcome = await GxPAuditChainVerifier
                    .VerifyDbContextChainAsync(db, tenantId, cancellationToken: Ct);
                directOutcome.IsEmpty.Should().BeFalse("missing audit ledger table must never be classified as empty");
                directOutcome.Result.IsValid.Should().BeFalse();
                directOutcome.Result.FailureReason.Should().Contain(missingTableSchema);
            }

            GxPSchemaAuditVerificationResult missingTableResult = await missingTableVerifier
                .VerifySchemaAsync(tenantId, cancellationToken: Ct);
            missingTableResult.Verified.Should().BeFalse("missing audit ledger table must return Verified = false");
            missingTableResult.Status.Should().Be(GxPAuditVerificationStatus.Tampered);
            missingTableResult.FailureReason.Should().NotBeNullOrWhiteSpace();

            // 2. Existing migrated empty ledger (lens.audit_log_entries with 0 rows for this tenant) -> Verified = true, UninitializedEmpty.
            await using ServiceProvider existingEmptyProvider = new ServiceCollection()
                .AddDbContext<LensDbContext>(o => o.UseNpgsql(conn))
                .BuildServiceProvider();

            var existingEmptyVerifier = new PostgresGxPProductAuditVerifier<LensDbContext>(
                existingEmptyProvider.GetRequiredService<IServiceScopeFactory>(),
                new GxPProductAuditSchema<LensDbContext>(LensDbContext.LensSchemaName));

            await using (AsyncServiceScope scope = existingEmptyProvider.CreateAsyncScope())
            {
                LensDbContext db = scope.ServiceProvider.GetRequiredService<LensDbContext>();
                GxPAuditChainVerificationOutcome emptyOutcome = await GxPAuditChainVerifier
                    .VerifyDbContextChainAsync(db, tenantId, cancellationToken: Ct);
                emptyOutcome.IsEmpty.Should().BeTrue("a completed zero-row query against an existing table is legitimately empty");
            }

            GxPSchemaAuditVerificationResult existingEmptyResult = await existingEmptyVerifier
                .VerifySchemaAsync(tenantId, cancellationToken: Ct);
            existingEmptyResult.Verified.Should().BeTrue("an existing empty ledger table should report Verified = true");
            existingEmptyResult.Status.Should().Be(GxPAuditVerificationStatus.UninitializedEmpty);
            existingEmptyResult.VerifiedCount.Should().Be(0);

            // 3. Missing registered DbContext -> Verified = false (both generic product verifier and AllocateProductAuditVerifier).
            await using ServiceProvider emptyServices = new ServiceCollection().BuildServiceProvider();
            IServiceScopeFactory emptyScopeFactory = emptyServices.GetRequiredService<IServiceScopeFactory>();

            var unregisteredProductVerifier = new PostgresGxPProductAuditVerifier<LensDbContext>(
                emptyScopeFactory,
                new GxPProductAuditSchema<LensDbContext>(LensDbContext.LensSchemaName));
            GxPSchemaAuditVerificationResult unregisteredProductResult = await unregisteredProductVerifier
                .VerifySchemaAsync(tenantId, cancellationToken: Ct);
            unregisteredProductResult.Verified.Should().BeFalse("a missing registered DbContext must return Verified = false");
            unregisteredProductResult.Status.Should().Be(GxPAuditVerificationStatus.Tampered);
            unregisteredProductResult.FailureReason.Should().Contain(nameof(LensDbContext));

            var unregisteredAllocateVerifier = new AllocateProductAuditVerifier(emptyScopeFactory);
            GxPSchemaAuditVerificationResult unregisteredAllocateResult = await unregisteredAllocateVerifier
                .VerifySchemaAsync(tenantId, cancellationToken: Ct);
            unregisteredAllocateResult.Verified.Should().BeFalse("a missing registered AllocateDbContext must return Verified = false");
            unregisteredAllocateResult.Status.Should().Be(GxPAuditVerificationStatus.Tampered);
            unregisteredAllocateResult.FailureReason.Should().Be(AllocateProductAuditVerifier.RedactedTamperReason);
        }
        finally
        {
            await using var pg = new NpgsqlConnection(conn);
            await pg.OpenAsync(Ct);
            await using var cleanup = new NpgsqlCommand($"DROP SCHEMA IF EXISTS \"{missingTableSchema}\" CASCADE;", pg);
            await cleanup.ExecuteNonQueryAsync(Ct);
        }
    }

    private sealed class MissingTableAuditDbContext(DbContextOptions<MissingTableAuditDbContext> options)
        : GxPModuleDbContext(options, "audit_missing_table_test")
    {
    }

    private static Task<GxPAuditChainEntry> AppendEntryAsync<TContext>(
        IServiceProvider services,
        ClinicalTenantId tenantId,
        string entityName,
        string entityKey,
        string payloadJson,
        DateTimeOffset occurredAtUtc,
        CancellationToken ct)
        where TContext : GxPModuleDbContext
    {
        IGxPMerkleAuditService<TContext> audit = services.GetRequiredService<IGxPMerkleAuditService<TContext>>();
        return audit.AppendAsync(
            new GxPAuditEntryInput(tenantId, "audit-test-actor", "CREATE", entityName, entityKey, "Multi-schema verification seed", payloadJson, occurredAtUtc),
            ct);
    }

    private static async Task TamperSchemaAuditRowAsync(
        string conn,
        string schema,
        ClinicalTenantId tenantId,
        string newChangesJson,
        CancellationToken ct)
    {
        await using var pg = new NpgsqlConnection(conn);
        await pg.OpenAsync(ct);
        await using NpgsqlTransaction tx = await pg.BeginTransactionAsync(ct);
        await using (var disableTriggers = new NpgsqlCommand($"ALTER TABLE \"{schema}\".audit_log_entries DISABLE TRIGGER USER", pg, tx))
        {
            await disableTriggers.ExecuteNonQueryAsync(ct);
        }

        await using (var update = new NpgsqlCommand($"UPDATE \"{schema}\".audit_log_entries SET \"ChangesJson\" = @json WHERE tenant_id = @tid", pg, tx))
        {
            update.Parameters.AddWithValue("json", newChangesJson);
            update.Parameters.AddWithValue("tid", tenantId.Value);
            await update.ExecuteNonQueryAsync(ct);
        }

        await using (var enableTriggers = new NpgsqlCommand($"ALTER TABLE \"{schema}\".audit_log_entries ENABLE TRIGGER USER", pg, tx))
        {
            await enableTriggers.ExecuteNonQueryAsync(ct);
        }

        await tx.CommitAsync(ct);
    }

    private static async Task<long> CountAuditRowsAsync(string conn, string schema, ClinicalTenantId tenantId, CancellationToken ct)
    {
        await using var pg = new NpgsqlConnection(conn);
        await pg.OpenAsync(ct);
        await using var cmd = new NpgsqlCommand($"SELECT COUNT(*) FROM \"{schema}\".audit_log_entries WHERE tenant_id = @tid", pg);
        cmd.Parameters.AddWithValue("tid", tenantId.Value);
        return Convert.ToInt64(await cmd.ExecuteScalarAsync(ct));
    }

    private static async Task<string> CreateAllocateRoleConnectionAsync(string adminConn, CancellationToken ct)
    {
        string roleName = $"allocate_audit_rls_{Guid.NewGuid():N}";
        await using var pg = new NpgsqlConnection(adminConn);
        await pg.OpenAsync(ct);
        await using var cmd = new NpgsqlCommand(
            $"""
            CREATE ROLE "{roleName}" LOGIN PASSWORD 'test_rls_pw' NOSUPERUSER NOBYPASSRLS IN ROLE cadence_allocate_role;
            GRANT USAGE ON SCHEMA "kernel" TO "{roleName}";
            GRANT EXECUTE ON FUNCTION "kernel".current_tenant_id() TO "{roleName}";
            """,
            pg);
        await cmd.ExecuteNonQueryAsync(ct);

        return new NpgsqlConnectionStringBuilder(CadenceDatabaseExtensions.WithModuleSchema(adminConn, AllocateDbContext.AllocateSchemaName))
        {
            Username = roleName,
            Password = "test_rls_pw", // pragma: allowlist secret
        }.ConnectionString;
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
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IHostedService>();
                services.AddLogging(logging =>
                {
                    logging.AddFilter("Microsoft.EntityFrameworkCore", LogLevel.None);
                    logging.AddFilter("MassTransit", LogLevel.None);
                });
            });
        });

    private static async Task MigrateAllProductAndCoreSchemasAsync(string conn, CancellationToken ct)
    {
        await using (var pg = new NpgsqlConnection(conn))
        {
            await pg.OpenAsync(ct);
            await using var cmd = new NpgsqlCommand(
                """
                CREATE SCHEMA IF NOT EXISTS "core";
                CREATE SCHEMA IF NOT EXISTS "assure";
                CREATE SCHEMA IF NOT EXISTS "blueprint";
                CREATE SCHEMA IF NOT EXISTS "folio";
                CREATE SCHEMA IF NOT EXISTS "lens";
                CREATE SCHEMA IF NOT EXISTS "vigil";
                """,
                pg);
            await cmd.ExecuteNonQueryAsync(ct);
        }

        await MigrateDbContextAsync(
            new CoreSignatureTokenDbContext(
                new DbContextOptionsBuilder<CoreSignatureTokenDbContext>()
                    .UseNpgsql(conn, n => n.MigrationsHistoryTable("__EFMigrationsHistory", CoreSignatureTokenDbContext.CoreSchemaName))
                    .ConfigureWarnings(w => w.Ignore(RelationalEventId.PendingModelChangesWarning))
                    .Options),
            ct);

        await MigrateDbContextAsync(
            new CoreAuditDbContext(
                new DbContextOptionsBuilder<CoreAuditDbContext>()
                    .UseNpgsql(conn, n => n.MigrationsHistoryTable(CoreAuditDbContext.MigrationsHistoryTableName, CoreAuditDbContext.CoreSchemaName))
                    .Options),
            ct);

        await MigrateDbContextAsync(
            new CoreAuthorityDbContext(
                new DbContextOptionsBuilder<CoreAuthorityDbContext>()
                    .UseNpgsql(conn, n => n.MigrationsHistoryTable(CoreAuthorityDbContext.MigrationsHistoryTableName, CoreAuthorityDbContext.CoreSchemaName))
                    .Options),
            ct);

        await MigrateDbContextAsync(
            new AssureDbContext(
                new DbContextOptionsBuilder<AssureDbContext>()
                    .UseNpgsql(conn, n => n.MigrationsHistoryTable("__EFMigrationsHistory", AssureDbContext.AssureSchemaName))
                    .ConfigureWarnings(w => w.Ignore(RelationalEventId.PendingModelChangesWarning))
                    .Options),
            ct);

        await MigrateDbContextAsync(
            new BlueprintDbContext(
                new DbContextOptionsBuilder<BlueprintDbContext>()
                    .UseNpgsql(conn, n => n.MigrationsHistoryTable("__EFMigrationsHistory", BlueprintDbContext.BlueprintSchemaName))
                    .ConfigureWarnings(w => w.Ignore(RelationalEventId.PendingModelChangesWarning))
                    .Options),
            ct);

        await MigrateDbContextAsync(
            new FolioDbContext(
                new DbContextOptionsBuilder<FolioDbContext>()
                    .UseNpgsql(conn, n => n.MigrationsHistoryTable("__EFMigrationsHistory", FolioDbContext.FolioSchemaName))
                    .ConfigureWarnings(w => w.Ignore(RelationalEventId.PendingModelChangesWarning))
                    .Options),
            ct);

        await MigrateDbContextAsync(
            new LensDbContext(
                new DbContextOptionsBuilder<LensDbContext>()
                    .UseNpgsql(conn, n => n.MigrationsHistoryTable("__EFMigrationsHistory", LensDbContext.LensSchemaName))
                    .ConfigureWarnings(w => w.Ignore(RelationalEventId.PendingModelChangesWarning))
                    .Options),
            ct);

        await MigrateDbContextAsync(
            new VigilDbContext(
                new DbContextOptionsBuilder<VigilDbContext>()
                    .UseNpgsql(conn, n => n.MigrationsHistoryTable("__EFMigrationsHistory", VigilDbContext.VigilSchemaName))
                    .ConfigureWarnings(w => w.Ignore(RelationalEventId.PendingModelChangesWarning))
                    .Options),
            ct);
    }

    private static async Task MigrateDbContextAsync(DbContext db, CancellationToken ct)
    {
        await using (db)
        {
            await db.Database.MigrateAsync(ct);
        }
    }
}
