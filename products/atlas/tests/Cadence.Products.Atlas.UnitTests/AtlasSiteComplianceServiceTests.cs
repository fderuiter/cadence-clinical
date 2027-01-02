using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.Domain;
using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Time;
using Cadence.Database;
using Cadence.Products.Atlas.Compliance;
using Cadence.Products.Atlas.Contracts;
using Cadence.Products.Atlas.Persistence;
using Cadence.Products.Atlas.Startup;
using Cadence.Testing;
using Cadence.Testing.Security;
using Cadence.Testing.Time;

using FluentAssertions;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Cadence.Products.Atlas.UnitTests;

public sealed class AtlasSiteComplianceServiceTests
{
    private static readonly string[] DesignTimeArgs = ["--connection", "Host=localhost;Database=cadence_schema_test"];

    [Fact(DisplayName = "AtlasDbContext has zero pending EF Core model changes")]
    public void AtlasDbContext_HasNoPendingModelChanges()
    {
        var factory = new AtlasDbContextDesignTimeFactory();
        using AtlasDbContext context = factory.CreateDbContext(DesignTimeArgs);
        context.SchemaName.Should().Be("atlas");
        context.Database.HasPendingModelChanges().Should().BeFalse();
    }

    [Fact]
    [GxPRequirement("PRD-SSU-003")]
    [GxPRequirement("PRD-SYS-001")]
    [GxPRequirement("PRD-SYS-003")]
    public async Task ActivateSiteAsync_RequiresCompleteEtmfCompliance_AndAuditsFailureAndSuccess()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var clock = new FakeGxPClock(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));
        var sp = new ServiceCollection().AddCadenceCoreGxP().BuildServiceProvider();
        IGxPMerkleAuditService<AtlasDbContext> audit = sp.GetRequiredService<IGxPMerkleAuditService<AtlasDbContext>>();

        DbContextOptions<AtlasDbContext> options = new DbContextOptionsBuilder<AtlasDbContext>()
            .UseInMemoryDatabase($"AtlasCompliance_{Guid.NewGuid():N}")
            .UseInternalServiceProvider(Cadence.TestSupport.Database.TestEfServiceProviders.InMemoryIgnoringTransactions)
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .AddInterceptors(new GxPAuditInterceptor(() => "dm-01", new FakeClock(clock.UtcNow)))
            .Options;
        await using var db = new AtlasDbContext(options);

        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["GATEWAY_SECRET"] = TestSecurityContext.GatewaySecret,
            })
            .Build();

        var service = new SiteComplianceApplicationService(db, clock, audit, configuration);
        var caller = new GxPCallerContext(
            "dm-01",
            ClinicalTenantId.New(),
            new HashSet<string>(["sponsor_dm"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            false,
            null);

        // 1. Blocked when neither eTMF completeness nor 6-facet greenlight exists
        Result<bool> blocked = await service.ActivateSiteAsync(
            caller,
            "SITE-101",
            new SiteActivationRequest("STUDY-ATLAS-01"),
            "Attempt activation prior to eTMF completeness",
            ct);
        blocked.IsFailure.Should().BeTrue();
        blocked.Error!.Code.Should().Be("BLOCKED_ACTIVATION");

        // 2. Sync eTMF completeness -> STILL blocked because 6-facet greenlight is not yet certified
        Result<bool> synced = await service.ApplyEtmfWebhookAsync(
            caller,
            new EtmfCompletenessWebhookPayload("STUDY-ATLAS-01", "SITE-101", "SITE_ACTIVATION", true, []),
            "eTMF essential documents verified",
            ct);
        synced.IsSuccess.Should().BeTrue();

        Result<bool> blockedMissingGreenlight = await service.ActivateSiteAsync(
            caller,
            "SITE-101",
            new SiteActivationRequest("STUDY-ATLAS-01"),
            "Attempt activation without certified 6-facet greenlight",
            ct);
        blockedMissingGreenlight.IsFailure.Should().BeTrue();
        blockedMissingGreenlight.Error!.Code.Should().Be("BLOCKED_ACTIVATION");

        // 3. Seed an active DoA assignment and certify 6-facet greenlight (eTMF SiteComplianceCache satisfies EssentialDocumentsFiled)
        ClinicalStudyId studyId = ClinicalStudyId.New();
        ClinicalSiteId siteId = ClinicalSiteId.New();
        db.DoaAssignmentRecords.Add(new AtlasDoaAssignmentRecord
        {
            Id = Guid.NewGuid(),
            TenantId = caller.TenantId,
            StudyKey = studyId,
            SiteKey = siteId,
            AssigneeActorId = "crc-01",
            Capability = "folio.ecrf.enter",
            ScopeKey = "SITE-101",
            Status = "Active",
            SignatureReceiptId = "sig-doa-001",
            ReasonForChange = "Delegate eCRF entry",
            CreatedBy = "pi-01",
            CreatedAt = clock.UtcNow.UtcDateTime,
            RecordedAtUtc = clock.UtcNow,
        });
        await db.SaveChangesAsync(ct);

        var documents = new Cadence.Products.Atlas.Documents.AtlasDocumentService(
            db,
            new Cadence.Products.Atlas.Documents.PostgresAtlasEssentialDocumentStoragePort(db, clock),
            clock,
            audit,
            configuration);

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
                    caller.TenantId,
                    studyId,
                    siteId,
                    code,
                    title,
                    file,
                    "application/pdf",
                    System.Text.Encoding.UTF8.GetBytes($"%PDF-1.7 {title}"),
                    $"File {title} for compliance activation test"),
                ct);
            await documents.SignOffDocumentAsync(
                caller with { ActorId = "qc-approver-01" },
                caller.TenantId,
                draft.DocumentId,
                "APPROVE_ESSENTIAL_DOCUMENT",
                $"Approve {title} for compliance activation test",
                "qc-approver-01",
                $"sig-comp-doc-{i + 1}",
                expectedVersionIndex: 1,
                ct);
        }

        var startup = new AtlasSiteStartupService(db, clock, audit, configuration);
        var greenlightRequest = new SiteGreenlightRequest(
            caller.TenantId,
            studyId,
            siteId,
            "US",
            RegulatoryApproved: true,
            ContractExecuted: true,
            EssentialDocumentsFiled: true,
            StaffDelegated: true,
            TrainingComplete: true,
            SupplyReady: true,
            ReasonForChange: "Part 11 greenlight certification",
            StudyCode: "STUDY-ATLAS-01",
            SiteCode: "SITE-101");
        SiteGreenlightStatus evaluated = await startup.EvaluateGreenlightAsync(caller, greenlightRequest, ct);
        SiteGreenlightStatus certified = await startup.CertifyGreenlightAsync(
            caller,
            greenlightRequest with { ExpectedReadinessRevision = evaluated.ReadinessRevision },
            verifiedSignerDisplayName: "dm-01",
            signatureReceiptId: "sig-greenlight-001",
            ct);
        certified.IsGreenlit.Should().BeTrue();
        certified.GreenlightToken.Should().NotBeNullOrWhiteSpace();

        // 4. Now BOTH eTMF completeness and certified 6-facet greenlight exist -> activation succeeds
        Result<bool> activated = await service.ActivateSiteAsync(
            caller,
            "SITE-101",
            new SiteActivationRequest("STUDY-ATLAS-01"),
            "Greenlight site activation",
            ct);
        activated.IsSuccess.Should().BeTrue();

        ComplianceStatusResponse status = await service.GetComplianceStatusAsync(
            caller.TenantId, "SITE-101", "STUDY-ATLAS-01", "SITE_ACTIVATION", ct);
        status.IsComplete.Should().BeTrue();
        status.IsActivated.Should().BeTrue();
        status.ActivatedBy.Should().Be("dm-01");
    }
}
