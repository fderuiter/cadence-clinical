using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Persistence;
using Cadence.Core.GxP.Security;
using Cadence.Products.Atlas;
using Cadence.Products.Atlas.Contracts;
using Cadence.Products.Atlas.Persistence;
using Cadence.Testing;
using Cadence.TestSupport.Hosting;

using FluentAssertions;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Xunit;

namespace Cadence.Products.Atlas.IntegrationTests;

/// <summary>
/// Single-product host integration tests for the Cadence Atlas module covering end-to-end site greenlight,
/// live DoA propagation under one second, blinding isolation, and essential document storage.
/// </summary>
[Trait("Category", "Integration")]
public sealed class AtlasModuleIntegrationTests : IAsyncLifetime
{
    private SingleProductTestHost _host = null!;

    public async ValueTask InitializeAsync()
    {
        string dbName = $"atlas-host-integration-{Guid.NewGuid():N}";
        _host = await SingleProductTestHost.StartAsync<AtlasModule>(builder =>
        {
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<DbContextOptions<AtlasDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<AtlasDbContext>>();
                services.AddDbContext<AtlasDbContext>(options =>
                {
                    options.UseInMemoryDatabase(dbName);
                    options.ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning));
                });
                services.RemoveAll<DbContextOptions<CoreAuditDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<CoreAuditDbContext>>();
                services.AddDbContext<CoreAuditDbContext>(options =>
                {
                    options.UseInMemoryDatabase($"{dbName}-core-audit");
                    options.ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning));
                });
                services.RemoveAll<IGxPClinicalWriteLock>();
                services.AddSingleton<IGxPClinicalWriteLock, AlwaysWritableClinicalLock>();
            });
        });
    }

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    [Fact]
    [KernelRule("K-AUTH-1")]
    public async Task PlatformHost_AtlasModule_EndToEndGreenlightAndLiveDoaPropagationUnderOneSecond()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using IServiceScope scope = _host.Services.CreateScope();

        IAtlasSiteStartupService startup = scope.ServiceProvider.GetRequiredService<IAtlasSiteStartupService>();
        IAtlasDelegationService delegation = scope.ServiceProvider.GetRequiredService<IAtlasDelegationService>();
        IAtlasDocumentService documents = scope.ServiceProvider.GetRequiredService<IAtlasDocumentService>();
        IGxPAuthorityEvaluator evaluator = scope.ServiceProvider.GetRequiredService<IGxPAuthorityEvaluator>();
        IGxPAuthorityStore authorityStore = scope.ServiceProvider.GetRequiredService<IGxPAuthorityStore>();
        IGxPMerkleAuditService<AtlasDbContext> audit = scope.ServiceProvider.GetRequiredService<IGxPMerkleAuditService<AtlasDbContext>>();

        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        ClinicalSiteId siteKey = ClinicalSiteId.New();
        authorityStore.Grant(tenantKey, "pi-host-test-1", "folio.query.respond", "SITE-202");

        var piCaller = new GxPCallerContext(
            "pi-host-test-1",
            tenantKey,
            new HashSet<string>(["principal_investigator"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["SITE-202"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["STUDY-HOST"], StringComparer.OrdinalIgnoreCase),
            IsParticipant: false,
            ParticipantSubject: null);

        var coordinatorCaller = new GxPCallerContext(
            "crc-host-test-1",
            tenantKey,
            new HashSet<string>(["site_coordinator"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["SITE-202"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["STUDY-HOST"], StringComparer.OrdinalIgnoreCase),
            IsParticipant: false,
            ParticipantSubject: null);

        (string Code, string Title, string File)[] requiredDocs =
        [
            ("05.02.01", "Form FDA 1572", "fda-1572-host.pdf"),
            ("05.02.02", "Financial Disclosure", "fin-disclosure-host.pdf"),
            ("05.02.03", "Principal Investigator CV", "pi-cv-host.pdf"),
            ("05.02.04", "Medical License", "medical-license-host.pdf"),
        ];

        for (int i = 0; i < requiredDocs.Length; i++)
        {
            (string code, string title, string file) = requiredDocs[i];
            EssentialDocumentDescriptor draft = await documents.FileDocumentAsync(
                piCaller,
                new EssentialDocumentFilingRequest(
                    tenantKey,
                    studyKey,
                    siteKey,
                    code,
                    title,
                    file,
                    "application/pdf",
                    Encoding.UTF8.GetBytes($"%PDF-1.7 Host {title}"),
                    $"Essential document filing ({code}) for host greenlight test"),
                ct);
            await documents.SignOffDocumentAsync(
                piCaller with { ActorId = "qc-host-approver" },
                tenantKey,
                draft.DocumentId,
                "APPROVE_ESSENTIAL_DOCUMENT",
                $"Approve {title} for host greenlight test",
                "qc-host-approver",
                $"sig-host-doc-{i + 1}",
                expectedVersionIndex: 1,
                ct);
        }

        DoaPropagationReceipt grant = await delegation.GrantDelegationAsync(
            piCaller,
            new DoaAssignmentRequest(
                tenantKey,
                studyKey,
                siteKey,
                "crc-host-test-1",
                "folio.query.respond",
                "SITE-202",
                "Dr. Pieter van Dijk",
                "DELEGATE_QUERY_RESPONSE",
                "Host integration DoA grant"),
            ct);

        grant.EffectiveImmediately.Should().BeTrue();
        grant.PropagationLatencyMs.Should().BeLessThan(1000.0);
        (await evaluator.IsAuthorizedAsync(coordinatorCaller, "folio.query.respond", "SITE-202", ct)).Should().BeTrue();

        var greenlightRequest = new SiteGreenlightRequest(
            tenantKey,
            studyKey,
            siteKey,
            "NL",
            RegulatoryApproved: true,
            ContractExecuted: true,
            EssentialDocumentsFiled: true,
            StaffDelegated: true,
            TrainingComplete: true,
            SupplyReady: true,
            ReasonForChange: "Host integration greenlight certification",
            StudyCode: "STUDY-HOST",
            SiteCode: "SITE-202");
        SiteGreenlightStatus evaluated = await startup.EvaluateGreenlightAsync(piCaller, greenlightRequest, ct);
        SiteGreenlightStatus greenlight = await startup.CertifyGreenlightAsync(
            piCaller,
            greenlightRequest with { ExpectedReadinessRevision = evaluated.ReadinessRevision },
            verifiedSignerDisplayName: "pi-host-test-1",
            signatureReceiptId: "sig-host-001",
            ct);
        greenlight.IsGreenlit.Should().BeTrue();
        greenlight.GreenlightToken.Should().NotBeNullOrWhiteSpace();

        DoaPropagationReceipt revoke = await delegation.RevokeDelegationAsync(
            piCaller,
            new DoaRevocationRequest(
                tenantKey,
                studyKey,
                siteKey,
                "crc-host-test-1",
                "folio.query.respond",
                "SITE-202",
                "Dr. Pieter van Dijk",
                "REVOKE_QUERY_RESPONSE",
                "Host integration DoA revocation"),
            ct);

        revoke.EffectiveImmediately.Should().BeTrue();
        revoke.PropagationLatencyMs.Should().BeLessThan(1000.0);
        (await evaluator.IsAuthorizedAsync(coordinatorCaller, "folio.query.respond", "SITE-202", ct)).Should().BeFalse();

        (await audit.VerifyChainAsync(tenantKey, cancellationToken: ct)).IsValid.Should().BeTrue();
    }

    [Fact]
    [KernelRule("K-SCOPE-1")]
    public async Task PlatformHost_AtlasRoles_DeniedAllocateTreatmentArmAndStoreEssentialDocuments()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using IServiceScope scope = _host.Services.CreateScope();

        IAtlasDelegationService delegation = scope.ServiceProvider.GetRequiredService<IAtlasDelegationService>();
        IAtlasDocumentService documents = scope.ServiceProvider.GetRequiredService<IAtlasDocumentService>();
        IGxPAuthorityEvaluator evaluator = scope.ServiceProvider.GetRequiredService<IGxPAuthorityEvaluator>();
        IGxPMerkleAuditService<AtlasDbContext> audit = scope.ServiceProvider.GetRequiredService<IGxPMerkleAuditService<AtlasDbContext>>();

        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        ClinicalSiteId siteKey = ClinicalSiteId.New();

        var craCaller = new GxPCallerContext(
            "cra-host-test-1",
            tenantKey,
            new HashSet<string>(["cra"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["SITE-202"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["STUDY-HOST"], StringComparer.OrdinalIgnoreCase),
            IsParticipant: false,
            ParticipantSubject: null);

        (await evaluator.IsAuthorizedAsync(craCaller, "allocate.treatment_arm.read", "SITE-202", ct)).Should().BeFalse();

        Func<Task> allocateAttempt = () => delegation.GrantDelegationAsync(
            craCaller,
            new DoaAssignmentRequest(
                tenantKey,
                studyKey,
                siteKey,
                "crc-host-test-1",
                "allocate.treatment_arm.read",
                "SITE-202",
                "CRA Test",
                "DENIED_BLINDING_BREAK",
                "Must fail closed"),
            ct);
        await allocateAttempt.Should().ThrowAsync<UnauthorizedAccessException>();

        byte[] payload = Encoding.UTF8.GetBytes("Essential eISF Monitoring Plan v1.0");
        EssentialDocumentDescriptor filed = await documents.FileDocumentAsync(
            craCaller,
            new EssentialDocumentFilingRequest(
                tenantKey,
                studyKey,
                siteKey,
                "05.04.01",
                "Site Monitoring Plan",
                "monitoring-plan-v1.txt",
                "text/plain",
                payload,
                "Filed via IAtlasEssentialDocumentStoragePort in platform host"),
            ct);

        (EssentialDocumentDescriptor Descriptor, EssentialDocumentPayload Payload)? retrieved =
            await documents.RetrieveDocumentAsync(tenantKey, filed.DocumentId, ct);
        retrieved.Should().NotBeNull();
        retrieved!.Value.Payload.ContentBytes.Should().Equal(payload);

        (await audit.VerifyChainAsync(tenantKey, "AtlasEssentialDocumentRecord", ct)).IsValid.Should().BeTrue();
    }

    private sealed class AlwaysWritableClinicalLock : IGxPClinicalWriteLock
    {
        public Task<bool> IsWritableAsync(
            string studyCode,
            string? siteCode,
            string? subjectCode,
            CancellationToken cancellationToken) => Task.FromResult(true);
    }
}
