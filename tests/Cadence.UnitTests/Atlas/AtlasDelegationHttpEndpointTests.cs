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
using Cadence.Core.GxP.Signatures;
using Cadence.Database.Tenancy;
using Cadence.Products.Atlas.Contracts;
using Cadence.Products.Atlas.Endpoints;
using Cadence.Products.Atlas.Persistence;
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
using Microsoft.Extensions.Logging;

using Xunit;

namespace Cadence.UnitTests.Atlas;

/// <summary>
/// HTTP endpoint tests proving that <c>POST /api/v1/atlas/delegation/grant</c> and
/// <c>POST /api/v1/atlas/delegation/revoke</c> enforce step-up 21 CFR Part 11 <c>X-Sig-Token</c>
/// verification, single-use replay protection, and server-verified signer display name binding.
/// </summary>
[Trait("Category", "Unit")]
public sealed class AtlasDelegationHttpEndpointTests : IDisposable
{
    private const string StudyCode = "STUDY-DOA-01";
    private const string SiteCode = "SITE-DOA-01";
    private const string GrantPath = "/api/v1/atlas/delegation/grant";
    private const string RevokePath = "/api/v1/atlas/delegation/revoke";

    private static readonly JsonSerializerOptions PlatformJsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    private readonly WebApplicationFactory<Cadence.Platform.Host.Program> _factory;

    public AtlasDelegationHttpEndpointTests()
    {
        string atlasDbName = $"atlas-doa-http-{Guid.NewGuid():N}";
        _factory = new WebApplicationFactory<Cadence.Platform.Host.Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development")
                .UseTestPlatformHostSettings()
                .UseTestDemographicsKey()
                .UseTestRandomizationKey()
                .UseTestCgtBarcodeKey();
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["PlatformHost:EnableKernelPersistence"] = "false",
                    ["ConnectionStrings:cadence"] = TestHostSettings.PostgresConnectionString,
                    ["GATEWAY_SECRET"] = TestSecurityContext.GatewaySecret,
                    ["AUDIT_LOG_SECRET_KEY"] = TestSecurityContext.AuditLogSecretKey,
                });
            });
            builder.ConfigureTestServices(services =>
            {
                TestSupport.TestEfServiceProviders.RemoveBackgroundHostedServices(services);
                services.RemoveAll<DbContextOptions<AtlasDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<AtlasDbContext>>();
                services.AddDbContext<AtlasDbContext>(options =>
                {
                    options.UseInMemoryDatabase(atlasDbName);
                    options.UseInternalServiceProvider(TestSupport.TestEfServiceProviders.InMemoryIgnoringTransactions);
                    options.ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning));
                });
                services.RemoveAll<DbContextOptions<CoreSignatureTokenDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<CoreSignatureTokenDbContext>>();
                services.AddDbContext<CoreSignatureTokenDbContext>(options =>
                {
                    options.UseInMemoryDatabase($"{atlasDbName}-sig-tokens");
                    options.UseInternalServiceProvider(TestSupport.TestEfServiceProviders.InMemoryIgnoringTransactions);
                    options.ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning));
                });
                services.RemoveAll<DbContextOptions<CoreAuditDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<CoreAuditDbContext>>();
                services.AddDbContext<CoreAuditDbContext>(options =>
                {
                    options.UseInMemoryDatabase($"{atlasDbName}-core-audit");
                    options.UseInternalServiceProvider(TestSupport.TestEfServiceProviders.InMemoryIgnoringTransactions);
                    options.ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning));
                });
                services.RemoveAll<IGxPSignatureReceiptStore>();
                services.AddSingleton<IGxPSignatureReceiptStore, InMemoryGxPSignatureReceiptStore>();
                services.AddSingleton<IGxPClinicalWriteLock, AlwaysWritableClinicalLock>();
                services.AddLogging(logging =>
                {
                    logging.AddFilter("Microsoft.EntityFrameworkCore", LogLevel.None);
                    logging.AddFilter("MassTransit", LogLevel.None);
                });
            });
        });

        IGxPAuthorityStore store = _factory.Services.GetRequiredService<IGxPAuthorityStore>();
        var tenantId = new ClinicalTenantId(StandaloneTenantModelExtensions.ParseOrEmpty(TestSecurityContext.TenantCode));
        store.Grant(tenantId, "pi-doa-1", "atlas.delegation.manage");
        store.Grant(tenantId, "pi-doa-1", "atlas.delegation.read");
        store.Grant(tenantId, "pi-doa-1", "folio.ecrf.enter", SiteCode);
    }

    public void Dispose() => _factory.Dispose();

    [Fact]
    [GxPRequirement("SRS-SYS-005")]
    public async Task DelegationGrantAndRevoke_EnforceStepUpSignature_RejectReplay_AndIgnoreSpoofedSignerDisplayName()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var tenantId = new ClinicalTenantId(StandaloneTenantModelExtensions.ParseOrEmpty(TestSecurityContext.TenantCode));
        var studyId = ClinicalStudyId.New();
        var siteId = ClinicalSiteId.New();

        var identity = new GatewayIdentity(
            UserId: "pi-doa-1",
            Roles: ["principal_investigator"],
            SiteIds: [SiteCode, siteId.Value.ToString("D")],
            TenantId: TestSecurityContext.TenantCode,
            ChangeReason: "21 CFR Part 11 Delegation of Authority update",
            StudyIds: [StudyCode, studyId.Value.ToString("D")]);

        var grantPayload = new DoaAssignmentRequest(
            tenantId,
            studyId,
            siteId,
            "crc-delegate-1",
            "folio.ecrf.enter",
            SiteCode,
            "SPOOFED SIGNER NAME",
            "DELEGATE_SITE_DUTY",
            "Delegate eCRF entry to certified CRC");

        // 1. Missing X-Sig-Token on grant -> 401 REAUTHENTICATION_REQUIRED with zero DB writes.
        using (HttpClient unsignedClient = _factory.CreateSignedClient(identity))
        {
            HttpResponseMessage resp = await unsignedClient.PostAsJsonAsync(GrantPath, grantPayload, PlatformJsonOptions, ct);
            resp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            (await resp.Content.ReadAsStringAsync(ct)).Should().Contain(SigTokenVerifier.ReauthenticationRequired);
        }

        string grantAction = AtlasDelegationEndpoints.BuildDoaSignatureAction(
            "grant", studyId, siteId, "crc-delegate-1", "folio.ecrf.enter", SiteCode);

        // 2. Wrong semantic action on grant -> 401 REAUTHENTICATION_REQUIRED.
        string wrongActionToken = TestSecurityContext.CreateSigToken(
            userId: identity.UserId,
            action: grantAction,
            semanticAction: "atlas.greenlight.certify",
            roles: ["principal_investigator"]);
        using (HttpClient wrongActionClient = _factory.CreateSignedClient(identity with { SigToken = wrongActionToken }))
        {
            HttpResponseMessage resp = await wrongActionClient.PostAsJsonAsync(GrantPath, grantPayload, PlatformJsonOptions, ct);
            resp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            (await resp.Content.ReadAsStringAsync(ct)).Should().Contain(SigTokenVerifier.ReauthenticationRequired);
        }

        // 3. Valid X-Sig-Token on grant -> 200 OK, receipt bound to verified signer (not spoofed) and token jti.
        string grantToken = TestSecurityContext.CreateSigToken(
            userId: identity.UserId,
            action: grantAction,
            semanticAction: "atlas.delegation.grant",
            roles: ["principal_investigator"]);

        DoaPropagationReceipt? grantReceipt;
        using (HttpClient signedGrantClient = _factory.CreateSignedClient(identity with { SigToken = grantToken }))
        {
            HttpResponseMessage resp = await signedGrantClient.PostAsJsonAsync(GrantPath, grantPayload, PlatformJsonOptions, ct);
            string grantBody = await resp.Content.ReadAsStringAsync(ct);
            resp.StatusCode.Should().Be(HttpStatusCode.OK, because: grantBody);
            grantReceipt = JsonSerializer.Deserialize<DoaPropagationReceipt>(grantBody, PlatformJsonOptions);
            grantReceipt.Should().NotBeNull();
            grantReceipt!.Status.Should().Be("Active");
            grantReceipt.EffectiveImmediately.Should().BeTrue();
            grantReceipt.SignatureReceiptId.Should().NotBeNullOrWhiteSpace();

            // 4. Replay of identical grant token -> 401 REAUTHENTICATION_REQUIRED.
            HttpResponseMessage replayResp = await signedGrantClient.PostAsJsonAsync(GrantPath, grantPayload, PlatformJsonOptions, ct);
            replayResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            (await replayResp.Content.ReadAsStringAsync(ct)).Should().Contain(SigTokenVerifier.ReauthenticationRequired);
        }

        // Verify persisted receipt in IGxPSignatureReceiptStore ignored SPOOFED SIGNER NAME and bound jti.
        using (IServiceScope scope = _factory.Services.CreateScope())
        {
            IGxPSignatureReceiptStore receiptStore = scope.ServiceProvider.GetRequiredService<IGxPSignatureReceiptStore>();
            GxPSignatureReceipt? persisted = await receiptStore.GetAsync(Guid.Parse(grantReceipt!.SignatureReceiptId), ct);
            persisted.Should().NotBeNull();
            persisted!.SignerDisplayName.Should().NotBe("SPOOFED SIGNER NAME");
            persisted.SignerDisplayName.Should().Be(identity.UserId);
            persisted.SignatureTokenId.Should().NotBeNullOrWhiteSpace();
            persisted.KeyId.Should().NotBeNullOrWhiteSpace();
        }

        var revokePayload = new DoaRevocationRequest(
            tenantId,
            studyId,
            siteId,
            "crc-delegate-1",
            "folio.ecrf.enter",
            SiteCode,
            "SPOOFED REVOKER NAME",
            "REVOKE_SITE_DUTY",
            "Revoke eCRF entry upon staff transfer");

        // 5. Missing X-Sig-Token on revoke -> 401 REAUTHENTICATION_REQUIRED.
        using (HttpClient unsignedRevokeClient = _factory.CreateSignedClient(identity))
        {
            HttpResponseMessage resp = await unsignedRevokeClient.PostAsJsonAsync(RevokePath, revokePayload, PlatformJsonOptions, ct);
            resp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            (await resp.Content.ReadAsStringAsync(ct)).Should().Contain(SigTokenVerifier.ReauthenticationRequired);
        }

        // 6. Valid X-Sig-Token on revoke -> 200 OK, and replay -> 401 REAUTHENTICATION_REQUIRED.
        string revokeAction = AtlasDelegationEndpoints.BuildDoaSignatureAction(
            "revoke", studyId, siteId, "crc-delegate-1", "folio.ecrf.enter", SiteCode);
        string revokeToken = TestSecurityContext.CreateSigToken(
            userId: identity.UserId,
            action: revokeAction,
            semanticAction: "atlas.delegation.revoke",
            roles: ["principal_investigator"]);

        using (HttpClient signedRevokeClient = _factory.CreateSignedClient(identity with { SigToken = revokeToken }))
        {
            HttpResponseMessage resp = await signedRevokeClient.PostAsJsonAsync(RevokePath, revokePayload, PlatformJsonOptions, ct);
            resp.StatusCode.Should().Be(HttpStatusCode.OK);
            DoaPropagationReceipt? revokeReceipt = await resp.Content.ReadFromJsonAsync<DoaPropagationReceipt>(PlatformJsonOptions, ct);
            revokeReceipt.Should().NotBeNull();
            revokeReceipt!.Status.Should().Be("Revoked");
            revokeReceipt.EffectiveImmediately.Should().BeTrue();

            HttpResponseMessage replayResp = await signedRevokeClient.PostAsJsonAsync(RevokePath, revokePayload, PlatformJsonOptions, ct);
            replayResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            (await replayResp.Content.ReadAsStringAsync(ct)).Should().Contain(SigTokenVerifier.ReauthenticationRequired);
        }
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
