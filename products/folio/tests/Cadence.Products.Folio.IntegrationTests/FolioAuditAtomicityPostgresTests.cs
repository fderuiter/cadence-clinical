using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Time;
using Cadence.Database.Audit;
using Cadence.Database.Tenancy;
using Cadence.Kernel;
using Cadence.Kernel.Execution;
using Cadence.Products.Folio.Contracts;
using Cadence.Products.Folio.Persistence;
using Cadence.Testing;
using Cadence.TestSupport.Database;

using FluentAssertions;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Cadence.Products.Folio.IntegrationTests;

/// <summary>
/// Real-PostgreSQL proofs that eSource attestations and coding synonym changes commit or roll back together with the
/// Merkle audit entry that describes them (21 CFR 11.10(e)).
/// </summary>
[Trait("Category", "Integration")]
public sealed class FolioAuditAtomicityPostgresTests(FolioPostgresFixture fixture) : IClassFixture<FolioPostgresFixture>
{
    private const string StudyCode = "STUDY-ATOMIC-1";

    private static readonly byte[] SynonymFile = Encoding.UTF8.GetBytes(
        "verbatim_text,dictionary_type,dictionary_version,target_code,target_term,target_level\n" +
        "Severe headache,MEDDRA,27.0,10019211,Headache,PT\n");

    [Fact]
    public Task AttestESource() => VerifyAsync("ATTEST_ESOURCE", static (_, _, _) => Task.FromResult(Guid.Empty), AttestSourceAsync);

    [Fact]
    public Task SignESourceAttestation() => VerifyAsync(
        (arrange, ct) => ProductWriteAtomicity.VerifySignedWriteAsync(
            fixture.AdminDatabaseConnectionString!, arrange, ct),
        static (_, _, _) => Task.FromResult(Guid.Empty),
        AttestSourceAsync);

    [Fact]
    public Task ImportSynonyms() => VerifyAsync(
        "BULK_SYNONYM_IMPORT",
        static (_, _, _) => Task.FromResult(Guid.Empty),
        static async (services, caller, _, ct) =>
        {
            await ImportSynonymAsync(services, caller, ct);
            return null;
        });

    [Fact]
    public Task DeactivateSynonym() => VerifyAsync(
        "SYNONYM_RULE_DEACTIVATED",
        ImportSynonymAsync,
        static async (services, caller, ruleId, ct) =>
        {
            bool deactivated = await services.GetRequiredService<IFolioSynonymImportService>()
                .DeactivateRuleAsync(caller, ruleId, "Superseded by MedDRA 27.1", ct);
            deactivated.Should().BeTrue();
            return null;
        });

    private Task VerifyAsync(
        string auditAction,
        Func<IServiceProvider, GxPCallerContext, CancellationToken, Task<Guid>> arrangeAsync,
        Func<IServiceProvider, GxPCallerContext, Guid, CancellationToken, Task<string?>> writeAsync) =>
        VerifyAsync(
            (arrange, ct) => ProductWriteAtomicity.VerifyAsync(
                fixture.AdminDatabaseConnectionString!, FolioDbContext.FolioSchemaName, auditAction, arrange, ct),
            arrangeAsync,
            writeAsync);

    private async Task VerifyAsync(
        Func<Func<CancellationToken, Task<ArrangedProductWrite>>, CancellationToken, Task> verifyAsync,
        Func<IServiceProvider, GxPCallerContext, CancellationToken, Task<Guid>> arrangeAsync,
        Func<IServiceProvider, GxPCallerContext, Guid, CancellationToken, Task<string?>> writeAsync)
    {
        fixture.SkipIfUnavailable();
        await using ServiceProvider services = BuildServiceProvider(fixture.RlsConnectionString!);

        await verifyAsync(
            async cancellationToken =>
            {
                var caller = new GxPCallerContext(
                    "pi-atomic",
                    ClinicalTenantId.New(),
                    new HashSet<string>(["principal_investigator", "medical_coder"], StringComparer.OrdinalIgnoreCase),
                    new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
                    new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
                    false,
                    null);
                Guid arranged = await InTenantScopeAsync(
                    services, caller, scoped => arrangeAsync(scoped, caller, cancellationToken));
                return new ArrangedProductWrite(
                    caller.TenantId,
                    ct => InTenantScopeAsync(services, caller, scoped => writeAsync(scoped, caller, arranged, ct)));
            },
            TestContext.Current.CancellationToken);
    }

    private static async Task<string?> AttestSourceAsync(
        IServiceProvider services,
        GxPCallerContext caller,
        Guid arranged,
        CancellationToken ct)
    {
        FolioESourceSummary attested = await services.GetRequiredService<IFolioESourceService>().AttestSourceAsync(
            caller,
            new FolioESourceAttestationRequest(
                caller.TenantId,
                AtomicityStudyId,
                Guid.CreateVersion7(),
                "EHR-FHIR-R4",
                "OBS-ATOMIC-001",
                "{\"code\":\"8480-6\",\"value\":124}",
                "Dr. Jane PI",
                "Attest eSource blood pressure"),
            ct);
        return attested.AuditBlockHash;
    }

    private static async Task<Guid> ImportSynonymAsync(IServiceProvider services, GxPCallerContext caller, CancellationToken ct)
    {
        BulkImportExecutionResponse imported = await services.GetRequiredService<IFolioSynonymImportService>()
            .ImportSynonymRulesAsync(caller, SynonymFile, "synonyms.csv", "STUDY", StudyCode, "Initial synonym batch", ct);
        return imported.ImportedRules.Should().ContainSingle().Which.Id;
    }

    private static async Task<T> InTenantScopeAsync<T>(
        IServiceProvider services,
        GxPCallerContext caller,
        Func<IServiceProvider, Task<T>> actAsync)
    {
        using IServiceScope scope = services.CreateScope();
        using IDisposable tenant = scope.ServiceProvider.GetRequiredService<ITenantScope>().Bind(caller.TenantId.Value);
        using IDisposable actor = scope.ServiceProvider.GetRequiredService<IAuditActorScope>()
            .Begin("svc:folio-atomicity-test", "Folio audit atomicity");
        return await actAsync(scope.ServiceProvider);
    }

    private static ServiceProvider BuildServiceProvider(string connectionString)
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:cadence"] = connectionString })
            .Build();
        var services = new ServiceCollection();
        services.AddSingleton<IGxPClock>(new FakeGxPClock(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero)));
        services.AddSingleton(configuration);
        services.AddSingleton<IGxPClinicalWriteLock, UnlockedClinicalScope>();
        services.AddSingleton<IClinicalFormScopeResolver, AtomicityFormScopeResolver>();
        services.AddCadenceCoreGxP();
        services.AddCoreGxPDurableSignatureTokens(configuration);
        services.AddCoreGxPDurableAudit(configuration);
        services.AddCadenceProductModule<FolioModule>(configuration);
        return services.BuildServiceProvider();
    }

    private static readonly ClinicalStudyId AtomicityStudyId = ClinicalStudyId.New();

    /// <summary>These tests host no kernel to read a database lock from, so the study is always writable.</summary>
    private sealed class UnlockedClinicalScope : IGxPClinicalWriteLock
    {
        public Task<bool> IsWritableAsync(
            string studyCode,
            string? siteCode,
            string? subjectCode,
            CancellationToken cancellationToken) => Task.FromResult(true);
    }

    private sealed class AtomicityFormScopeResolver : IClinicalFormScopeResolver
    {
        public Task<ClinicalFormScope?> ResolveAsync(
            TenantId tenantId,
            Guid formId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<ClinicalFormScope?>(
                new ClinicalFormScope(formId, tenantId.Value, AtomicityStudyId.Value, Guid.CreateVersion7(), "SITE-ATOMIC", "SUBJ-ATOMIC"));
    }
}
