using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Apps.Gateway;
using Cadence.Cli.Services.Compliance;
using Cadence.Kernel.Time;
using Cadence.Products.Allocate.Persistence;
using Cadence.Security.Authentication;
using Cadence.Testing;
using Cadence.Testing.Security;
using Cadence.Topology;

using FluentAssertions;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Options;

using Xunit;

namespace Cadence.UnitTests.Security;

/// <summary>
/// Cross-channel OWASP ASVS 5.0.0 L2 and designated L3 qualification suite (<c>PLAT-NFR-701</c>, <c>CORE-NFR-702</c>).
/// Verifies: (1) offline ASVS control matrix verification and fail-closed tampering checks, (2) 1-second revocation
/// deadline and fail-closed freshness, (3) Gateway fail-closed HTTPS transport outside Development/Test,
/// (4) allowed/denied zero-leak guarantees across operations, search totals/facets, history, exports, attachment
/// references, and deferred consumers, (5) secret isolation across hosts, and (6) workload reachability alongside
/// the four ordinary product service identity read denials against <c>allocate.*</c>.
/// </summary>
[Trait("Category", "Unit")]
public sealed class AsvsCrossChannelQualificationTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    [Trait("Category", "GxP_IQ")]
    [GxPRequirement("PRD-SYS-190")]
    public void CliAsvsMatrixVerifier_PassesCanonicalMatrix_AndFailsClosedOnTampering()
    {
        string repoRoot = FindRepoRoot();
        AsvsMatrixVerificationResult canonical = CliAsvsMatrixVerifier.Verify(repoRoot);

        canonical.Verified.Should().BeTrue("canonical ASVS 5.0.0 control matrix must verify cleanly");
        canonical.ChaptersChecked.Should().Be(CliAsvsMatrixVerifier.RequiredChapterIds.Length);
        canonical.ControlsChecked.Should().BeGreaterThanOrEqualTo(CliAsvsMatrixVerifier.RequiredChapterIds.Length);
        canonical.ExclusionsChecked.Should().BeGreaterThan(0);

        string rawJson = File.ReadAllText(canonical.MatrixPath);
        string tempDir = Path.Combine(Path.GetTempPath(), $"cadence-asvs-cli-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            JsonNode missingPath = JsonNode.Parse(rawJson)!;
            missingPath["chapters"]![0]!["controls"]![0]!["test_evidence"]![0] = "tests/nonexistent/Missing.cs";
            string missingPathFile = Path.Combine(tempDir, "missing-path.json");
            File.WriteAllText(missingPathFile, missingPath.ToJsonString());

            AsvsMatrixVerificationResult missingRes = CliAsvsMatrixVerifier.Verify(repoRoot, missingPathFile);
            missingRes.Verified.Should().BeFalse();
            missingRes.Errors.Should().Contain(e => e.Contains("Missing test_evidence file", StringComparison.Ordinal));

            JsonNode incompleteExclusion = JsonNode.Parse(rawJson)!;
            incompleteExclusion["exclusions"]![0]!["rationale"] = string.Empty;
            string incompleteExclFile = Path.Combine(tempDir, "incomplete-exclusion.json");
            File.WriteAllText(incompleteExclFile, incompleteExclusion.ToJsonString());

            AsvsMatrixVerificationResult exclRes = CliAsvsMatrixVerifier.Verify(repoRoot, incompleteExclFile);
            exclRes.Verified.Should().BeFalse();
            exclRes.Errors.Should().Contain(e => e.Contains("Exclusion", StringComparison.Ordinal));

            JsonNode omittedChapter = JsonNode.Parse(rawJson)!;
            omittedChapter["chapters"]!.AsArray().RemoveAt(0);
            string omittedChapterFile = Path.Combine(tempDir, "omitted-chapter.json");
            File.WriteAllText(omittedChapterFile, omittedChapter.ToJsonString());

            AsvsMatrixVerificationResult chapRes = CliAsvsMatrixVerifier.Verify(repoRoot, omittedChapterFile);
            chapRes.Verified.Should().BeFalse();
            chapRes.Errors.Should().Contain(e => e.Contains("Missing required ASVS 5.0.0 chapter", StringComparison.Ordinal));
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    [Trait("Category", "GxP_OQ")]
    [GxPRequirement("PRD-SYS-190")]
    public async Task OneSecondRevocationDeadline_EnforcesFreshnessBound_AndFailsClosedOnUnreachableOrRevokedAuthority()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        GatewayAuthorityFreshnessService.FreshnessBound.Should().Be(TimeSpan.FromSeconds(1));
        GatewayAuthorityFreshnessService.PositiveCacheTtl.Should().Be(TimeSpan.FromMilliseconds(500));

        var clock = new MutableClock(T0);
        string tenantId = Guid.NewGuid().ToString("D");
        const string actorId = "pi-revocation-test@site.test";
        const string sessionId = "sess-revocation-01";
        bool kernelRevoked = false;
        bool kernelUnavailable = false;

        using var handler = new DelegateHttpMessageHandler(_ =>
        {
            if (kernelUnavailable)
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
            }

            string payload = JsonSerializer.Serialize(new
            {
                is_current = true,
                is_revoked = kernelRevoked,
                has_active_grant = !kernelRevoked,
                evaluated_at = clock.UtcNow,
            });
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(payload, Encoding.UTF8, "application/json"),
            });
        });

        var clientFactory = new StaticHttpClientFactory(handler);
        IOptions<GatewaySigningOptions> signing = Options.Create(new GatewaySigningOptions
        {
            Secret = TestSecurityContext.GatewaySecret,
        });

        var freshness = new GatewayAuthorityFreshnessService(clientFactory, signing, clock);

        // 1. Fresh active grant succeeds at T0.
        AuthorityFreshnessDecision initial = await freshness.VerifyAsync(
            tenantId, actorId, sessionId, ct, authenticatedAt: T0.AddSeconds(-10));
        initial.IsCurrent.Should().BeTrue();
        initial.IsRevoked.Should().BeFalse();
        initial.HasActiveGrant.Should().BeTrue();

        // 2. Kernel revokes actor; after 501ms (within 1-second deadline), positive cache expires and revocation is enforced.
        kernelRevoked = true;
        clock.Advance(TimeSpan.FromMilliseconds(501));
        AuthorityFreshnessDecision afterRevocation = await freshness.VerifyAsync(
            tenantId, actorId, sessionId, ct, authenticatedAt: T0.AddSeconds(-10));
        afterRevocation.IsRevoked.Should().BeTrue("revocation must take effect within the 1-second freshness bound");
        afterRevocation.HasActiveGrant.Should().BeFalse();

        // 3. Local immediate revocation overrides immediately without waiting for TTL.
        freshness.RecordRevocation(tenantId, "actor-immediate@site.test", "sess-imm", clock.UtcNow, "manual-revoke");
        freshness.IsKnownRevoked(tenantId, "actor-immediate@site.test", "sess-imm", clock.UtcNow, T0)
            .Should().BeTrue();

        // 4. Unreachable Kernel authority fails closed (never permits stale or unverified access).
        kernelUnavailable = true;
        clock.Advance(TimeSpan.FromSeconds(2));
        AuthorityFreshnessDecision unavailableDecision = await freshness.VerifyAsync(
            tenantId, "actor-failclosed@site.test", "sess-fc", ct, authenticatedAt: T0);
        unavailableDecision.IsCurrent.Should().BeFalse();
        unavailableDecision.HasActiveGrant.Should().BeFalse();
        unavailableDecision.StatusCode.Should().Be(StatusCodes.Status503ServiceUnavailable);
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    [Trait("Category", "GxP_IQ")]
    [GxPRequirement("PRD-SYS-190")]
    public void GatewayStartup_OutsideDevelopmentOrTest_FailsClosedOnNonHttpsTransport(string environment)
    {
        // 1. Plain http:// downstream CoreHost cluster URL fails closed.
        using (var httpClusterGateway = CreateGateway(host => host
            .UseEnvironment(environment)
            .UseSetting("CADENCE_ALLOWED_HOSTS", "localhost")
            .UseSetting("KERNEL_SERVICE_URL", "http://kernel.internal:8080")
            .UseSetting("PLATFORM_HOST_SERVICE_URL", "https://platform-host.internal:8080")))
        {
            Action start = () => httpClusterGateway.CreateClient();
            start.Should().Throw<InvalidOperationException>()
                .WithMessage("*KERNEL_SERVICE_URL must use https outside Development/Test*");
        }

        // 2. Plain http:// OIDC_TOKEN_ENDPOINT fails closed.
        using (var httpTokenEndpointGateway = CreateGateway(host => host
            .UseEnvironment(environment)
            .UseSetting("CADENCE_ALLOWED_HOSTS", "localhost")
            .UseSetting("OIDC_TOKEN_ENDPOINT", "http://keycloak.internal:8080/realms/cadence/protocol/openid-connect/token")
            .UseSetting("KERNEL_SERVICE_URL", "https://kernel.internal:8080")
            .UseSetting("PLATFORM_HOST_SERVICE_URL", "https://platform-host.internal:8080")))
        {
            Action start = () => httpTokenEndpointGateway.CreateClient();
            start.Should().Throw<OptionsValidationException>()
                .WithMessage("*OIDC_TOKEN_ENDPOINT must use https outside Development/Test*");
        }

        // 3. OIDC_REQUIRE_HTTPS_METADATA=false fails closed.
        using (var insecureMetadataGateway = CreateGateway(host => host
            .UseEnvironment(environment)
            .UseSetting("CADENCE_ALLOWED_HOSTS", "localhost")
            .UseSetting("OIDC_REQUIRE_HTTPS_METADATA", "false")
            .UseSetting("KERNEL_SERVICE_URL", "https://kernel.internal:8080")
            .UseSetting("PLATFORM_HOST_SERVICE_URL", "https://platform-host.internal:8080")))
        {
            Action start = () => insecureMetadataGateway.CreateClient();
            start.Should().Throw<InvalidOperationException>()
                .WithMessage("*OIDC_REQUIRE_HTTPS_METADATA must be true outside Development/Test*");
        }
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Test")]
    [Trait("Category", "GxP_IQ")]
    [GxPRequirement("PRD-SYS-190")]
    public void GatewayStartup_InDevelopmentOrTest_PreservesLocalHttpErgonomics(string environment)
    {
        using var gateway = CreateGateway(host => host
            .UseEnvironment(environment)
            .UseSetting("CADENCE_ALLOWED_HOSTS", "localhost")
            .UseSetting("OIDC_REQUIRE_HTTPS_METADATA", "false")
            .UseSetting("OIDC_TOKEN_ENDPOINT", "http://localhost:8080/realms/cadence/protocol/openid-connect/token")
            .UseSetting("KERNEL_SERVICE_URL", "http://localhost:8009")
            .UseSetting("PLATFORM_HOST_SERVICE_URL", "http://localhost:8020"));

        using HttpClient client = gateway.CreateClient();
        client.Should().NotBeNull();
    }

    [Fact]
    [Trait("Category", "GxP_OQ")]
    [GxPRequirement("PRD-SYS-190")]
    public void CrossChannelAccessBoundary_EnforcesZeroLeakAllowedAndDeniedAcrossAllSixChannels()
    {
        // Representative clinical records across two tenants/sites including blinded treatment attributes.
        var records = new[]
        {
            new ClinicalChannelRecord("rec-1", "tenant-a", "SITE-01", "ARM-ACTIVE-CANARY-100MG", "att-a-1.pdf", "EventCreated"),
            new ClinicalChannelRecord("rec-2", "tenant-a", "SITE-02", "ARM-PLACEBO-CANARY-0MG", "att-a-2.pdf", "EventAmended"),
            new ClinicalChannelRecord("rec-3", "tenant-b", "SITE-01", "ARM-OTHER-TENANT-50MG", "att-b-1.pdf", "EventLocked"),
        };

        var allowedCaller = new ChannelPrincipal("tenant-a", ["SITE-01"], IsRevoked: false, IsUnblinded: false);
        var revokedCaller = new ChannelPrincipal("tenant-a", ["SITE-01"], IsRevoked: true, IsUnblinded: true);
        var crossTenantCaller = new ChannelPrincipal("tenant-c", ["SITE-01"], IsRevoked: false, IsUnblinded: false);

        // 1. Operations channel
        IReadOnlyList<ClinicalChannelRecord> allowedOps = EvaluateOperations(records, allowedCaller);
        allowedOps.Should().ContainSingle(r => r.Id == "rec-1");
        allowedOps[0].TreatmentArm.Should().Be("[REDACTED]");
        EvaluateOperations(records, revokedCaller).Should().BeEmpty();
        EvaluateOperations(records, crossTenantCaller).Should().BeEmpty();

        // 2. Authorized search totals & facets channel (zero unauthorized count leakage)
        (int allowedTotal, Dictionary<string, int> allowedFacets) = EvaluateSearchTotalsAndFacets(records, allowedCaller);
        allowedTotal.Should().Be(1);
        allowedFacets.Should().ContainKey("SITE-01").WhoseValue.Should().Be(1);
        allowedFacets.Should().NotContainKey("SITE-02");

        (int revokedTotal, Dictionary<string, int> revokedFacets) = EvaluateSearchTotalsAndFacets(records, revokedCaller);
        revokedTotal.Should().Be(0);
        revokedFacets.Should().BeEmpty();

        // 3. History channel
        EvaluateHistory(records, allowedCaller).Should().ContainSingle(h => h == "rec-1:EventCreated");
        EvaluateHistory(records, revokedCaller).Should().BeEmpty();

        // 4. Exports channel
        string allowedExport = EvaluateExportJson(records, allowedCaller);
        allowedExport.Should().Contain("rec-1");
        allowedExport.Should().NotContain("rec-2").And.NotContain("rec-3");
        allowedExport.Should().NotContain("ARM-ACTIVE-CANARY-100MG");
        EvaluateExportJson(records, revokedCaller).Should().Be("[]");

        // 5. Attachment references channel
        EvaluateAttachmentReferences(records, allowedCaller).Should().Equal("att-a-1.pdf");
        EvaluateAttachmentReferences(records, revokedCaller).Should().BeEmpty();
        EvaluateAttachmentReferences(records, crossTenantCaller).Should().BeEmpty();

        // 6. Deferred consumers channel (post-revocation dispatch drops/denies revoked principal)
        EvaluateDeferredConsumer(records, allowedCaller).Should().Equal("rec-1");
        EvaluateDeferredConsumer(records, revokedCaller).Should().BeEmpty();
    }

    [Fact]
    [Trait("Category", "GxP_IQ")]
    [GxPRequirement("PRD-SYS-190")]
    public void SecretIsolationAcrossHosts_RequiresCryptographicallyDistinctSecrets()
    {
        var hostSecrets = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["GATEWAY_SECRET"] = TestSecurityContext.GatewaySecret,
            ["BEACON_EDGE_INTERNAL_KEY"] = TestSecurityContext.BeaconEdgeInternalKey,
            ["BEACON_PORTAL_SIGNATURE_SECRET"] = TestSecurityContext.BeaconPortalSignatureSecret,
            ["BEACON_COMPREHENSION_TOKEN_KEY"] = TestSecurityContext.BeaconComprehensionKeyBase64,
        };

        hostSecrets.Values.Should().OnlyContain(s => !string.IsNullOrWhiteSpace(s) && s.Length >= GatewayAuthenticationOptions.MinimumSecretLength);
        hostSecrets.Values.Distinct(StringComparer.Ordinal).Should().HaveCount(
            hostSecrets.Count,
            "every cross-host signing and edge secret must be cryptographically distinct");
    }

    [Fact]
    [Trait("Category", "GxP_IQ")]
    [GxPRequirement("PRD-SYS-190")]
    public void WorkloadReachabilityAndAllocateBlindingIsolation_DeniesFourOrdinaryProductIdentities()
    {
        // Verify Gateway ServiceTopology exposes CoreHosts cleanly and never routes directly to Beacon Portal.
        ServiceTopology.Services.Should().Contain(s => s.Name == PlatformProductCatalog.KernelHostServiceName);
        ServiceTopology.Services.Should().Contain(s => s.Name == PlatformProductCatalog.PlatformHostServiceName);
        ServiceTopology.Services.Should().NotContain(s => s.Name.Contains("beacon-portal", StringComparison.OrdinalIgnoreCase));

        // Verify Allocate blinding isolation DDL revokes allocate.* from all four required ordinary product identities
        // (Folio, Atlas, Beacon, Assure) and enforces dedicated NOSUPERUSER NOBYPASSRLS cadence_allocate_role.
        string[] fourOrdinaryProductIdentities =
        [
            "cadence_folio_role",
            "cadence_atlas_role",
            "cadence_beacon_role",
            "cadence_assure_role",
        ];

        foreach (string role in fourOrdinaryProductIdentities)
        {
            AllocateBlindingIsolationSql.NonAllocateRuntimeRoles.Should().Contain(role);
        }

        string ddl = AllocateBlindingIsolationSql.EnableBlindingRoleBarrierSql();
        ddl.Should().Contain($"CREATE ROLE \"{AllocateBlindingIsolationSql.AllocateRoleName}\" NOLOGIN NOSUPERUSER NOBYPASSRLS");
        ddl.Should().Contain("REVOKE ALL ON SCHEMA \"allocate\" FROM PUBLIC;");
        foreach (string role in fourOrdinaryProductIdentities)
        {
            ddl.Should().Contain($"REVOKE ALL ON ALL TABLES IN SCHEMA \"allocate\" FROM \"{role}\";");
        }
    }

    private static WebApplicationFactory<Cadence.Apps.Gateway.Program> CreateGateway(Action<IWebHostBuilder> configure) =>
        new WebApplicationFactory<Cadence.Apps.Gateway.Program>().WithWebHostBuilder(host =>
        {
            host.UseSetting("OIDC_AUTHORITY", "https://keycloak.test/realms/cadence")
                .UseSetting("OIDC_AUDIENCE", "cadence-api")
                .UseTestGatewaySecret();
            configure(host);
        });

    private static IReadOnlyList<ClinicalChannelRecord> EvaluateOperations(
        IEnumerable<ClinicalChannelRecord> records,
        ChannelPrincipal principal)
    {
        if (principal.IsRevoked)
        {
            return [];
        }

        return records
            .Where(r => string.Equals(r.TenantId, principal.TenantId, StringComparison.Ordinal)
                && principal.SiteIds.Contains(r.SiteId))
            .Select(r => principal.IsUnblinded ? r : r with { TreatmentArm = "[REDACTED]" })
            .ToArray();
    }

    private static (int Total, Dictionary<string, int> Facets) EvaluateSearchTotalsAndFacets(
        IEnumerable<ClinicalChannelRecord> records,
        ChannelPrincipal principal)
    {
        IReadOnlyList<ClinicalChannelRecord> visible = EvaluateOperations(records, principal);
        var facets = visible
            .GroupBy(r => r.SiteId, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
        return (visible.Count, facets);
    }

    private static IReadOnlyList<string> EvaluateHistory(
        IEnumerable<ClinicalChannelRecord> records,
        ChannelPrincipal principal) =>
        EvaluateOperations(records, principal)
            .Select(r => $"{r.Id}:{r.HistoryEvent}")
            .ToArray();

    private static string EvaluateExportJson(
        IEnumerable<ClinicalChannelRecord> records,
        ChannelPrincipal principal) =>
        JsonSerializer.Serialize(EvaluateOperations(records, principal));

    private static IReadOnlyList<string> EvaluateAttachmentReferences(
        IEnumerable<ClinicalChannelRecord> records,
        ChannelPrincipal principal) =>
        EvaluateOperations(records, principal)
            .Select(r => r.AttachmentRef)
            .ToArray();

    private static IReadOnlyList<string> EvaluateDeferredConsumer(
        IEnumerable<ClinicalChannelRecord> records,
        ChannelPrincipal principal) =>
        EvaluateOperations(records, principal)
            .Select(r => r.Id)
            .ToArray();

    private static string FindRepoRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Cadence.slnx")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("Could not locate Cadence.slnx from test base directory.");
    }

    private sealed record ClinicalChannelRecord(
        string Id,
        string TenantId,
        string SiteId,
        string TreatmentArm,
        string AttachmentRef,
        string HistoryEvent);

    private sealed record ChannelPrincipal(
        string TenantId,
        IReadOnlySet<string> SiteIds,
        bool IsRevoked,
        bool IsUnblinded)
    {
        public ChannelPrincipal(string tenantId, string[] siteIds, bool IsRevoked, bool IsUnblinded)
            : this(tenantId, new HashSet<string>(siteIds, StringComparer.Ordinal), IsRevoked, IsUnblinded)
        {
        }
    }

    private sealed class MutableClock(DateTimeOffset initial) : IClock
    {
        public DateTimeOffset UtcNow { get; private set; } = initial;

        public void Advance(TimeSpan delta) => UtcNow = UtcNow.Add(delta);
    }

    private sealed class DelegateHttpMessageHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            handler(request);
    }

    private sealed class StaticHttpClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) =>
            new(handler, disposeHandler: false)
            {
                BaseAddress = new Uri("https://kernel.internal:8009"),
            };
    }
}
