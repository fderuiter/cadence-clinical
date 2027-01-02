using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Database.Tenancy;
using Cadence.Kernel;
using Cadence.Kernel.Application;
using Cadence.Kernel.Application.Authorization;
using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Application.Events;
using Cadence.Kernel.Application.Simulation;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Persistence;
using Cadence.Kernel.Persistence.Navigation;
using Cadence.Kernel.Persistence.Simulation;
using Cadence.Kernel.References;
using Cadence.Kernel.Security;
using Cadence.Kernel.Time;
using Cadence.Kernel.Trust;
using Cadence.Products.Blueprint.Contracts;
using Cadence.Products.Blueprint.Persistence;
using Cadence.Security.Authentication;
using Cadence.Testing;
using Cadence.Testing.Security;
using Cadence.TestSupport.Hosting;

using FluentAssertions;

using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Npgsql;

using Xunit;

namespace Cadence.Products.Blueprint.IntegrationTests;

/// <summary>
/// Real-PostgreSQL, real-Kernel host proof for <c>CAD-3281</c> Blueprint compile lock semantics:
/// verifies that compiling a brand-new study not yet registered in the Clinical Kernel succeeds,
/// compiling an unlocked registered study succeeds, and compiling a locked study is refused with
/// HTTP <c>423 Locked</c> (<c>LOCK_ACTIVE</c>) and zero persisted mutations.
/// </summary>
[Trait("Category", "Integration")]
public sealed class BlueprintCompileKernelLockPostgresTests(BlueprintPostgresFixture database)
    : IClassFixture<BlueprintPostgresFixture>
{
    private static readonly JsonSerializerOptions SnakeCaseJson = BlueprintPostgresFixture.SnakeCaseJson;

    private const string SampleUsdm = """
        {
          "usdmVersion": "4.0.0",
          "study": {
            "id": "STUDY-BP-LOCK",
            "name": "Blueprint Lock Proof Study",
            "versions": [
              {
                "id": "SV-1",
                "titles": [
                  { "id": "T-1", "text": "Blueprint Lock Proof Study", "type": { "code": "C207616", "decode": "Official Study Title" } }
                ],
                "studyDesigns": [
                  {
                    "id": "SD-1",
                    "epochs": [ { "id": "EP-1", "name": "Screening" } ],
                    "encounters": [ { "id": "ENC-1", "name": "Screening Visit" } ],
                    "activities": [
                      { "id": "ACT-1", "name": "Vitals" }
                    ],
                    "scheduleTimelines": [
                      {
                        "id": "TL-1",
                        "mainTimeline": true,
                        "entryId": "SAI-1",
                        "instances": [
                          {
                            "id": "SAI-1",
                            "instanceType": "ScheduledActivityInstance",
                            "epochId": "EP-1",
                            "encounterId": "ENC-1",
                            "activityIds": [ "ACT-1" ]
                          }
                        ],
                        "timings": [
                          {
                            "id": "TIM-1",
                            "type": { "code": "C71148", "decode": "Fixed Reference" },
                            "value": "P1D",
                            "relativeFromScheduledInstanceId": "SAI-1",
                            "relativeToScheduledInstanceId": "SAI-1"
                          }
                        ]
                      }
                    ]
                  }
                ]
              }
            ]
          }
        }
        """;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-SCOPE-1")]
    public async Task CompileProtocol_AllowsUnregisteredBrandNewStudy_AndRefusesLockedRegisteredStudyWith423()
    {
        database.SkipIfUnavailable();
        string connection = database.AdminDatabaseConnectionString!;
        await MigrateSchemasAsync(connection, Ct);

        await using SingleProductTestHost host = await BlueprintPostgresFixture.StartLiveHostAsync(
            connection,
            builder =>
            {
                builder.ConfigureServices(services =>
                {
                    services.AddHttpContextAccessor();
                    services
                        .AddKernelPersistence(connection)
                        .AddKernelScopeGraph()
                        .AddKernelAuthorization()
                        .AddKernelAuthorityEvaluator()
                        .AddKernelSimulationInputs()
                        .AddKernelSimulation()
                        .AddKernelCommandPipeline()
                        .AddKernelInProcessEvents();
                    services.TryAddScoped<ServiceActorScope>();
                    services.RemoveAll<ICurrentActor>();
                    services.AddScoped<ICurrentActor, HttpOrServiceActorResolver>();
                    services.RemoveAll<IAuthorizer>();
                    services.RemoveAll<IAuthorizationProbe>();
                    services.RemoveAll<INodeVisibility>();
                    services.AddSingleton<IAuthorizer>(new AllowAllAuthorizer());
                    services.AddScoped<IAuthorizationProbe>(sp => new AllowAllAuthorizationProbe(sp.GetRequiredService<ICurrentActor>()));
                    services.AddSingleton<INodeVisibility>(new AllowAllNodeVisibility());
                    services.Replace(ServiceDescriptor.Scoped<IGxPClinicalWriteLock, LiveKernelCompileLockAdapter>());
                });
            },
            Ct);

        TenantId tenantId = TenantId.New();
        OrganizationId sponsorId = OrganizationId.New();
        StudyId registeredStudyId = StudyId.New();
        ClinicalStudyId unregisteredStudyKey = ClinicalStudyId.New();
        string suffix = Guid.NewGuid().ToString("N")[..8];
        const string actorSubject = "blueprint-lock-designer";

        using (IServiceScope seedScope = host.Services.CreateScope())
        {
            seedScope.ServiceProvider.GetRequiredService<ServiceActorScope>().Actor = Actor.Person(actorSubject);
            IKernelCommandSender sender = seedScope.ServiceProvider.GetRequiredService<IKernelCommandSender>();
            (await sender.SendAsync(new ProvisionTenant(tenantId, tenantId.Value.ToString("D"), $"Lock Tenant {suffix}", $"lt-{suffix}", "Blueprint lock test"), cancellationToken: Ct))
                .IsSuccess.Should().BeTrue();
            (await sender.SendAsync(new RegisterOrganization(tenantId, sponsorId, $"LORG-{suffix}", $"Lock Sponsor {suffix}", OrganizationKind.Sponsor, $"lorg-{suffix}", "Blueprint lock test"), cancellationToken: Ct))
                .IsSuccess.Should().BeTrue();
            (await sender.SendAsync(new RegisterStudy(tenantId, registeredStudyId, sponsorId, $"LSTUDY-{suffix}", "Blueprint Lock Study", "Phase 2", $"lstudy-{suffix}", "Blueprint lock test"), cancellationToken: Ct))
                .IsSuccess.Should().BeTrue();
        }

        var clinicalTenant = new ClinicalTenantId(tenantId.Value);
        var registeredStudyKey = new ClinicalStudyId(registeredStudyId.Value);
        GatewayIdentity designer = TestSecurityContext.Identity(actorSubject, "sysadmin") with
        {
            TenantId = clinicalTenant.ToString(),
            StudyIds = [unregisteredStudyKey.ToString(), registeredStudyKey.ToString()],
        };
        BlueprintPostgresFixture.GrantBlueprintAuthorities(host.Services, clinicalTenant, designer.UserId, unregisteredStudyKey);
        BlueprintPostgresFixture.GrantBlueprintAuthorities(host.Services, clinicalTenant, designer.UserId, registeredStudyKey);
        using HttpClient client = host.CreateSignedClient(designer);

        // 1. Brand-new study NOT yet registered in the Kernel compiles successfully (200 OK).
        HttpResponseMessage unregisteredResp = await client.PostAsJsonAsync(
            "/api/v1/blueprint/compilations",
            new BlueprintCompilationRequest(clinicalTenant, unregisteredStudyKey, "v1.0-new", SampleUsdm, [], [], "Initial compile before kernel registration", "usdm_json", "new.usdm.json"),
            SnakeCaseJson,
            Ct);
        unregisteredResp.StatusCode.Should().Be(HttpStatusCode.OK, await unregisteredResp.Content.ReadAsStringAsync(Ct));

        // 2. Registered unlocked study compiles successfully (200 OK).
        HttpResponseMessage unlockedResp = await client.PostAsJsonAsync(
            "/api/v1/blueprint/compilations",
            new BlueprintCompilationRequest(clinicalTenant, registeredStudyKey, "v1.0-open", SampleUsdm, [], [], "Compile unlocked registered study", "usdm_json", "open.usdm.json"),
            SnakeCaseJson,
            Ct);
        unlockedResp.StatusCode.Should().Be(HttpStatusCode.OK, await unlockedResp.Content.ReadAsStringAsync(Ct));

        long buildsBeforeLock = await CountTenantRowsAsync(connection, tenantId.Value, "blueprint_protocol_builds", Ct);
        long auditBeforeLock = await CountTenantRowsAsync(connection, tenantId.Value, "audit_log_entries", Ct);
        buildsBeforeLock.Should().Be(2);

        // 3. Apply a real Kernel study freeze on registeredStudyId -> compile returns 423 Locked with zero new rows.
        using (IServiceScope lockScope = host.Services.CreateScope())
        {
            lockScope.ServiceProvider.GetRequiredService<ServiceActorScope>().Actor = Actor.Person(actorSubject);
            IKernelCommandSender sender = lockScope.ServiceProvider.GetRequiredService<IKernelCommandSender>();
            IClock kernelClock = lockScope.ServiceProvider.GetRequiredService<IClock>();
            AssertionId lockId = AssertionId.New();
            NodeRef target = NodeRef.For(registeredStudyId);
            CommandResult<AttestationId> attest = await sender.SendAsync(
                new Attest(tenantId, AttestationId.New(), AttestationMeaning.Approved, LockStatement.Target(lockId, LockStatement.Apply(lockId, LockKind.Frozen, target)), kernelClock.UtcNow.AddMinutes(-1), "pwd+otp", Guid.NewGuid().ToString("N"), "Approve study freeze"),
                cancellationToken: Ct);
            attest.IsSuccess.Should().BeTrue(attest.Error?.Message);
            CommandResult<LockState> locked = await sender.SendAsync(
                new ApplyLock(tenantId, lockId, registeredStudyId, target, LockKind.Frozen, attest.Value!, Guid.NewGuid().ToString("N"), "Freeze study for lock test"),
                cancellationToken: Ct);
            locked.IsSuccess.Should().BeTrue(locked.Error?.Message);
        }

        HttpResponseMessage lockedResp = await client.PostAsJsonAsync(
            "/api/v1/blueprint/compilations",
            new BlueprintCompilationRequest(clinicalTenant, registeredStudyKey, "v2.0-locked", SampleUsdm, [], [], "Compile locked study", "usdm_json", "locked.usdm.json"),
            SnakeCaseJson,
            Ct);
        string lockedBody = await lockedResp.Content.ReadAsStringAsync(Ct);
        lockedResp.StatusCode.Should().Be(HttpStatusCode.Locked, lockedBody);
        lockedBody.Should().Contain(GxPClinicalScopeLockedException.LockActiveCode);

        (await CountTenantRowsAsync(connection, tenantId.Value, "blueprint_protocol_builds", Ct)).Should().Be(buildsBeforeLock);
        (await CountTenantRowsAsync(connection, tenantId.Value, "audit_log_entries", Ct)).Should().Be(auditBeforeLock);
    }

    private static async Task<long> CountTenantRowsAsync(string connectionString, Guid tenantId, string tableName, CancellationToken ct)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(ct);
        await using var cmd = new NpgsqlCommand($"SELECT COUNT(*) FROM blueprint.{tableName} WHERE tenant_id = @tenant;", conn);
        cmd.Parameters.AddWithValue("tenant", tenantId);
        return Convert.ToInt64(await cmd.ExecuteScalarAsync(ct));
    }

    private static async Task MigrateSchemasAsync(string connectionString, CancellationToken ct)
    {
        await using (var bootstrap = new NpgsqlConnection(connectionString))
        {
            await bootstrap.OpenAsync(ct);
            await using var dropStub = new NpgsqlCommand(
                """
                DO $$
                BEGIN
                    IF NOT EXISTS (
                        SELECT 1
                        FROM information_schema.tables
                        WHERE table_schema = 'kernel' AND table_name = '__EFMigrationsHistory'
                    ) THEN
                        DROP SCHEMA IF EXISTS kernel CASCADE;
                    END IF;
                END
                $$;
                """,
                bootstrap);
            await dropStub.ExecuteNonQueryAsync(ct);
        }

        await KernelDatabase.MigrateAsync(connectionString, ct);
        await BlueprintPostgresFixture.MigrateCoreSchemasAsync(connectionString, ct);

        await using (var conn = new NpgsqlConnection(connectionString))
        {
            await conn.OpenAsync(ct);
            await using var cmd = new NpgsqlCommand("CREATE SCHEMA IF NOT EXISTS blueprint;", conn);
            await cmd.ExecuteNonQueryAsync(ct);
        }

        DbContextOptions<BlueprintDbContext> bpOptions = new DbContextOptionsBuilder<BlueprintDbContext>()
            .UseNpgsql(connectionString, npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", BlueprintDbContext.BlueprintSchemaName))
            .Options;
        await using var bpDb = new BlueprintDbContext(bpOptions);
        await bpDb.Database.MigrateAsync(ct);
    }

    private sealed class LiveKernelCompileLockAdapter(ILockRecords locks, ICurrentTenantAccessor tenantAccessor) : IGxPClinicalWriteLock
    {
        public Task<bool> IsWritableAsync(string studyCode, string? siteCode, string? subjectCode, CancellationToken cancellationToken) =>
            CheckAsync(studyCode, siteCode, subjectCode, enrollmentId: null, requireStudyExists: true, cancellationToken);

        public Task<bool> IsWritableAsync(string studyCode, string? siteCode, string? subjectCode, Guid? enrollmentId, CancellationToken cancellationToken) =>
            CheckAsync(studyCode, siteCode, subjectCode, enrollmentId, requireStudyExists: true, cancellationToken);

        public Task<bool> IsWritableOrUnregisteredAsync(string studyCode, CancellationToken cancellationToken) =>
            CheckAsync(studyCode, siteCode: null, subjectCode: null, enrollmentId: null, requireStudyExists: false, cancellationToken);

        private async Task<bool> CheckAsync(string studyCode, string? siteCode, string? subjectCode, Guid? enrollmentId, bool requireStudyExists, CancellationToken cancellationToken)
        {
            Guid? tenantGuid = await tenantAccessor.GetCurrentTenantIdAsync(cancellationToken);
            if (tenantGuid is not { } tenantId || tenantId == Guid.Empty)
            {
                return false;
            }

            ScopeWriteLockCheck check = await locks.CheckScopeWriteLockAsync(
                new TenantId(tenantId),
                studyCode.Trim(),
                string.IsNullOrWhiteSpace(siteCode) ? null : siteCode.Trim(),
                string.IsNullOrWhiteSpace(subjectCode) ? null : subjectCode.Trim(),
                enrollmentId: enrollmentId is { } eid && eid != Guid.Empty ? eid : null,
                cancellationToken);
            return (!requireStudyExists || check.StudyExists) && !check.Locked;
        }
    }

    private sealed class HttpOrServiceActorResolver(IHttpContextAccessor accessor, ServiceActorScope serviceScope) : ICurrentActor
    {
        public Actor? Actor
        {
            get
            {
                if (serviceScope.Actor is { } scoped)
                {
                    return scoped;
                }

                string? userId = accessor.HttpContext?.User.FindFirst("sub")?.Value
                    ?? accessor.HttpContext?.User.Identity?.Name;
                return string.IsNullOrWhiteSpace(userId) ? null : Cadence.Kernel.Commands.Actor.Person(userId);
            }
        }
    }

    private sealed class AllowAllAuthorizer : IAuthorizer
    {
        public ValueTask<AuthorizationDecision> AuthorizeAsync(Actor actor, ICommand command, CancellationToken cancellationToken) =>
            ValueTask.FromResult(AuthorizationDecision.Permit());
    }

    private sealed class AllowAllNodeVisibility : INodeVisibility
    {
        public ValueTask<IReadOnlyDictionary<NodeRef, MaskReason>> MaskAsync(
            TenantId tenant,
            Actor reader,
            IReadOnlyCollection<NodeRef> nodes,
            CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyDictionary<NodeRef, MaskReason>>(new Dictionary<NodeRef, MaskReason>());
    }

    private sealed class AllowAllAuthorizationProbe(ICurrentActor currentActor) : IAuthorizationProbe
    {
        public ValueTask<AuthorizationDecision> CanIAsync(
            TenantId tenant,
            Capability capability,
            NodeRef resource,
            CancellationToken cancellationToken) =>
            ValueTask.FromResult(currentActor.Actor is null
                ? new AuthorizationDecision(false, "Unauthenticated")
                : new AuthorizationDecision(true));

        public ValueTask<IReadOnlyList<CommandAvailability>> GetCommandsAsync(
            TenantId tenant,
            NodeRef resource,
            CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<CommandAvailability>>([]);
    }
}
