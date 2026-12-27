using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Persistence;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Time;
using Cadence.Database.Audit;
using Cadence.Database.Tenancy;
using Cadence.Products.Assure.Contracts;
using Cadence.Products.Assure.Disposition;
using Cadence.Products.Assure.Kri;
using Cadence.Products.Assure.Persistence;
using Cadence.Products.Assure.Quality;
using Cadence.Testing;
using Cadence.TestSupport.Database;

using FluentAssertions;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Xunit;

namespace Cadence.Products.Assure.IntegrationTests;

/// <summary>
/// Real-PostgreSQL proofs that every Assure write commits or rolls back together with the Merkle audit entry that
/// describes it (21 CFR 11.10(e)) and, where it is signed, with the e-signature receipt and its audit entry.
/// </summary>
[Trait("Category", "Integration")]
public sealed class AssureAuditAtomicityPostgresTests(AssurePostgresFixture fixture) : IClassFixture<AssurePostgresFixture>
{
    [Fact]
    public Task RegisterCtqFactor() => VerifyAsync(
        "CREATE",
        static (_, _, _) => Task.FromResult(Guid.Empty),
        static async (services, study, _, ct) => (await RegisterFactorAsync(services, study, ct)).AuditBlockHash);

    [Fact]
    public Task OpenCapa() => VerifyAsync(
        "OPEN_CAPA",
        static async (services, study, ct) => (await RegisterFactorAsync(services, study, ct)).FactorId,
        static async (services, study, factorId, ct) => (await OpenCapaAsync(services, study, factorId, ct)).AuditBlockHash);

    [Fact]
    public Task CloseCapa() => VerifyAsync(
        "CLOSE_CAPA",
        static async (services, study, ct) =>
            (await OpenCapaAsync(services, study, (await RegisterFactorAsync(services, study, ct)).FactorId, ct)).CapaId,
        static async (services, study, capaId, ct) =>
            (await services.GetRequiredService<IAssureCtqCapaService>()
                .CloseCapaAsync(study.Caller, study.Tenant, study.Key, capaId, "Corrected and verified", ct)).AuditBlockHash);

    [Fact]
    public Task EvaluateLockReadiness() => VerifyAsync(
        "EVALUATE_LOCK_READINESS",
        static (_, _, _) => Task.FromResult(Guid.Empty),
        static async (services, study, _, ct) =>
            (await services.GetRequiredService<IAssureLockGovernanceService>().EvaluateLockReadinessAsync(
                study.Caller, new LockReadinessRequest(study.Tenant, study.Key, "Readiness review"), ct)).AuditBlockHash);

    [Fact]
    public Task AssembleInspectionBinder() => VerifyAsync(
        "ASSEMBLE_INSPECTION_BINDER", ArrangeBinderAsync, AssembleBinderAsync);

    [Fact]
    public Task SignInspectionBinder() => VerifySignedAsync(ArrangeBinderAsync, AssembleBinderAsync);

    [Fact]
    public Task CreateKriPolicy() => VerifyAsync(
        "CREATE_KRI_POLICY",
        static (_, _, _) => Task.FromResult(Guid.Empty),
        static async (services, study, _, ct) => (await CreatePolicyAsync(services, study, ct)).AuditBlockHash);

    [Fact]
    public Task CreateKriMeasureMapping() => VerifyAsync(
        "CREATE_KRI_MAPPING",
        static async (services, study, ct) => (await CreatePolicyAsync(services, study, ct)).PolicyId,
        static async (services, study, policyId, ct) =>
            (await services.GetRequiredService<IAssureKriMonitoringService>().CreateMeasureMappingAsync(
                study.Caller,
                new KriMeasureMappingRequest(
                    study.Tenant, study.Key, policyId, "MAP-ATOMIC", "AE", "participant_key", "site_code",
                    "count(ae)", "days_on_study", "{}", "Map adverse events"),
                ct)).AuditBlockHash);

    [Fact]
    public Task EvaluateKriSignals() => VerifyAsync(
        "EVALUATE_KRI_SIGNALS",
        static async (services, study, ct) => (await CreatePolicyAsync(services, study, ct)).PolicyId,
        static async (services, study, policyId, ct) => (await EvaluateSignalsAsync(services, study, policyId, ct)).AuditBlockHash);

    [Fact]
    public Task RecordKriSignalReview() => VerifyAsync(
        "REVIEW_KRI_SIGNAL",
        static async (services, study, ct) =>
            (await EvaluateSignalsAsync(services, study, (await CreatePolicyAsync(services, study, ct)).PolicyId, ct)).EvaluationId,
        static async (services, study, evaluationId, ct) =>
            (await services.GetRequiredService<IAssureKriMonitoringService>().RecordSignalReviewAsync(
                study.Caller,
                new KriSignalReviewRequest(
                    study.Tenant, study.Key, evaluationId, "SITE-A", "Acknowledged", "Within tolerance", null, "Review signal"),
                ct)).AuditBlockHash);

    [Fact]
    public Task RecordReleaseDisposition() => VerifyAsync(
        "RECORD_RELEASE_DISPOSITION",
        static (_, _, _) => Task.FromResult(Guid.Empty),
        static async (services, study, _, ct) => (await RecordDispositionAsync(services, study, ct)).AuditBlockHash);

    [Fact]
    public Task SignReleaseDisposition() => VerifySignedAsync(
        static (_, _, _) => Task.FromResult(Guid.Empty),
        static async (services, study, _, ct) =>
        {
            (await RecordDispositionAsync(services, study, ct)).ReleaseApproved.Should().BeTrue("only an approval is signed");
            return null;
        });

    [Fact]
    public Task DuplicateFactorCodeLeavesNoAuditEntry() => VerifyRefusalLeavesNoEntryAsync(
        static (services, study, ct) => RegisterFactorAsync(services, study, ct));

    [Fact]
    public Task DuplicatePolicyCodeLeavesNoAuditEntry() => VerifyRefusalLeavesNoEntryAsync(
        static (services, study, ct) => CreatePolicyAsync(services, study, ct));

    private Task VerifySignedAsync(
        Func<IServiceProvider, StudyUnderTest, CancellationToken, Task<Guid>> arrangeAsync,
        Func<IServiceProvider, StudyUnderTest, Guid, CancellationToken, Task<string?>> writeAsync) =>
        VerifyAsync(
            (arrange, ct) => ProductWriteAtomicity.VerifySignedWriteAsync(
                fixture.AdminDatabaseConnectionString!, arrange, ct),
            arrangeAsync,
            writeAsync);

    private Task VerifyAsync(
        string auditAction,
        Func<IServiceProvider, StudyUnderTest, CancellationToken, Task<Guid>> arrangeAsync,
        Func<IServiceProvider, StudyUnderTest, Guid, CancellationToken, Task<string?>> writeAsync) =>
        VerifyAsync(
            (arrange, ct) => ProductWriteAtomicity.VerifyAsync(
                fixture.AdminDatabaseConnectionString!, AssureDbContext.AssureSchemaName, auditAction, arrange, ct),
            arrangeAsync,
            writeAsync);

    private async Task VerifyAsync(
        Func<Func<CancellationToken, Task<ArrangedProductWrite>>, CancellationToken, Task> verifyAsync,
        Func<IServiceProvider, StudyUnderTest, CancellationToken, Task<Guid>> arrangeAsync,
        Func<IServiceProvider, StudyUnderTest, Guid, CancellationToken, Task<string?>> writeAsync)
    {
        fixture.SkipIfUnavailable();
        await using ServiceProvider services = BuildServiceProvider(fixture.RlsConnectionString!);

        await verifyAsync(
            async cancellationToken =>
            {
                var study = new StudyUnderTest();
                Guid arranged = await InTenantScopeAsync(services, study, scoped => arrangeAsync(scoped, study, cancellationToken));
                return new ArrangedProductWrite(
                    study.Tenant,
                    ct => InTenantScopeAsync(services, study, scoped => writeAsync(scoped, study, arranged, ct)));
            },
            TestContext.Current.CancellationToken);
    }

    private async Task VerifyRefusalLeavesNoEntryAsync<T>(
        Func<IServiceProvider, StudyUnderTest, CancellationToken, Task<T>> registerAsync)
    {
        fixture.SkipIfUnavailable();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider services = BuildServiceProvider(fixture.RlsConnectionString!);
        var study = new StudyUnderTest();
        await InTenantScopeAsync(services, study, scoped => registerAsync(scoped, study, ct));
        int entriesBefore = await CountAuditEntriesAsync(services, study, ct);

        Func<Task> duplicate = () => InTenantScopeAsync(services, study, scoped => registerAsync(scoped, study, ct));

        await duplicate.Should().ThrowAsync<InvalidOperationException>().WithMessage("*already exists*");
        (await CountAuditEntriesAsync(services, study, ct)).Should().Be(entriesBefore);
    }

    private static Task<int> CountAuditEntriesAsync(IServiceProvider services, StudyUnderTest study, CancellationToken ct) =>
        InTenantScopeAsync(
            services, study, scoped => scoped.GetRequiredService<AssureDbContext>().AuditLogEntries.AsNoTracking().CountAsync(ct));

    private static async Task<T> InTenantScopeAsync<T>(
        IServiceProvider services,
        StudyUnderTest study,
        Func<IServiceProvider, Task<T>> actAsync)
    {
        using IServiceScope scope = services.CreateScope();
        using IDisposable tenant = scope.ServiceProvider.GetRequiredService<ITenantScope>().Bind(study.Tenant.Value);
        using IDisposable actor = scope.ServiceProvider.GetRequiredService<IAuditActorScope>()
            .Begin("svc:assure-atomicity-test", "Assure audit atomicity");
        return await actAsync(scope.ServiceProvider);
    }

    private static Task<CtqFactorSummary> RegisterFactorAsync(IServiceProvider services, StudyUnderTest study, CancellationToken ct) =>
        services.GetRequiredService<IAssureCtqCapaService>().RegisterCtqFactorAsync(
            study.Caller,
            new CtqFactorRegistration(study.Tenant, study.Key, "CTQ-ATOMIC", "Primary endpoint", "High", "2%", "Register factor"),
            ct);

    private static Task<AssureCapaSummary> OpenCapaAsync(
        IServiceProvider services,
        StudyUnderTest study,
        Guid factorId,
        CancellationToken ct) =>
        services.GetRequiredService<IAssureCtqCapaService>().OpenCapaAsync(
            study.Caller,
            new AssureCapaRequest(study.Tenant, study.Key, factorId, "CAPA-ATOMIC", "Major", "Missing endpoint data", "Open CAPA"),
            ct);

    private static async Task<Guid> ArrangeBinderAsync(IServiceProvider services, StudyUnderTest study, CancellationToken ct) =>
        (await RegisterFactorAsync(services, study, ct)).FactorId;

    private static async Task<string?> AssembleBinderAsync(
        IServiceProvider services,
        StudyUnderTest study,
        Guid factorId,
        CancellationToken ct)
    {
        await services.GetRequiredService<IAssureInspectionBinderService>().AssemblePersistedBinderAsync(
            study.Caller, study.Tenant, study.Key, "STUDY-ATOMIC-1", "Dr. Atomic QA", "Assemble binder", null, ct);
        return null;
    }

    private static Task<ReleaseDispositionSummary> RecordDispositionAsync(
        IServiceProvider services,
        StudyUnderTest study,
        CancellationToken ct) =>
        services.GetRequiredService<IAssureReleaseDispositionService>().RecordDispositionAsync(
            study.Caller,
            new ReleaseDispositionRequest(
                study.Tenant, study.Key, "rev-1", "Low", "Controls verified", "Residual risk accepted",
                RequiredActivitiesSatisfied: true, null, null, "Record disposition"),
            "Dr. Atomic QA",
            ct);

    private static Task<KriPolicySummary> CreatePolicyAsync(IServiceProvider services, StudyUnderTest study, CancellationToken ct) =>
        services.GetRequiredService<IAssureKriMonitoringService>().CreatePolicyAsync(
            study.Caller,
            new KriPolicyRequest(
                study.Tenant, study.Key, "KRI-ATOMIC", "Adverse event rate", "EventCount", "ParticipantDays", "Site",
                "Standardized", 1.5m, 2.5m, 1m, 1m, "Create policy"),
            ct);

    private static Task<KriSignalEvaluationSummary> EvaluateSignalsAsync(
        IServiceProvider services,
        StudyUnderTest study,
        Guid policyId,
        CancellationToken ct) =>
        services.GetRequiredService<IAssureKriMonitoringService>().EvaluateSignalsAsync(
            study.Caller,
            new KriSignalEvaluationRequest(
                study.Tenant, study.Key, policyId, "2026-12",
                [
                    new KriObservationInput("P-001", "SITE-A", true, 1m, 30m),
                    new KriObservationInput("P-002", "SITE-B", true, 2m, 30m),
                ],
                "Evaluate signals"),
            ct);

    private static ServiceProvider BuildServiceProvider(string connectionString)
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:cadence"] = connectionString })
            .Build();
        var kernelLock = new AssurePostgresFixture.TestKernelLockState();
        var services = new ServiceCollection();
        services.AddSingleton<IGxPClock>(new FakeGxPClock(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero)));
        services.AddSingleton(configuration);
        services.AddCadenceCoreGxP();
        services.AddCoreGxPDurableSignatureTokens(configuration);
        services.AddCoreGxPDurableAudit(configuration);
        services.AddCadenceProductModule<AssureModule>(configuration);
        services.Replace(ServiceDescriptor.Singleton<IGxPKernelLockClient>(kernelLock));
        services.Replace(ServiceDescriptor.Singleton<IGxPClinicalWriteLock>(kernelLock));
        return services.BuildServiceProvider();
    }

    private sealed class StudyUnderTest
    {
        public StudyUnderTest() =>
            Caller = new GxPCallerContext(
                "qa-atomic",
                Tenant,
                new HashSet<string>(["quality_assurance"], StringComparer.OrdinalIgnoreCase),
                new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
                new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
                false,
                null);

        public ClinicalTenantId Tenant { get; } = ClinicalTenantId.New();

        public ClinicalStudyId Key { get; } = ClinicalStudyId.New();

        public GxPCallerContext Caller { get; }
    }
}
