using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Persistence;
using Cadence.Core.GxP.Security;
using Cadence.Products.Assure.Persistence;
using Cadence.Products.Beacon.Audit;
using Cadence.Products.Beacon.Contracts;
using Cadence.Products.Beacon.Endpoints;
using Cadence.Products.Beacon.Persistence;
using Cadence.Security.Authentication;
using Cadence.Testing;
using Cadence.Testing.Hosting;
using Cadence.Testing.Security;

using FluentAssertions;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Xunit;

namespace Cadence.IntegrationTests.Beacon;

/// <summary>
/// HTTP endpoint integration tests for Beacon consent disclosure auditing (CORE-FEAT-785, CORE-AMB-731):
/// write capability separation, server-evaluated consent outcomes, participant site scope enforcement,
/// fail-closed audit site scoping, and canonical RBAC governance role normalization.
/// </summary>
public sealed class BeaconDisclosureAuditEndpointsTests : IDisposable
{
    private const string SampleDigest = "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855"; // pragma: allowlist secret

    private static readonly DateTimeOffset FixedNow = new(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);

    private static readonly JsonSerializerOptions SnakeCaseJson = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    private readonly WebApplicationFactory<Cadence.Platform.Host.Program> _factory;

    public BeaconDisclosureAuditEndpointsTests()
    {
        _factory = CreatePlatformHostFactory();
    }

    public void Dispose() => _factory.Dispose();

    [Fact]
    [KernelRule("K-AUTH-1")]
    public async Task EvaluateDisclosure_RequiresWriteCapability_RejectsReadOnlyCallerWith403()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ClinicalTenantId tenantId = ClinicalTenantId.New();
        ClinicalStudyId studyId = ClinicalStudyId.New();
        ClinicalSiteId siteId = ClinicalSiteId.New();
        ClinicalParticipantId participantId = ClinicalParticipantId.New();

        await SeedActiveConsentAsync(tenantId, studyId, siteId, participantId, ct);
        GrantCapabilities(tenantId, "crc-readonly", "beacon.consent.read");
        GrantCapabilities(tenantId, "crc-writer", "beacon.consent.write");

        using HttpClient readOnlyClient = _factory.CreateSignedClient(new GatewayIdentity(
            UserId: "crc-readonly",
            Roles: ["crc"],
            SiteIds: [siteId.ToString()],
            TenantId: tenantId.ToString(),
            StudyIds: [studyId.ToString()]));

        using HttpClient writeClient = _factory.CreateSignedClient(new GatewayIdentity(
            UserId: "crc-writer",
            Roles: ["crc"],
            SiteIds: [siteId.ToString()],
            TenantId: tenantId.ToString(),
            StudyIds: [studyId.ToString()]));

        var payload = new BeaconDisclosureAuditEndpoints.EvaluateConsentDisclosureRequest(
            ParticipantKey: participantId.Value,
            SiteKey: siteId.Value,
            RecipientId: "org:central-lab",
            PolicyId: "POL-CONSENT-01",
            PolicyVersion: "2.0",
            PurposeOfUse: "ClinicalTrialSafetyMonitoring",
            ReasonForChange: "Routine safety lab disclosure");

        HttpResponseMessage denied = await readOnlyClient.PostAsJsonAsync(
            $"/api/v1/beacon/studies/{studyId}/consent-disclosures/evaluate",
            payload,
            SnakeCaseJson,
            ct);
        denied.StatusCode.Should().Be(HttpStatusCode.Forbidden, "read-only callers must not mutate disclosure audit logs");

        HttpResponseMessage allowed = await writeClient.PostAsJsonAsync(
            $"/api/v1/beacon/studies/{studyId}/consent-disclosures/evaluate",
            payload,
            SnakeCaseJson,
            ct);
        allowed.StatusCode.Should().Be(HttpStatusCode.OK);

        ConsentDisclosureAuditRecord? record = await allowed.Content.ReadFromJsonAsync<ConsentDisclosureAuditRecord>(SnakeCaseJson, ct);
        record.Should().NotBeNull();
        record!.Outcome.Should().Be(ConsentDisclosureOutcome.Permitted);
        record.PolicyContext.ConsentDirectiveId.Should().NotBeNullOrWhiteSpace();
        record.PolicyContext.DenialCode.Should().BeNull();
    }

    [Fact]
    [KernelRule("K-TRUTH-1")]
    public async Task EvaluateDisclosure_ComputesOutcomeServerSide_AcrossAllConsentAndEligibilityStates()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ClinicalTenantId tenantId = ClinicalTenantId.New();
        ClinicalStudyId studyId = ClinicalStudyId.New();
        ClinicalSiteId siteId = ClinicalSiteId.New();

        ClinicalParticipantId activeParticipant = ClinicalParticipantId.New();
        ClinicalParticipantId unconsentedParticipant = ClinicalParticipantId.New();
        ClinicalParticipantId reconsentParticipant = ClinicalParticipantId.New();
        ClinicalParticipantId ineligibleParticipant = ClinicalParticipantId.New();
        ClinicalParticipantId withdrawnParticipant = ClinicalParticipantId.New();

        Guid activeRecordId = await SeedActiveConsentAsync(tenantId, studyId, siteId, activeParticipant, ct);
        await SeedActiveConsentAsync(tenantId, studyId, siteId, reconsentParticipant, ct);
        await SeedActiveConsentAsync(tenantId, studyId, siteId, ineligibleParticipant, ct);
        await SeedActiveConsentAsync(tenantId, studyId, siteId, withdrawnParticipant, ct);

        using (IServiceScope scope = _factory.Services.CreateScope())
        {
            IBeaconConsentService consentService = scope.ServiceProvider.GetRequiredService<IBeaconConsentService>();
            GxPCallerContext staff = new(
                "pi-seed",
                tenantId,
                new HashSet<string>(["investigator"], StringComparer.OrdinalIgnoreCase),
                new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
                new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
                IsParticipant: false,
                ParticipantSubject: null);

            await consentService.RequireReconsentAsync(
                staff, tenantId, studyId, reconsentParticipant, "ICF-MAIN", "v2.0", "Protocol amendment v2", ct);

            await consentService.RevokeEligibilityAsync(
                staff, tenantId, studyId, ineligibleParticipant, "Screen failure", ct);

            GxPCallerContext withdrawnCaller = new(
                withdrawnParticipant.ToString(),
                tenantId,
                new HashSet<string>(["participant"], StringComparer.OrdinalIgnoreCase),
                new HashSet<string>(StringComparer.OrdinalIgnoreCase),
                new HashSet<string>([studyId.ToString()], StringComparer.OrdinalIgnoreCase),
                IsParticipant: true,
                ParticipantSubject: withdrawnParticipant.ToString());

            await consentService.WithdrawConsentAsync(
                withdrawnCaller, tenantId, studyId, withdrawnParticipant, "Participant withdrew", ct);
        }

        GrantCapabilities(tenantId, "crc-eval", "beacon.consent.write");
        using HttpClient client = _factory.CreateSignedClient(new GatewayIdentity(
            UserId: "crc-eval",
            Roles: ["crc"],
            SiteIds: [siteId.ToString()],
            TenantId: tenantId.ToString(),
            StudyIds: [studyId.ToString()]));

        // 1. Active consented eligible participant -> Permitted with server-resolved ConsentDirectiveId
        ConsentDisclosureAuditRecord activeResult = await PostEvaluateAsync(client, studyId, activeParticipant.Value, siteId.Value, ct);
        activeResult.Outcome.Should().Be(ConsentDisclosureOutcome.Permitted);
        activeResult.PolicyContext.DenialCode.Should().BeNull();
        activeResult.PolicyContext.ConsentDirectiveId.Should().Be(activeRecordId.ToString("D"));

        // 2. Unconsented participant -> Denied with BEACON.NO_ACTIVE_CONSENT
        ConsentDisclosureAuditRecord unconsentedResult = await PostEvaluateAsync(client, studyId, unconsentedParticipant.Value, siteId.Value, ct);
        unconsentedResult.Outcome.Should().Be(ConsentDisclosureOutcome.Denied);
        unconsentedResult.PolicyContext.DenialCode.Should().Be(BeaconConsentDisclosureEvaluator.NoActiveConsentCode);

        // 3. Pending re-consent -> Denied with BEACON.RECONSENT_REQUIRED
        ConsentDisclosureAuditRecord reconsentResult = await PostEvaluateAsync(client, studyId, reconsentParticipant.Value, siteId.Value, ct);
        reconsentResult.Outcome.Should().Be(ConsentDisclosureOutcome.Denied);
        reconsentResult.PolicyContext.DenialCode.Should().Be(BeaconConsentDisclosureEvaluator.ReconsentRequiredCode);

        // 4. Eligibility revoked -> Denied with BEACON.PARTICIPANT_INELIGIBLE
        ConsentDisclosureAuditRecord ineligibleResult = await PostEvaluateAsync(client, studyId, ineligibleParticipant.Value, siteId.Value, ct);
        ineligibleResult.Outcome.Should().Be(ConsentDisclosureOutcome.Denied);
        ineligibleResult.PolicyContext.DenialCode.Should().Be(BeaconConsentDisclosureEvaluator.ParticipantIneligibleCode);

        // 5. Withdrawn consent -> Denied with BEACON.CONSENT_WITHDRAWN
        ConsentDisclosureAuditRecord withdrawnResult = await PostEvaluateAsync(client, studyId, withdrawnParticipant.Value, siteId.Value, ct);
        withdrawnResult.Outcome.Should().Be(ConsentDisclosureOutcome.Denied);
        withdrawnResult.PolicyContext.DenialCode.Should().Be(BeaconConsentDisclosureEvaluator.ConsentWithdrawnCode);
    }

    [Fact]
    [KernelRule("K-SCOPE-1")]
    public async Task EvaluateDisclosure_EnforcesParticipantSiteScope_EvenWhenSiteKeyOmittedOrConflicting()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ClinicalTenantId tenantId = ClinicalTenantId.New();
        ClinicalStudyId studyId = ClinicalStudyId.New();
        ClinicalSiteId siteA = ClinicalSiteId.New();
        ClinicalSiteId siteB = ClinicalSiteId.New();
        ClinicalParticipantId participantA = ClinicalParticipantId.New();
        ClinicalParticipantId participantB = ClinicalParticipantId.New();
        ClinicalParticipantId unknownSiteParticipant = ClinicalParticipantId.New();

        await SeedActiveConsentAsync(tenantId, studyId, siteA, participantA, ct);
        await SeedActiveConsentAsync(tenantId, studyId, siteB, participantB, ct);

        GrantCapabilities(tenantId, "crc-site-a", "beacon.consent.write");
        using HttpClient siteAClient = _factory.CreateSignedClient(new GatewayIdentity(
            UserId: "crc-site-a",
            Roles: ["crc"],
            SiteIds: [siteA.ToString()],
            TenantId: tenantId.ToString(),
            StudyIds: [studyId.ToString()]));

        // 1. Omitting SiteKey for cross-site participantB -> 403 BEACON.SCOPE_DENIED
        HttpResponseMessage crossSiteOmitted = await siteAClient.PostAsJsonAsync(
            $"/api/v1/beacon/studies/{studyId}/consent-disclosures/evaluate",
            BuildRequest(participantB.Value, siteKey: null),
            SnakeCaseJson,
            ct);
        crossSiteOmitted.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // 2. Spoofing SiteKey = siteA for participantB (enrolled at siteB) -> 403 BEACON.SITE_SCOPE_MISMATCH
        HttpResponseMessage conflictingSite = await siteAClient.PostAsJsonAsync(
            $"/api/v1/beacon/studies/{studyId}/consent-disclosures/evaluate",
            BuildRequest(participantB.Value, siteKey: siteA.Value),
            SnakeCaseJson,
            ct);
        conflictingSite.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // 3. Omitting SiteKey for participant with unknown site -> fail closed 403
        HttpResponseMessage unknownSite = await siteAClient.PostAsJsonAsync(
            $"/api/v1/beacon/studies/{studyId}/consent-disclosures/evaluate",
            BuildRequest(unknownSiteParticipant.Value, siteKey: null),
            SnakeCaseJson,
            ct);
        unknownSite.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // 4. Omitting SiteKey for participantA (enrolled at siteA) -> 200 OK with server-resolved SiteKey = siteA
        ConsentDisclosureAuditRecord resolved = await PostEvaluateAsync(siteAClient, studyId, participantA.Value, siteKey: null, ct);
        resolved.SiteKey.Should().Be(siteA.Value);
        resolved.Outcome.Should().Be(ConsentDisclosureOutcome.Permitted);
    }

    [Fact]
    [KernelRule("K-SCOPE-1")]
    public async Task QueryAudit_EnforcesFailClosedSiteScoping_AndCanonicalGovernanceRoles()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ClinicalTenantId tenantA = ClinicalTenantId.New();
        ClinicalTenantId tenantB = ClinicalTenantId.New();
        ClinicalStudyId studyId = ClinicalStudyId.New();
        ClinicalSiteId siteA = ClinicalSiteId.New();
        ClinicalSiteId siteB = ClinicalSiteId.New();
        ClinicalParticipantId participantA = ClinicalParticipantId.New();
        ClinicalParticipantId participantB = ClinicalParticipantId.New();

        await SeedActiveConsentAsync(tenantA, studyId, siteA, participantA, ct);
        await SeedActiveConsentAsync(tenantA, studyId, siteB, participantB, ct);

        GrantCapabilities(tenantA, "writer-all", "beacon.consent.write");
        using HttpClient writer = _factory.CreateSignedClient(new GatewayIdentity(
            UserId: "writer-all",
            Roles: ["crc"],
            SiteIds: ["*"],
            TenantId: tenantA.ToString(),
            StudyIds: [studyId.ToString()]));

        await PostEvaluateAsync(writer, studyId, participantA.Value, siteA.Value, ct);
        await PostEvaluateAsync(writer, studyId, participantB.Value, siteB.Value, ct);

        // 1. Site A staff omitting ?siteKey= MUST see ONLY Site A (zero leakage of Site B)
        GrantCapabilities(tenantA, "crc-site-a-reader", "beacon.consent.read");
        using HttpClient siteAReader = _factory.CreateSignedClient(new GatewayIdentity(
            UserId: "crc-site-a-reader",
            Roles: ["crc"],
            SiteIds: [siteA.ToString()],
            TenantId: tenantA.ToString(),
            StudyIds: [studyId.ToString()]));

        BeaconDisclosureAuditEndpoints.DisclosureAuditResponse? siteAResponse = await siteAReader
            .GetFromJsonAsync<BeaconDisclosureAuditEndpoints.DisclosureAuditResponse>(
                $"/api/v1/beacon/studies/{studyId}/consent-disclosures/audit",
                SnakeCaseJson,
                ct);
        siteAResponse.Should().NotBeNull();
        siteAResponse!.Items.Should().ContainSingle();
        siteAResponse.Items[0].SiteKey.Should().Be(siteA.Value);

        // 2. Site A staff explicitly querying ?siteKey=siteB receives empty masked list
        BeaconDisclosureAuditEndpoints.DisclosureAuditResponse? crossSiteResponse = await siteAReader
            .GetFromJsonAsync<BeaconDisclosureAuditEndpoints.DisclosureAuditResponse>(
                $"/api/v1/beacon/studies/{studyId}/consent-disclosures/audit?siteKey={siteB}",
                SnakeCaseJson,
                ct);
        crossSiteResponse.Should().NotBeNull();
        crossSiteResponse!.Items.Should().BeEmpty();

        // 3. Canonical governance roles (and aliases) without site assignments see both Site A and Site B within tenantA
        string[] governanceRoles = ["auditor", "inspector", "regulatory_inspector", "sysadmin", "Auditor", "System Administrator"];
        foreach (string role in governanceRoles)
        {
            string actor = $"gov-{role.ToLowerInvariant().Replace(' ', '-')}";
            GrantCapabilities(tenantA, actor, "beacon.consent.read");
            using HttpClient govClient = _factory.CreateSignedClient(new GatewayIdentity(
                UserId: actor,
                Roles: [role],
                SiteIds: [],
                TenantId: tenantA.ToString(),
                StudyIds: []));

            BeaconDisclosureAuditEndpoints.DisclosureAuditResponse? govResp = await govClient
                .GetFromJsonAsync<BeaconDisclosureAuditEndpoints.DisclosureAuditResponse>(
                    $"/api/v1/beacon/studies/{studyId}/consent-disclosures/audit",
                    SnakeCaseJson,
                    ct);
            govResp.Should().NotBeNull();
            govResp!.Items.Should().HaveCount(2, $"governance role '{role}' must observe all tenant study disclosure records");
        }

        // 4. Cross-tenant governance auditor receives zero records
        GrantCapabilities(tenantB, "gov-tenant-b", "beacon.consent.read");
        using HttpClient crossTenantGov = _factory.CreateSignedClient(new GatewayIdentity(
            UserId: "gov-tenant-b",
            Roles: ["regulatory_inspector"],
            SiteIds: [],
            TenantId: tenantB.ToString(),
            StudyIds: []));

        BeaconDisclosureAuditEndpoints.DisclosureAuditResponse? crossTenantResp = await crossTenantGov
            .GetFromJsonAsync<BeaconDisclosureAuditEndpoints.DisclosureAuditResponse>(
                $"/api/v1/beacon/studies/{studyId}/consent-disclosures/audit",
                SnakeCaseJson,
                ct);
        crossTenantResp.Should().NotBeNull();
        crossTenantResp!.Items.Should().BeEmpty();
    }

    private static async Task<ConsentDisclosureAuditRecord> PostEvaluateAsync(
        HttpClient client,
        ClinicalStudyId studyId,
        Guid participantKey,
        Guid? siteKey,
        CancellationToken ct)
    {
        HttpResponseMessage resp = await client.PostAsJsonAsync(
            $"/api/v1/beacon/studies/{studyId}/consent-disclosures/evaluate",
            BuildRequest(participantKey, siteKey),
            SnakeCaseJson,
            ct);
        string raw = await resp.Content.ReadAsStringAsync(ct);
        resp.StatusCode.Should().Be(HttpStatusCode.OK, $"evaluate failed with body: {raw}");
        ConsentDisclosureAuditRecord? parsed = JsonSerializer.Deserialize<ConsentDisclosureAuditRecord>(raw, SnakeCaseJson);
        parsed.Should().NotBeNull();
        return parsed!;
    }

    private static BeaconDisclosureAuditEndpoints.EvaluateConsentDisclosureRequest BuildRequest(Guid participantKey, Guid? siteKey) =>
        new(
            ParticipantKey: participantKey,
            SiteKey: siteKey,
            RecipientId: "org:central-lab",
            PolicyId: "POL-CONSENT-01",
            PolicyVersion: "2.0",
            PurposeOfUse: "ClinicalTrialSafetyMonitoring",
            ReasonForChange: "Evaluated disclosure request",
            DataCategories: ["Demographics", "LabResults"],
            DelegatedClientId: "client:beacon-staff");

    private void GrantCapabilities(ClinicalTenantId tenantId, string actorId, params string[] capabilities)
    {
        using IServiceScope scope = _factory.Services.CreateScope();
        IGxPAuthorityStore store = scope.ServiceProvider.GetRequiredService<IGxPAuthorityStore>();
        foreach (string capability in capabilities)
        {
            store.Grant(tenantId, actorId, capability);
        }
    }

    private async Task<Guid> SeedActiveConsentAsync(
        ClinicalTenantId tenantId,
        ClinicalStudyId studyId,
        ClinicalSiteId siteId,
        ClinicalParticipantId participantId,
        CancellationToken ct)
    {
        using IServiceScope scope = _factory.Services.CreateScope();
        BeaconDbContext db = scope.ServiceProvider.GetRequiredService<BeaconDbContext>();
        Guid id = Guid.CreateVersion7();
        db.ConsentRecords.Add(new BeaconConsentRecord
        {
            Id = id,
            TenantId = tenantId,
            StudyKey = studyId,
            SiteKey = siteId,
            ParticipantKey = participantId,
            TemplateCode = "ICF-MAIN",
            ConsentRevision = "v1.0",
            Locale = "en-US",
            ComprehensionScore = 100,
            LivenessMode = "camera",
            LivenessTokenHash = "hash-test",
            DocumentDigestSha256 = SampleDigest,
            SignatureReceiptId = Guid.CreateVersion7().ToString("D"),
            AuditBlockHash = "block-test",
            Status = "Active",
            SignedAtUtc = FixedNow,
            CreatedAt = FixedNow.UtcDateTime,
            CreatedBy = "seed-actor",
            ReasonForChange = "Seed active consent",
            VersionIndex = 1,
        });
        await db.SaveChangesAsync(ct);
        return id;
    }

    private static WebApplicationFactory<Cadence.Platform.Host.Program> CreatePlatformHostFactory() =>
        new WebApplicationFactory<Cadence.Platform.Host.Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development")
                .UseTestPlatformHostSettings()
                .UseTestBiometricLivenessKey()
                .UseTestBeaconComprehensionKey();
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["PlatformHost:EnableKernelPersistence"] = "false",
                    ["ConnectionStrings:cadence"] = TestHostSettings.PostgresConnectionString,
                    ["GATEWAY_SECRET"] = TestSecurityContext.GatewaySecret,
                    ["AUDIT_LOG_SECRET_KEY"] = TestSecurityContext.AuditLogSecretKey,
                    ["Security:GatewaySecret"] = TestSecurityContext.GatewaySecret,
                    ["Security:AuditLogSecretKey"] = TestSecurityContext.AuditLogSecretKey,
                    ["BEACON_EDGE_INTERNAL_KEY"] = TestSecurityContext.BeaconEdgeInternalKey,
                });
            });
            builder.ConfigureTestServices(services =>
            {
                string dbName = $"beacon-disclosure-audit-{Guid.NewGuid():N}";
                services.RemoveAll<DbContextOptions<AssureDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<AssureDbContext>>();
                services.AddDbContext<AssureDbContext>(o =>
                {
                    o.UseInMemoryDatabase($"{dbName}-assure");
                    o.ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning));
                });
                services.RemoveAll<DbContextOptions<CoreAuditDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<CoreAuditDbContext>>();
                services.AddDbContext<CoreAuditDbContext>(o =>
                {
                    o.UseInMemoryDatabase($"{dbName}-core");
                    o.ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning));
                });
                services.RemoveAll<DbContextOptions<CoreSignatureTokenDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<CoreSignatureTokenDbContext>>();
                services.AddDbContext<CoreSignatureTokenDbContext>(o =>
                {
                    o.UseInMemoryDatabase($"{dbName}-core-sig");
                    o.ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning));
                });
                services.RemoveAll<DbContextOptions<BeaconDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<BeaconDbContext>>();
                services.AddDbContext<BeaconDbContext>(o =>
                {
                    o.UseInMemoryDatabase($"{dbName}-beacon");
                    o.ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning));
                });
            });
        });
}
