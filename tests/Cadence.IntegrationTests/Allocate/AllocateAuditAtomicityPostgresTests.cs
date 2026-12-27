using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Time;
using Cadence.Database.Audit;
using Cadence.Database.Tenancy;
using Cadence.Products.Allocate;
using Cadence.Products.Allocate.Contracts;
using Cadence.Products.Allocate.Persistence;
using Cadence.Products.Allocate.Randomization;
using Cadence.Products.Allocate.SupplyCustody;
using Cadence.Products.Allocate.Unblinding;
using Cadence.Testing;
using Cadence.Testing.Security;
using Cadence.TestSupport.Database;

using FluentAssertions;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Npgsql;

using Xunit;

namespace Cadence.IntegrationTests.Allocate;

/// <summary>
/// Real-PostgreSQL proofs that every randomization, unblinding and supply custody write commits or rolls back together
/// with the Merkle audit entry that describes it (21 CFR 11.10(e)).
/// </summary>
[Trait("Category", "Integration")]
public sealed class AllocateAuditAtomicityPostgresTests(ThrowawayPostgresDatabase database)
    : IClassFixture<ThrowawayPostgresDatabase>
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public Task RegisterScheme() => VerifyAsync(
        "REGISTER_SCHEME",
        static (_, _, _) => Task.FromResult(Guid.Empty),
        static async (services, study, _, ct) => (await RegisterSchemeAsync(services, study, ct)).AuditBlockHash);

    [Fact]
    public Task RandomizeParticipant() => VerifyAsync(
        "RANDOMIZE_PARTICIPANT",
        static async (services, study, ct) => (await RegisterSchemeAsync(services, study, ct)).SchemeId,
        static async (services, study, schemeId, ct) => (await RandomizeAsync(services, study, schemeId, ct)).AuditBlockHash);

    [Fact]
    public Task EmergencyUnblind() => VerifyAsync(
        "EMERGENCY_UNBLIND",
        ArrangeAllocationAsync,
        static async (services, study, allocationId, ct) => (await UnblindAsync(services, study, allocationId, ct)).AuditBlockHash);

    [Fact]
    public Task SignEmergencyUnblinding() => VerifyAsync(
        (arrange, ct) => ProductWriteAtomicity.VerifySignedWriteAsync(
            database.AdminDatabaseConnectionString!, arrange, ct),
        ArrangeAllocationAsync,
        static async (services, study, allocationId, ct) => (await UnblindAsync(services, study, allocationId, ct)).AuditBlockHash);

    [Fact]
    public Task RecordFailedUnblindingAttempt() => VerifyAsync(
        "EMERGENCY_UNBLIND_FAILED",
        static (_, _, _) => Task.FromResult(Guid.Empty),
        static async (services, study, _, ct) =>
        {
            await services.GetRequiredService<IAllocateUnblindingService>().RecordFailedUnblindingAttemptAsync(
                study.Caller, study.Key, null, "STEP_UP_REJECTED", "Step-up token expired", "raw-token", ct);
            return null;
        });

    [Fact]
    public Task FailUnblindingNotification() => VerifyAsync(
        "UNBLINDING_NOTIFICATION_FAILED",
        static async (services, study, ct) =>
        {
            Guid allocationId = await ArrangeAllocationAsync(services, study, ct);
            Guid eventId = (await UnblindAsync(services, study, allocationId, ct)).UnblindingEventId;

            // Past its delivery deadline, so the next failed delivery is final.
            services.GetRequiredService<FakeGxPClock>().Advance(AllocateUnblindingService.NotificationSla);
            return eventId;
        },
        static async (services, _, _, ct) =>
        {
            int dispatched = await services.GetRequiredService<IAllocateUnblindingNotificationDispatcher>().DispatchPendingAsync(ct);
            dispatched.Should().Be(0);
            return null;
        });

    [Fact]
    public Task ReceiveKit() => VerifyAsync(
        "RECEIVE_SUPPLY_KIT",
        static (_, _, _) => Task.FromResult(Guid.Empty),
        static async (services, study, _, ct) => (await ReceiveKitAsync(services, study, ct)).AuditBlockHash);

    [Fact]
    public Task DispenseKit() => VerifyAsync(
        "DISPENSE_SUPPLY_KIT",
        static async (services, study, ct) => (await ReceiveKitAsync(services, study, ct)).KitId,
        static async (services, study, kitId, ct) => (await DispenseKitAsync(services, study, kitId, ct)).AuditBlockHash);

    [Fact]
    public Task ReconcileKit() => VerifyAsync(
        "RECONCILE_SUPPLY_KIT",
        static async (services, study, ct) =>
            (await DispenseKitAsync(services, study, (await ReceiveKitAsync(services, study, ct)).KitId, ct)).KitId,
        static async (services, study, kitId, ct) =>
            (await services.GetRequiredService<IAllocateSupplyCustodyService>()
                .ReconcileKitAsync(study.Caller, study.Tenant, study.Key, kitId, "Reconcile kit", ct)).AuditBlockHash);

    private Task VerifyAsync(
        string auditAction,
        Func<IServiceProvider, StudyUnderTest, CancellationToken, Task<Guid>> arrangeAsync,
        Func<IServiceProvider, StudyUnderTest, Guid, CancellationToken, Task<string?>> writeAsync) =>
        VerifyAsync(
            (arrange, ct) => ProductWriteAtomicity.VerifyAsync(
                database.AdminDatabaseConnectionString!, AllocateDbContext.AllocateSchemaName, auditAction, arrange, ct),
            arrangeAsync,
            writeAsync);

    private async Task VerifyAsync(
        Func<Func<CancellationToken, Task<ArrangedProductWrite>>, CancellationToken, Task> verifyAsync,
        Func<IServiceProvider, StudyUnderTest, CancellationToken, Task<Guid>> arrangeAsync,
        Func<IServiceProvider, StudyUnderTest, Guid, CancellationToken, Task<string?>> writeAsync)
    {
        database.SkipIfUnavailable();
        await MigrateAsync(TestContext.Current.CancellationToken);
        await using ServiceProvider services = BuildServiceProvider(database.ConnectionString!);

        await verifyAsync(
            async cancellationToken =>
            {
                var study = new StudyUnderTest();
                services.GetRequiredService<IGxPAuthorityStore>().Grant(
                    study.Tenant, study.Caller.ActorId, AllocateUnblindingService.EmergencyUnblindCapability, study.Key.ToString());
                Guid arranged = await InTenantScopeAsync(services, study, scoped => arrangeAsync(scoped, study, cancellationToken));
                return new ArrangedProductWrite(
                    study.Tenant,
                    ct => InTenantScopeAsync(services, study, scoped => writeAsync(scoped, study, arranged, ct)));
            },
            TestContext.Current.CancellationToken);
    }

    private static async Task<T> InTenantScopeAsync<T>(
        IServiceProvider services,
        StudyUnderTest study,
        Func<IServiceProvider, Task<T>> actAsync)
    {
        using IServiceScope scope = services.CreateScope();
        using IDisposable tenant = scope.ServiceProvider.GetRequiredService<ITenantScope>().Bind(study.Tenant.Value);
        using IDisposable actor = scope.ServiceProvider.GetRequiredService<IAuditActorScope>()
            .Begin("svc:allocate-atomicity-test", "Allocate audit atomicity");
        return await actAsync(scope.ServiceProvider);
    }

    private static Task<RandomizationSchemeSummary> RegisterSchemeAsync(
        IServiceProvider services,
        StudyUnderTest study,
        CancellationToken ct) =>
        services.GetRequiredService<IAllocateRandomizationService>().RegisterSchemeAsync(
            study.Caller,
            new RandomizationSchemeRegistration(
                study.Tenant, study.Key, "SCHEME-ATOMIC", 4,
                [new TreatmentArmDefinition("ARM-1", "First arm", 1), new TreatmentArmDefinition("ARM-2", "Second arm", 1)],
                "Register scheme"),
            ct);

    private static Task<RandomizationReceipt> RandomizeAsync(
        IServiceProvider services,
        StudyUnderTest study,
        Guid schemeId,
        CancellationToken ct) =>
        services.GetRequiredService<IAllocateRandomizationService>().AssignParticipantAsync(
            study.Caller,
            new RandomizationAssignmentRequest(
                study.Tenant, study.Key, schemeId, study.Participant, "STRATUM-1", "KIT-ATOMIC", "Randomize participant"),
            ct);

    private static async Task<Guid> ArrangeAllocationAsync(IServiceProvider services, StudyUnderTest study, CancellationToken ct) =>
        (await RandomizeAsync(services, study, (await RegisterSchemeAsync(services, study, ct)).SchemeId, ct)).AllocationId;

    private static Task<EmergencyUnblindingReceipt> UnblindAsync(
        IServiceProvider services,
        StudyUnderTest study,
        Guid allocationId,
        CancellationToken ct) =>
        services.GetRequiredService<IAllocateUnblindingService>().ExecuteEmergencyUnblindingAsync(
            study.Caller,
            new EmergencyUnblindingRequest(
                study.Tenant, study.Key, allocationId, "Dr. Atomic PI", "Serious adverse event", "step-up-token", "Emergency unblinding"),
            ct);

    private static Task<SupplyKitCustodySummary> ReceiveKitAsync(IServiceProvider services, StudyUnderTest study, CancellationToken ct) =>
        services.GetRequiredService<IAllocateSupplyCustodyService>().ReceiveKitAsync(
            study.Caller,
            new SupplyKitReceiptRequest(
                study.Tenant, study.Key, ClinicalSiteId.New(), "KIT-ATOMIC", "LOT-1", Now.AddYears(1), "Receive kit"),
            ct);

    private static Task<SupplyKitCustodySummary> DispenseKitAsync(
        IServiceProvider services,
        StudyUnderTest study,
        Guid kitId,
        CancellationToken ct) =>
        services.GetRequiredService<IAllocateSupplyCustodyService>().DispenseKitAsync(
            study.Caller,
            new SupplyKitDispenseRequest(study.Tenant, study.Key, kitId, study.Participant, "Dispense kit"),
            ct);

    private async Task MigrateAsync(CancellationToken ct)
    {
        await using var db = new AllocateDbContext(
            new DbContextOptionsBuilder<AllocateDbContext>()
                .UseNpgsql(
                    database.AdminDatabaseConnectionString!,
                    npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", AllocateDbContext.AllocateSchemaName))
                .ConfigureWarnings(static warnings => warnings.Ignore(RelationalEventId.PendingModelChangesWarning))
                .Options);
        await db.Database.MigrateAsync(ct);

        // The runtime role must hold the blinding role, or the restrictive policies hide every Allocate row.
        string runtimeRole = new NpgsqlConnectionStringBuilder(database.ConnectionString!).Username!;
        await using var admin = new NpgsqlConnection(database.AdminDatabaseConnectionString!);
        await admin.OpenAsync(ct);
        await using var grant = new NpgsqlCommand(
            $"""
            GRANT "{AllocateBlindingIsolationSql.AllocateRoleName}" TO "{runtimeRole}";
            GRANT USAGE ON SCHEMA "kernel" TO "{runtimeRole}";
            """,
            admin);
        await grant.ExecuteNonQueryAsync(ct);
        await CoreGxPSchema.MigrateAsync(database.AdminDatabaseConnectionString!, runtimeRole, ct);
    }

    private static ServiceProvider BuildServiceProvider(string connectionString)
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:cadence"] = connectionString,
                ["RANDOMIZATION_ALLOCATION_KEY"] = TestSecurityContext.RandomizationKeyBase64,
            })
            .Build();
        var clock = new FakeGxPClock(Now);
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(clock);
        services.AddSingleton<IGxPClock>(clock);
        services.AddSingleton(configuration);
        services.AddCadenceCoreGxP();
        services.AddCoreGxPDurableSignatureTokens(configuration);
        services.AddCoreGxPDurableAudit(configuration);
        services.AddCadenceProductModule<AllocateModule>(configuration);
        services.Replace(ServiceDescriptor.Singleton<IGxPClinicalWriteLock, UnlockedClinicalScope>());
        services.Replace(ServiceDescriptor.Singleton<IAllocateUnblindingNotificationSink, UnreachableNotificationSink>());
        return services.BuildServiceProvider();
    }

    private sealed class StudyUnderTest
    {
        public StudyUnderTest() =>
            Caller = new GxPCallerContext(
                "pi-atomic",
                Tenant,
                new HashSet<string>(["principal_investigator"], StringComparer.OrdinalIgnoreCase),
                new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
                new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
                false,
                null);

        public ClinicalTenantId Tenant { get; } = ClinicalTenantId.New();

        public ClinicalStudyId Key { get; } = ClinicalStudyId.New();

        public ClinicalParticipantId Participant { get; } = ClinicalParticipantId.New();

        public GxPCallerContext Caller { get; }
    }

    private sealed class UnlockedClinicalScope : IGxPClinicalWriteLock
    {
        public Task<bool> IsWritableAsync(
            string studyCode,
            string? siteCode,
            string? subjectCode,
            CancellationToken cancellationToken) => Task.FromResult(true);
    }

    private sealed class UnreachableNotificationSink : IAllocateUnblindingNotificationSink
    {
        public Task DeliverAsync(OpaqueUnblindingNotificationMessage message, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Notification endpoint is unreachable.");
    }
}
