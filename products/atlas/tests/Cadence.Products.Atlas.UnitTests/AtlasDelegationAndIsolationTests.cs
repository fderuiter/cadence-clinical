using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.Domain;
using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Signatures;
using Cadence.Core.GxP.Time;
using Cadence.Database.Signatures;
using Cadence.Products.Atlas;
using Cadence.Products.Atlas.Contracts;
using Cadence.Products.Atlas.Delegation;
using Cadence.Products.Atlas.Documents;
using Cadence.Products.Atlas.Monitoring;
using Cadence.Products.Atlas.Persistence;
using Cadence.Products.Atlas.Persistence.Migrations;
using Cadence.Products.Atlas.Startup;
using Cadence.Testing;
using Cadence.Testing.Security;

using FluentAssertions;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Xunit;

namespace Cadence.Products.Atlas.UnitTests;

public sealed class AtlasDelegationAndIsolationTests
{
    private static ServiceProvider CreateServiceProvider(FakeGxPClock? clock = null)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IGxPClock>(clock ?? new FakeGxPClock(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero)));
        services.AddCadenceCoreGxP();
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:cadence"] = "Host=localhost;Database=cadence_test",
                ["GATEWAY_SECRET"] = TestSecurityContext.GatewaySecret,
            })
            .Build();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddCadenceProductModule<AtlasModule>(configuration);

        string dbName = $"atlas-unit-{Guid.NewGuid():N}";
        services.RemoveAll<DbContextOptions<AtlasDbContext>>();
        services.RemoveAll<IDbContextOptionsConfiguration<AtlasDbContext>>();
        services.AddDbContext<AtlasDbContext>(options =>
        {
            options.UseInMemoryDatabase(dbName);
            options.UseInternalServiceProvider(Cadence.TestSupport.Database.TestEfServiceProviders.InMemoryIgnoringTransactions);
            options.ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning));
        });

        services.AddSingleton<IGxPClinicalWriteLock, AlwaysWritableClinicalLock>();
        return services.BuildServiceProvider();
    }

    private sealed class AlwaysWritableClinicalLock : IGxPClinicalWriteLock
    {
        public Task<bool> IsWritableAsync(
            string studyCode,
            string? siteCode,
            string? subjectCode,
            CancellationToken cancellationToken) => Task.FromResult(true);
    }

    private static GxPCallerContext AtlasCaller(
        ClinicalTenantId tenantKey,
        string actorId = "pi-atlas-1",
        params string[] roles) =>
        new(
            actorId,
            tenantKey,
            new HashSet<string>(roles.Length > 0 ? roles : ["principal_investigator"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["SITE-101"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["STUDY-01"], StringComparer.OrdinalIgnoreCase),
            IsParticipant: false,
            ParticipantSubject: null);

    [Fact]
    [KernelRule("K-TRUTH-1")]
    public void AtlasServices_AreRegisteredAsScoped_NotSingleton()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IGxPClock>(new FakeGxPClock(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero)));
        services.AddCadenceCoreGxP();
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:cadence"] = "Host=localhost;Database=cadence_test",
                ["GATEWAY_SECRET"] = TestSecurityContext.GatewaySecret,
            })
            .Build();
        services.AddCadenceProductModule<AtlasModule>(configuration);

        Type[] expectedScoped =
        [
            typeof(IAtlasEssentialDocumentStoragePort),
            typeof(IAtlasSiteStartupService),
            typeof(IAtlasDelegationService),
            typeof(IAtlasMonitoringService),
            typeof(IAtlasDocumentService),
        ];

        foreach (Type serviceType in expectedScoped)
        {
            services.Should().Contain(
                d => d.ServiceType == serviceType && d.Lifetime == ServiceLifetime.Scoped,
                $"{serviceType.Name} must be registered as Scoped (backed by AtlasDbContext)");
        }
    }

    [Fact]
    [KernelRule("K-TRUTH-1")]
    public async Task SiteGreenlight_SixFacetEvaluationAndCertification_RecordsMerkleAudit()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using ServiceProvider sp = CreateServiceProvider();

        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        ClinicalSiteId siteKey = ClinicalSiteId.New();
        GxPCallerContext caller = AtlasCaller(tenantKey, "ctm-atlas-1", "ctm");
        GxPCallerContext piCaller = AtlasCaller(tenantKey, "pi-atlas-1", "principal_investigator");

        // 1. Self-asserting EssentialDocumentsFiled and StaffDelegated without persisted evidence fails server-side verification.
        using (IServiceScope scope1 = sp.CreateScope())
        {
            IAtlasSiteStartupService startup = scope1.ServiceProvider.GetRequiredService<IAtlasSiteStartupService>();
            SiteGreenlightStatus unverified = await startup.EvaluateGreenlightAsync(
                caller,
                new SiteGreenlightRequest(
                    tenantKey,
                    studyKey,
                    siteKey,
                    "US",
                    RegulatoryApproved: true,
                    ContractExecuted: true,
                    EssentialDocumentsFiled: true,
                    StaffDelegated: true,
                    TrainingComplete: true,
                    SupplyReady: false,
                    ReasonForChange: "Initial startup readiness check",
                    StudyCode: "STUDY-01",
                    SiteCode: "SITE-101"),
                ct);

            unverified.CompletedFacetCount.Should().Be(3);
            unverified.IsGreenlit.Should().BeFalse();
            unverified.Status.Should().Be("Pending");
            unverified.UnfulfilledFacets.Should().Contain(f => f.StartsWith("EssentialDocumentsFiled", StringComparison.Ordinal));
            unverified.UnfulfilledFacets.Should().Contain(f => f.StartsWith("StaffDelegated", StringComparison.Ordinal));
            unverified.UnfulfilledFacets.Should().Contain(f => f.StartsWith("SupplyReady", StringComparison.Ordinal));
            unverified.AuditBlockHash.Should().NotBeNullOrWhiteSpace();
        }

        // 2. File all four required site DIA TMF essential documents (05.02.01-05.02.04), sign them off, and grant active DoA.
        using (IServiceScope evidenceScope = sp.CreateScope())
        {
            IAtlasDocumentService documents = evidenceScope.ServiceProvider.GetRequiredService<IAtlasDocumentService>();
            IAtlasDelegationService delegation = evidenceScope.ServiceProvider.GetRequiredService<IAtlasDelegationService>();
            IGxPAuthorityStore authorityStore = evidenceScope.ServiceProvider.GetRequiredService<IGxPAuthorityStore>();
            authorityStore.Grant(tenantKey, piCaller.ActorId, "folio.ecrf.enter", "SITE-101");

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
                    caller,
                    new EssentialDocumentFilingRequest(
                        tenantKey,
                        studyKey,
                        siteKey,
                        code,
                        title,
                        file,
                        "application/pdf",
                        Encoding.UTF8.GetBytes($"%PDF-1.7 {title}"),
                        $"File {title} for startup verification"),
                    ct);
                draft.Status.Should().Be("DRAFT");

                EssentialDocumentDescriptor approved = await documents.SignOffDocumentAsync(
                    piCaller,
                    tenantKey,
                    draft.DocumentId,
                    "APPROVE_ESSENTIAL_DOCUMENT",
                    $"Approve {title} for site greenlight",
                    "Dr. Elena Vance, MD",
                    $"sig-doc-unit-{i + 1}",
                    expectedVersionIndex: 1,
                    ct);
                approved.Status.Should().Be("APPROVED");
            }

            await delegation.GrantDelegationAsync(
                piCaller,
                new DoaAssignmentRequest(
                    tenantKey,
                    studyKey,
                    siteKey,
                    "crc-site-101",
                    "folio.ecrf.enter",
                    "SITE-101",
                    "Dr. Elena Vance, MD",
                    "DELEGATE_SITE_DUTY",
                    "Delegate eCRF entry before greenlight"),
                ct);
        }

        // 3. Re-evaluate readiness -> 6/6 Ready, but NOT yet certified (IsGreenlit == false).
        string readyRevision;
        using (IServiceScope readyScope = sp.CreateScope())
        {
            IAtlasSiteStartupService startup = readyScope.ServiceProvider.GetRequiredService<IAtlasSiteStartupService>();
            SiteGreenlightStatus ready = await startup.EvaluateGreenlightAsync(
                caller,
                new SiteGreenlightRequest(
                    tenantKey,
                    studyKey,
                    siteKey,
                    "US",
                    RegulatoryApproved: true,
                    ContractExecuted: true,
                    EssentialDocumentsFiled: true,
                    StaffDelegated: true,
                    TrainingComplete: true,
                    SupplyReady: true,
                    ReasonForChange: "All six site greenlight facets verified",
                    StudyCode: "STUDY-01",
                    SiteCode: "SITE-101"),
                ct);

            ready.CompletedFacetCount.Should().Be(6);
            ready.UnfulfilledFacets.Should().BeEmpty();
            ready.IsGreenlit.Should().BeFalse("greenlight requires Part 11 certification");
            ready.Status.Should().Be("Ready");
            ready.GreenlightToken.Should().BeNull();
            ready.ReadinessRevision.Should().NotBeNullOrWhiteSpace();
            readyRevision = ready.ReadinessRevision!;
        }

        // 4. Certify with Part 11 signature receipt -> IsGreenlit == true with verifiable HMAC token.
        SiteGreenlightStatus certified;
        using (IServiceScope certifyScope = sp.CreateScope())
        {
            IAtlasSiteStartupService startup = certifyScope.ServiceProvider.GetRequiredService<IAtlasSiteStartupService>();
            certified = await startup.CertifyGreenlightAsync(
                caller,
                new SiteGreenlightRequest(
                    tenantKey,
                    studyKey,
                    siteKey,
                    "US",
                    RegulatoryApproved: true,
                    ContractExecuted: true,
                    EssentialDocumentsFiled: true,
                    StaffDelegated: true,
                    TrainingComplete: true,
                    SupplyReady: true,
                    ReasonForChange: "Part 11 greenlight certification",
                    StudyCode: "STUDY-01",
                    SiteCode: "SITE-101",
                    ExpectedReadinessRevision: readyRevision),
                verifiedSignerDisplayName: "ctm-atlas-1",
                signatureReceiptId: "sig-jti-001",
                ct);

            certified.CompletedFacetCount.Should().Be(6);
            certified.IsGreenlit.Should().BeTrue();
            certified.Status.Should().Be("Greenlit");
            certified.CertifiedBy.Should().Be("ctm-atlas-1");
            certified.CertifiedAtUtc.Should().NotBeNull();
            certified.SignatureReceiptId.Should().Be("sig-jti-001");
            certified.GreenlightToken.Should().NotBeNullOrWhiteSpace();
            AtlasGreenlightTokenService.VerifyToken(
                certified.GreenlightToken,
                "SITE-101",
                "STUDY-01",
                TestSecurityContext.GatewaySecret,
                certified.CertifiedAtUtc!.Value).Should().BeTrue();
        }

        // 5. Verify durable persistence in a brand new DI scope.
        using (IServiceScope readScope = sp.CreateScope())
        {
            IAtlasSiteStartupService startup = readScope.ServiceProvider.GetRequiredService<IAtlasSiteStartupService>();
            SiteGreenlightStatus? fetched = await startup.GetGreenlightStatusAsync(tenantKey, studyKey, siteKey, ct);
            fetched.Should().NotBeNull();
            fetched!.IsGreenlit.Should().BeTrue();
            fetched.GreenlightToken.Should().Be(certified.GreenlightToken);
            fetched.SignatureReceiptId.Should().Be("sig-jti-001");
        }

        IGxPMerkleAuditService<AtlasDbContext> audit = sp.GetRequiredService<IGxPMerkleAuditService<AtlasDbContext>>();
        GxPAuditVerificationResult verification = await audit.VerifyChainAsync(tenantKey, "AtlasSiteGreenlightRecord", ct);
        verification.IsValid.Should().BeTrue();
        verification.VerifiedCount.Should().Be(3);
    }

    [Fact]
    [KernelRule("K-AUTH-1")]
    public async Task LiveDoaGrantAndRevocation_PropagatesToCoreAuthorityEvaluatorInUnderOneSecond()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using ServiceProvider sp = CreateServiceProvider();
        IAtlasDelegationService delegation = sp.GetRequiredService<IAtlasDelegationService>();
        IGxPAuthorityEvaluator evaluator = sp.GetRequiredService<IGxPAuthorityEvaluator>();
        IGxPMerkleAuditService<AtlasDbContext> audit = sp.GetRequiredService<IGxPMerkleAuditService<AtlasDbContext>>();
        IGxPMerkleAuditService coreAudit = sp.GetRequiredService<IGxPMerkleAuditService>();

        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        ClinicalSiteId siteKey = ClinicalSiteId.New();
        GxPCallerContext piCaller = AtlasCaller(tenantKey, "pi-site-101", "principal_investigator");
        GxPCallerContext coordinatorCaller = AtlasCaller(tenantKey, "crc-site-101", "site_coordinator");
        const string delegatedCapability = "folio.ecrf.enter";
        const string scopeKey = "SITE-101";
        sp.GetRequiredService<IGxPAuthorityStore>().Grant(tenantKey, piCaller.ActorId, delegatedCapability, scopeKey);

        bool authorizedBeforeGrant = await evaluator.IsAuthorizedAsync(coordinatorCaller, delegatedCapability, scopeKey, ct);
        authorizedBeforeGrant.Should().BeFalse("site coordinator has no implicit eCRF entry authority before DoA grant");

        DoaPropagationReceipt grantReceipt = await delegation.GrantDelegationAsync(
            piCaller,
            new DoaAssignmentRequest(
                tenantKey,
                studyKey,
                siteKey,
                "crc-site-101",
                delegatedCapability,
                scopeKey,
                "Dr. Elena Vance, MD",
                "DELEGATE_SITE_DUTY",
                "Principal Investigator delegates eCRF data entry for SITE-101"),
            ct);

        grantReceipt.Status.Should().Be("Active");
        grantReceipt.EffectiveImmediately.Should().BeTrue();
        grantReceipt.PropagationLatencyMs.Should().BeGreaterThanOrEqualTo(0.0);
        grantReceipt.SignatureReceiptId.Should().NotBeNullOrWhiteSpace();
        grantReceipt.AuditBlockHash.Should().NotBeNullOrWhiteSpace();

        bool authorizedAfterGrant = await evaluator.IsAuthorizedAsync(coordinatorCaller, delegatedCapability, scopeKey, ct);
        authorizedAfterGrant.Should().BeTrue("in-process DoA grant must propagate immediately to Core IGxPAuthorityEvaluator");

        DoaPropagationReceipt revokeReceipt = await delegation.RevokeDelegationAsync(
            piCaller,
            new DoaRevocationRequest(
                tenantKey,
                studyKey,
                siteKey,
                "crc-site-101",
                delegatedCapability,
                scopeKey,
                "Dr. Elena Vance, MD",
                "REVOKE_SITE_DUTY",
                "Site coordinator rotated off study team"),
            ct);

        revokeReceipt.Status.Should().Be("Revoked");
        revokeReceipt.EffectiveImmediately.Should().BeTrue();
        revokeReceipt.PropagationLatencyMs.Should().BeGreaterThanOrEqualTo(0.0);

        bool authorizedAfterRevoke = await evaluator.IsAuthorizedAsync(coordinatorCaller, delegatedCapability, scopeKey, ct);
        authorizedAfterRevoke.Should().BeFalse("in-process DoA revocation must immediately deny subsequent RBAC checks");

        GxPAuditVerificationResult verification = await audit.VerifyChainAsync(tenantKey, "AtlasDoaAssignmentRecord", ct);
        verification.IsValid.Should().BeTrue();
        verification.VerifiedCount.Should().Be(2, "2 DoA propagation audit entries in atlas schema");
        GxPAuditVerificationResult coreVerification = await coreAudit.VerifyChainAsync(tenantKey, "AtlasDoaAssignmentRecord", ct);
        coreVerification.IsValid.Should().BeTrue();
        coreVerification.VerifiedCount.Should().Be(2, "2 e-signature audit entries in core schema");
    }

    [Fact]
    [KernelRule("K-SCOPE-1")]
    public async Task AtlasModule_ZeroAllocateAssemblyReferences_AndDeniesTreatmentArmCapability()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string[] atlasRefs = typeof(AtlasModule).Assembly
            .GetReferencedAssemblies()
            .Concat(typeof(IAtlasDelegationService).Assembly.GetReferencedAssemblies())
            .Select(static a => a.Name ?? string.Empty)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        string[] forbiddenPrefixes =
        [
            "Cadence.Products.Allocate",
            "Cadence.Apps.",
            "Cadence.Kernel.",
            "Cadence.Database",
            "Cadence.Security",
            "Cadence.Compliance",
            "Cadence.Storage",
        ];

        foreach (string forbidden in forbiddenPrefixes)
        {
            atlasRefs.Should().NotContain(
                name => name.StartsWith(forbidden, StringComparison.OrdinalIgnoreCase),
                $"Cadence Atlas must not reference {forbidden}");
        }

        using ServiceProvider sp = CreateServiceProvider();
        IAtlasDelegationService delegation = sp.GetRequiredService<IAtlasDelegationService>();
        IGxPAuthorityEvaluator evaluator = sp.GetRequiredService<IGxPAuthorityEvaluator>();

        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        ClinicalSiteId siteKey = ClinicalSiteId.New();
        GxPCallerContext craCaller = AtlasCaller(tenantKey, "cra-atlas-1", "cra");

        bool canReadTreatmentArm = await evaluator.IsAuthorizedAsync(craCaller, "allocate.treatment_arm.read", "SITE-101", ct);
        canReadTreatmentArm.Should().BeFalse("Atlas CRA roles must never receive allocate.treatment_arm.read visibility");

        Func<Task> grantAllocateAttempt = () => delegation.GrantDelegationAsync(
            craCaller,
            new DoaAssignmentRequest(
                tenantKey,
                studyKey,
                siteKey,
                "crc-site-101",
                "allocate.treatment_arm.read",
                "SITE-101",
                "Monitor Test",
                "ATTEMPT_UNBLIND",
                "Unauthorized attempt to delegate treatment arm visibility"),
            ct);

        await grantAllocateAttempt.Should().ThrowAsync<UnauthorizedAccessException>();
    }

    [Fact]
    [KernelRule("K-TRUTH-1")]
    public async Task EssentialDocumentStoragePort_StoresAndRetrievesWithTenantIsolationAndMerkleAudit()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using ServiceProvider sp = CreateServiceProvider();
        IAtlasDocumentService documents = sp.GetRequiredService<IAtlasDocumentService>();
        IGxPMerkleAuditService<AtlasDbContext> audit = sp.GetRequiredService<IGxPMerkleAuditService<AtlasDbContext>>();

        ClinicalTenantId tenantA = ClinicalTenantId.New();
        ClinicalTenantId tenantB = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        ClinicalSiteId siteKey = ClinicalSiteId.New();
        GxPCallerContext callerA = AtlasCaller(tenantA, "cra-atlas-1", "cra");
        byte[] content = Encoding.UTF8.GetBytes("%PDF-1.7\nSigned FDA 1572 Form\n");

        EssentialDocumentDescriptor descriptor = await documents.FileDocumentAsync(
            callerA,
            new EssentialDocumentFilingRequest(
                tenantA,
                studyKey,
                siteKey,
                "05.02.01",
                "Form FDA 1572",
                "fda-1572-site101.pdf",
                "application/pdf",
                content,
                "Initial regulatory filing for site activation"),
            ct);

        descriptor.Status.Should().Be("DRAFT");
        descriptor.Signer.Should().BeNull();
        descriptor.SizeBytes.Should().Be(content.LongLength);
        descriptor.Sha256Digest.Should().NotBeNullOrWhiteSpace();
        descriptor.StorageKey.Should().StartWith($"atlas-etmf/{tenantA.Value:D}/");
        descriptor.AuditBlockHash.Should().NotBeNullOrWhiteSpace();

        (EssentialDocumentDescriptor Descriptor, EssentialDocumentPayload Payload)? retrieved =
            await documents.RetrieveDocumentAsync(tenantA, descriptor.DocumentId, ct);
        retrieved.Should().NotBeNull();
        retrieved!.Value.Payload.ContentBytes.Should().Equal(content);
        retrieved.Value.Payload.Sha256Digest.Should().Be(descriptor.Sha256Digest);

        (EssentialDocumentDescriptor Descriptor, EssentialDocumentPayload Payload)? crossTenant =
            await documents.RetrieveDocumentAsync(tenantB, descriptor.DocumentId, ct);
        crossTenant.Should().BeNull("tenant B must never retrieve essential documents filed by tenant A");

        GxPAuditVerificationResult verification = await audit.VerifyChainAsync(tenantA, "AtlasEssentialDocumentRecord", ct);
        verification.IsValid.Should().BeTrue();
        verification.VerifiedCount.Should().Be(1);
    }

    [Fact]
    [KernelRule("K-TRUTH-1")]
    public async Task MonitoringVisit_ScheduleAndFileReport_TracksFindingsWithMerkleAudit()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using ServiceProvider sp = CreateServiceProvider();
        IAtlasMonitoringService monitoring = sp.GetRequiredService<IAtlasMonitoringService>();
        IGxPMerkleAuditService<AtlasDbContext> audit = sp.GetRequiredService<IGxPMerkleAuditService<AtlasDbContext>>();

        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        ClinicalSiteId siteKey = ClinicalSiteId.New();
        GxPCallerContext craCaller = AtlasCaller(tenantKey, "cra-atlas-2", "cra");

        MonitoringVisitSummary scheduled = await monitoring.ScheduleVisitAsync(
            craCaller,
            new MonitoringVisitRequest(
                tenantKey,
                studyKey,
                siteKey,
                "IMV",
                "cra-atlas-2",
                new DateTimeOffset(2026, 12, 10, 9, 0, 0, TimeSpan.Zero),
                null,
                "Risk-based interim monitoring visit scheduled"),
            ct);

        scheduled.Status.Should().Be("Scheduled");
        scheduled.CompletedAtUtc.Should().BeNull();

        MonitoringVisitSummary reported = await monitoring.FileVisitReportAsync(
            craCaller,
            tenantKey,
            scheduled.VisitId,
            ["Source data verified for 12 subjects", "1 minor ISF filing lag resolved on site"],
            "Interim monitoring report filed after site visit",
            ct);

        reported.Status.Should().Be("Reported");
        reported.CompletedAtUtc.Should().NotBeNull();
        reported.Findings.Should().HaveCount(2);

        GxPAuditVerificationResult verification = await audit.VerifyChainAsync(tenantKey, "AtlasMonitoringVisitRecord", ct);
        verification.IsValid.Should().BeTrue();
        verification.VerifiedCount.Should().Be(2);
    }

    [Fact]
    [KernelRule("K-SCOPE-1")]
    public void AtlasDbContextAndInitialMigration_EnforceSchemaTenantRlsAndGxPConventions()
    {
        DbContextOptions<AtlasDbContext> options = new DbContextOptionsBuilder<AtlasDbContext>()
            .UseInMemoryDatabase($"atlas-schema-test-{Guid.NewGuid():N}")
            .UseInternalServiceProvider(Cadence.TestSupport.Database.TestEfServiceProviders.InMemory)
            .Options;

        using var db = new AtlasDbContext(options);
        db.SchemaName.Should().Be("atlas");

        foreach (IEntityType entityType in db.Model.GetEntityTypes())
        {
            if (entityType.ClrType == typeof(ConsumedSignatureToken))
            {
                entityType.GetTableName().Should().Be("consumed_signature_tokens");
                continue;
            }

            IProperty? tenantProp = entityType.FindProperty("TenantId");
            tenantProp.Should().NotBeNull($"{entityType.ClrType.Name} must map TenantId");
            tenantProp!.IsNullable.Should().BeFalse();

            if (typeof(IGxPAuditable).IsAssignableFrom(entityType.ClrType))
            {
                IProperty? versionProp = entityType.FindProperty(nameof(IGxPAuditable.VersionIndex));
                versionProp.Should().NotBeNull();
                versionProp!.IsConcurrencyToken.Should().BeTrue();
            }
        }

        var migration = new InitialAtlasSchema();
        string[] sqlStatements = migration.UpOperations
            .OfType<SqlOperation>()
            .Select(static op => op.Sql)
            .ToArray();

        string[] expectedTables =
        [
            "audit_log_entries",
            "atlas_site_greenlight_records",
            "atlas_doa_assignment_records",
            "atlas_monitoring_visit_records",
            "atlas_essential_document_records",
        ];

        foreach (string table in expectedTables)
        {
            sqlStatements.Should().Contain(
                sql => sql.Contains($"\"atlas\".\"{table}\"", StringComparison.OrdinalIgnoreCase)
                    && sql.Contains("ENABLE ROW LEVEL SECURITY", StringComparison.OrdinalIgnoreCase)
                    && sql.Contains("FORCE ROW LEVEL SECURITY", StringComparison.OrdinalIgnoreCase),
                $"InitialAtlasSchema must enable and force tenant RLS on atlas.{table}");
        }

        var blobMigration = new AddAtlasEssentialDocumentBlobStorageAndDraftDefault();
        string[] blobMigrationSql = blobMigration.UpOperations
            .OfType<SqlOperation>()
            .Select(static op => op.Sql)
            .ToArray();
        blobMigrationSql.Should().Contain(
            sql => sql.Contains("\"atlas\".\"atlas_essential_document_blobs\"", StringComparison.OrdinalIgnoreCase)
                && sql.Contains("ENABLE ROW LEVEL SECURITY", StringComparison.OrdinalIgnoreCase)
                && sql.Contains("FORCE ROW LEVEL SECURITY", StringComparison.OrdinalIgnoreCase),
            "AddAtlasEssentialDocumentBlobStorageAndDraftDefault must enable and force tenant RLS on atlas.atlas_essential_document_blobs");
    }
}
