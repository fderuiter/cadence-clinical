using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Database.Audit;
using Cadence.Database.Tenancy;
using Cadence.Products.Atlas.Contracts;
using Cadence.Products.Atlas.Persistence;
using Cadence.Testing;
using Cadence.TestSupport.Database;

using FluentAssertions;

using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Cadence.Products.Atlas.IntegrationTests;

/// <summary>
/// Real-PostgreSQL proofs that every Atlas write commits or rolls back together with the Merkle audit entry that
/// describes it (21 CFR 11.10(e)).
/// </summary>
[Trait("Category", "Integration")]
public sealed class AtlasAuditAtomicityPostgresTests(AtlasPostgresFixture fixture) : IClassFixture<AtlasPostgresFixture>
{
    private const string StudyCode = "STUDY-ATOMIC-1";
    private const string SiteCode = "SITE-ATOMIC-1";
    private const string Capability = "folio.ecrf.enter";

    private static readonly DateTimeOffset VisitDate = new(2026, 12, 15, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public Task FileDocument() => VerifyAsync(
        "FILE_ESSENTIAL_DOCUMENT",
        static (_, _) => Task.CompletedTask,
        static async (services, site, ct) => (await FileDocumentAsync(services, site, ct)).AuditBlockHash);

    [Fact]
    public Task GrantDelegation() => VerifyAsync(
        "GRANT_DOA",
        static (_, _) => Task.CompletedTask,
        static async (services, site, ct) => (await GrantAsync(services, site, ct)).AuditBlockHash);

    [Fact]
    public Task RevokeDelegation() => VerifyAsync(
        "REVOKE_DOA",
        static (services, site) => GrantAsync(services, site, TestContext.Current.CancellationToken),
        static async (services, site, ct) => (await RevokeAsync(services, site, ct)).AuditBlockHash);

    [Fact]
    public Task SignDelegationGrant() => VerifySignedAsync(
        static (_, _) => Task.CompletedTask,
        static (services, site, ct) => GrantAsync(services, site, ct),
        expectedSignatures: 1);

    [Fact]
    public Task SignDelegationRevocation() => VerifySignedAsync(
        static (services, site) => GrantAsync(services, site, TestContext.Current.CancellationToken),
        static (services, site, ct) => RevokeAsync(services, site, ct),
        expectedSignatures: 2);

    [Fact]
    public Task ScheduleMonitoringVisit() => VerifyAsync(
        "SCHEDULE_MONITORING_VISIT",
        static (_, _) => Task.CompletedTask,
        static async (services, site, ct) => (await ScheduleVisitAsync(services, site, ct)).AuditBlockHash);

    [Fact]
    public Task FileMonitoringReport() => VerifyAsync(
        "FILE_MONITORING_REPORT",
        static async (services, site) =>
            site.VisitId = (await ScheduleVisitAsync(services, site, TestContext.Current.CancellationToken)).VisitId,
        static async (services, site, ct) =>
        {
            MonitoringVisitSummary reported = await services.GetRequiredService<IAtlasMonitoringService>()
                .FileVisitReportAsync(site.Caller, site.Tenant, site.VisitId, ["Source verified"], "File visit report", ct);
            return reported.AuditBlockHash;
        });

    [Fact]
    public Task EvaluateGreenlight() => VerifyAsync(
        "EVALUATE_GREENLIGHT",
        static (_, _) => Task.CompletedTask,
        static async (services, site, ct) =>
        {
            await EvaluateGreenlightAsync(services, site, ct);
            return null;
        });

    [Fact]
    public Task CertifyGreenlight() => VerifyAsync(
        "CERTIFY_GREENLIGHT",
        static (services, site) => PrepareReadySiteAsync(services, site, TestContext.Current.CancellationToken),
        static async (services, site, ct) =>
        {
            await CertifyGreenlightAsync(services, site, ct);
            return null;
        });

    [Fact]
    public Task RecordEtmfCompleteness() => VerifyAsync(
        "ETMF_COMPLIANCE_UPDATE",
        static (_, _) => Task.CompletedTask,
        static async (services, site, ct) =>
        {
            await RecordEtmfCompleteAsync(services, site, ct);
            return null;
        });

    [Fact]
    public Task RecordEtmfCompletenessBatch() => VerifyAsync(
        "ETMF_COMPLIANCE_UPDATE",
        static (_, _) => Task.CompletedTask,
        static async (services, site, ct) =>
        {
            var result = await services.GetRequiredService<IAtlasSiteComplianceService>().ApplyEtmfWebhookBatchAsync(
                site.Caller,
                new EtmfCompletenessBatchWebhookPayload(
                    new AtlasStudyCode(StudyCode),
                    "SITE_ACTIVATION",
                    [
                        new EtmfSiteCompletenessItem(new AtlasSiteCode("SITE-BATCH-1"), true, []),
                        new EtmfSiteCompletenessItem(new AtlasSiteCode("SITE-BATCH-2"), false, ["05.02.02"]),
                    ]),
                "Batch completeness update",
                ct);
            result.IsSuccess.Should().BeTrue();
            return null;
        },
        expectedAuditEntries: 2);

    [Fact]
    public Task BlockedSiteActivation() => VerifyAsync(
        "BLOCKED_ACTIVATION",
        static (_, _) => Task.CompletedTask,
        static async (services, site, ct) =>
        {
            var result = await services.GetRequiredService<IAtlasSiteComplianceService>().ActivateSiteAsync(
                site.Caller, SiteCode, new SiteActivationRequest(StudyCode), "Activate site", ct);
            result.IsFailure.Should().BeTrue();
            return null;
        });

    [Fact]
    public Task ActivateSite() => VerifyAsync(
        "SITE_ACTIVATION",
        static async (services, site) =>
        {
            CancellationToken ct = TestContext.Current.CancellationToken;
            await PrepareReadySiteAsync(services, site, ct);
            await CertifyGreenlightAsync(services, site, ct);
            await RecordEtmfCompleteAsync(services, site, ct);
        },
        static async (services, site, ct) =>
        {
            var result = await services.GetRequiredService<IAtlasSiteComplianceService>().ActivateSiteAsync(
                site.Caller, SiteCode, new SiteActivationRequest(StudyCode), "Activate site", ct);
            result.IsSuccess.Should().BeTrue(result.Error?.Description);
            return null;
        });

    private Task VerifySignedAsync(
        Func<IServiceProvider, SiteUnderTest, Task> arrangeAsync,
        Func<IServiceProvider, SiteUnderTest, CancellationToken, Task<DoaPropagationReceipt>> writeAsync,
        int expectedSignatures) =>
        VerifyAsync(
            (arrange, ct) => ProductWriteAtomicity.VerifySignedWriteAsync(
                fixture.AdminDatabaseConnectionString!, arrange, ct),
            arrangeAsync,
            async (services, site, ct) => (await writeAsync(services, site, ct)).AuditBlockHash,
            expectedSignatures);

    private Task VerifyAsync(
        string auditAction,
        Func<IServiceProvider, SiteUnderTest, Task> arrangeAsync,
        Func<IServiceProvider, SiteUnderTest, CancellationToken, Task<string?>> writeAsync,
        int expectedAuditEntries = 1) =>
        VerifyAsync(
            (arrange, ct) => ProductWriteAtomicity.VerifyAsync(
                fixture.AdminDatabaseConnectionString!, AtlasDbContext.AtlasSchemaName, auditAction, arrange, ct),
            arrangeAsync,
            writeAsync,
            expectedAuditEntries);

    private async Task VerifyAsync(
        Func<Func<CancellationToken, Task<ArrangedProductWrite>>, CancellationToken, Task> verifyAsync,
        Func<IServiceProvider, SiteUnderTest, Task> arrangeAsync,
        Func<IServiceProvider, SiteUnderTest, CancellationToken, Task<string?>> writeAsync,
        int expectedAuditEntries)
    {
        fixture.SkipIfUnavailable();
        await using ServiceProvider services = AtlasPostgresFixture.BuildServiceProvider(fixture.RlsConnectionString!);

        await verifyAsync(
            async _ =>
            {
                var site = new SiteUnderTest();
                services.GetRequiredService<IGxPAuthorityStore>().Grant(site.Tenant, site.Caller.ActorId, Capability, SiteCode);
                await InTenantScopeAsync(services, site, async scoped =>
                {
                    await arrangeAsync(scoped, site);
                    return true;
                });
                return new ArrangedProductWrite(
                    site.Tenant,
                    ct => InTenantScopeAsync(services, site, scoped => writeAsync(scoped, site, ct)),
                    expectedAuditEntries);
            },
            TestContext.Current.CancellationToken);
    }

    private static async Task<T> InTenantScopeAsync<T>(
        IServiceProvider services,
        SiteUnderTest site,
        Func<IServiceProvider, Task<T>> actAsync)
    {
        using IServiceScope scope = services.CreateScope();
        using IDisposable tenant = scope.ServiceProvider.GetRequiredService<ITenantScope>().Bind(site.Tenant.Value);
        using IDisposable actor = scope.ServiceProvider.GetRequiredService<IAuditActorScope>()
            .Begin("svc:atlas-atomicity-test", "Atlas audit atomicity");
        return await actAsync(scope.ServiceProvider);
    }

    private static Task<EssentialDocumentDescriptor> FileDocumentAsync(IServiceProvider services, SiteUnderTest site, CancellationToken ct) =>
        services.GetRequiredService<IAtlasDocumentService>().FileDocumentAsync(
            site.Caller,
            new EssentialDocumentFilingRequest(
                site.Tenant, site.Study, site.Site, "05.02.01", "Form FDA 1572", "fda-1572.pdf", "application/pdf",
                Encoding.UTF8.GetBytes("%PDF-1.7 atomicity"), "File FDA 1572"),
            ct);

    private static Task<DoaPropagationReceipt> GrantAsync(IServiceProvider services, SiteUnderTest site, CancellationToken ct) =>
        services.GetRequiredService<IAtlasDelegationService>().GrantDelegationAsync(
            site.Caller,
            new DoaAssignmentRequest(
                site.Tenant, site.Study, site.Site, "crc-atomic", Capability, SiteCode,
                "Dr. Atomic PI", "DELEGATE_SITE_DUTY", "Delegate data entry"),
            ct);

    private static Task<DoaPropagationReceipt> RevokeAsync(IServiceProvider services, SiteUnderTest site, CancellationToken ct) =>
        services.GetRequiredService<IAtlasDelegationService>().RevokeDelegationAsync(
            site.Caller,
            new DoaRevocationRequest(
                site.Tenant, site.Study, site.Site, "crc-atomic", Capability, SiteCode,
                "Dr. Atomic PI", "REVOKE_SITE_DUTY", "Site staff change"),
            ct);

    private static Task<MonitoringVisitSummary> ScheduleVisitAsync(IServiceProvider services, SiteUnderTest site, CancellationToken ct) =>
        services.GetRequiredService<IAtlasMonitoringService>().ScheduleVisitAsync(
            site.Caller,
            new MonitoringVisitRequest(site.Tenant, site.Study, site.Site, "IMV", "cra-atomic", VisitDate, null, "Schedule visit"),
            ct);

    private static Task<SiteGreenlightStatus> EvaluateGreenlightAsync(IServiceProvider services, SiteUnderTest site, CancellationToken ct) =>
        services.GetRequiredService<IAtlasSiteStartupService>()
            .EvaluateGreenlightAsync(site.Caller, GreenlightRequest(site), ct);

    private static async Task PrepareReadySiteAsync(IServiceProvider services, SiteUnderTest site, CancellationToken ct)
    {
        IAtlasDocumentService documents = services.GetRequiredService<IAtlasDocumentService>();
        (string Code, string Title, string File)[] requiredDocs =
        [
            ("05.02.01", "Form FDA 1572", "fda-1572.pdf"),
            ("05.02.02", "Financial Disclosure", "fin-disclosure.pdf"),
            ("05.02.03", "Principal Investigator CV", "pi-cv.pdf"),
            ("05.02.04", "Medical License", "medical-license.pdf"),
        ];

        for (int i = 0; i < requiredDocs.Length; i++)
        {
            (string code, string title, string file) = requiredDocs[i];
            EssentialDocumentDescriptor draft = await documents.FileDocumentAsync(
                site.Caller,
                new EssentialDocumentFilingRequest(
                    site.Tenant, site.Study, site.Site, code, title, file, "application/pdf",
                    Encoding.UTF8.GetBytes($"%PDF-1.7 atomicity {code}"), $"File {title}"),
                ct);
            await documents.SignOffDocumentAsync(
                site.Caller with { ActorId = "qc-atomic-approver" },
                site.Tenant,
                draft.DocumentId,
                "APPROVE_ESSENTIAL_DOCUMENT",
                $"Approve {title}",
                "Dr. Atomic QC Approver",
                $"sig-doc-atomic-{i + 1}",
                expectedVersionIndex: 1,
                ct);
        }

        await GrantAsync(services, site, ct);
        site.ReadinessRevision = (await EvaluateGreenlightAsync(services, site, ct)).ReadinessRevision;
    }

    private static async Task CertifyGreenlightAsync(IServiceProvider services, SiteUnderTest site, CancellationToken ct)
    {
        SiteGreenlightStatus certified = await services.GetRequiredService<IAtlasSiteStartupService>().CertifyGreenlightAsync(
            site.Caller,
            GreenlightRequest(site) with { ExpectedReadinessRevision = site.ReadinessRevision },
            verifiedSignerDisplayName: "Dr. Atomic PI",
            signatureReceiptId: "sig-greenlight-atomic",
            ct);
        certified.IsGreenlit.Should().BeTrue();
    }

    private static async Task RecordEtmfCompleteAsync(IServiceProvider services, SiteUnderTest site, CancellationToken ct)
    {
        var result = await services.GetRequiredService<IAtlasSiteComplianceService>().ApplyEtmfWebhookAsync(
            site.Caller,
            new EtmfCompletenessWebhookPayload(StudyCode, SiteCode, "SITE_ACTIVATION", true, []),
            "Completeness update",
            ct);
        result.IsSuccess.Should().BeTrue();
    }

    private static SiteGreenlightRequest GreenlightRequest(SiteUnderTest site) =>
        new(
            site.Tenant,
            site.Study,
            site.Site,
            "US",
            RegulatoryApproved: true,
            ContractExecuted: true,
            EssentialDocumentsFiled: true,
            StaffDelegated: true,
            TrainingComplete: true,
            SupplyReady: true,
            ReasonForChange: "Site readiness review",
            StudyCode: StudyCode,
            SiteCode: SiteCode);

    private sealed class SiteUnderTest
    {
        public SiteUnderTest()
        {
            Caller = new GxPCallerContext(
                "pi-atomic",
                Tenant,
                new HashSet<string>(["principal_investigator", "cra", "ctm"], StringComparer.OrdinalIgnoreCase),
                new HashSet<string>([SiteCode], StringComparer.OrdinalIgnoreCase),
                new HashSet<string>([StudyCode], StringComparer.OrdinalIgnoreCase),
                false,
                null);
        }

        public ClinicalTenantId Tenant { get; } = ClinicalTenantId.New();

        public ClinicalStudyId Study { get; } = ClinicalStudyId.New();

        public ClinicalSiteId Site { get; } = ClinicalSiteId.New();

        public GxPCallerContext Caller { get; }

        public Guid VisitId { get; set; }

        public string? ReadinessRevision { get; set; }
    }
}
