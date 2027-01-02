using System;
using System.Collections.Generic;
using System.Data.Common;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Beacon.Edge.Contracts;
using Cadence.Beacon.Portal;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Persistence;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Time;
using Cadence.Database.Tenancy;
using Cadence.Kernel.Time;
using Cadence.Products.Beacon;
using Cadence.Products.Beacon.Contracts;
using Cadence.Products.Beacon.Persistence;
using Cadence.Security.Authentication;
using Cadence.Testing.Security;
using Cadence.TestSupport.Hosting;

using FluentAssertions;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Tokens;

namespace Cadence.Products.Beacon.IntegrationTests;

/// <summary>
/// Shared lightweight <see cref="SingleProductTestHost"/>, <see cref="BeaconPortalEntryPoint"/>,
/// OIDC/liveness token minting, and Postgres RLS helpers for Cadence Beacon integration tests.
/// </summary>
internal static class BeaconIntegrationHostSupport
{
    internal const string SampleDigest = "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855"; // pragma: allowlist secret
    internal const string TestOidcIssuer = "https://auth.cadence.test/realms/cadence";
    internal const string TestOidcSigningSecret = "cadence-test-participant-oidc-hs256-signing-key-0123456789"; // pragma: allowlist secret

    internal static readonly SymmetricSecurityKey TestOidcSigningKey =
        new(Encoding.UTF8.GetBytes(TestOidcSigningSecret));

    internal static readonly IReadOnlyDictionary<string, string> DefaultAnswerKey =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["q1"] = "voluntary",
            ["q2"] = "withdraw-anytime",
        };

    internal static readonly string ValidPngFrameBase64 = Convert.ToBase64String(
    [
        0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A,
        0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52,
        0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x01,
        0x08, 0x02, 0x00, 0x00, 0x00, 0x90, 0x77, 0x53,
    ]);

    internal static Task<SingleProductTestHost> StartInMemoryBeaconHostAsync(
        string dbPrefix,
        Action<SingleProductTestHostBuilder>? configureBuilder = null,
        Action<IServiceCollection>? configureServices = null,
        CancellationToken cancellationToken = default)
    {
        return SingleProductTestHost.StartAsync<BeaconModule>(
            builder =>
            {
                builder.Clock = SystemClock.Instance;
                builder.GxPClock = LiveGxPClock.Instance;
                builder.UseSetting("DemographicsEncryption:KeyBase64", TestSecurityContext.DemographicsKeyBase64);
                builder.UseSetting(BiometricLivenessOptions.ConfigurationKey, TestSecurityContext.BiometricLivenessKeyBase64);
                builder.UseSetting("BEACON_COMPREHENSION_TOKEN_KEY", TestSecurityContext.BeaconComprehensionKeyBase64);
                builder.UseSetting("BEACON_EDGE_INTERNAL_KEY", TestSecurityContext.BeaconEdgeInternalKey);
                builder.UseSetting("Security:GatewaySecret", TestSecurityContext.GatewaySecret);
                builder.UseSetting("Security:AuditLogSecretKey", TestSecurityContext.AuditLogSecretKey);

                configureBuilder?.Invoke(builder);

                builder.ConfigureServices(services =>
                {
                    ReplaceWithInMemory<CoreAuditDbContext>(services, $"{dbPrefix}-core-audit");
                    ReplaceWithInMemory<CoreSignatureTokenDbContext>(services, $"{dbPrefix}-core-sig");
                    ReplaceWithInMemory<BeaconDbContext>(services, $"{dbPrefix}-beacon");
                    services.Replace(ServiceDescriptor.Singleton<ISigTokenUseStore, ReplayCache>());
                    services.Replace(ServiceDescriptor.Singleton<IGxPClinicalWriteLock>(AlwaysWritableClinicalLock.Instance));
                    configureServices?.Invoke(services);
                });
            },
            cancellationToken);
    }

    internal static WebApplicationFactory<BeaconPortalEntryPoint> CreatePortalFactory(
        WebApplicationFactory<BeaconPortalEntryPoint> baseFactory,
        SingleProductTestHost backendHost,
        bool configureOidc = true,
        bool enableMediatedSigTokenStore = false) =>
        baseFactory.WithWebHostBuilder(builder =>
        {
            builder.UseTestBeaconPortalKeys();
            if (enableMediatedSigTokenStore)
            {
                builder.UseSetting(
                    "BeaconPortal:SigTokenStoreEndpoint",
                    $"http://localhost{BeaconInternalEdgeProtocol.SigTokenConsumePath}");
            }

            builder.ConfigureTestServices(services =>
            {
                if (configureOidc)
                {
                    services.Configure<BeaconPortalAuthOptions>(options =>
                    {
                        options.OidcValidIssuer = TestOidcIssuer;
                        options.OidcSigningKey = TestOidcSigningKey;
                        options.OidcAudience = BeaconPortalAuthOptions.DefaultOidcAudience;
                    });
                }

                services.AddHttpClient<BeaconInternalParticipantClient>()
                    .ConfigurePrimaryHttpMessageHandler(() => backendHost.Server.CreateHandler());
                if (enableMediatedSigTokenStore)
                {
                    services.AddHttpClient(MediatedSigTokenUseStore.HttpClientName)
                        .ConfigurePrimaryHttpMessageHandler(() => backendHost.Server.CreateHandler());
                }
            });
        });

    internal static void ReplaceWithInMemory<TContext>(IServiceCollection services, string dbName)
        where TContext : DbContext
    {
        services.RemoveAll<DbContextOptions<TContext>>();
        services.RemoveAll<IDbContextOptionsConfiguration<TContext>>();
        services.AddDbContext<TContext>(options =>
        {
            options.UseInMemoryDatabase(dbName);
            options.ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning));
        });
    }

    internal static HmacParticipantTokenValidator GetHmacValidator(WebApplicationFactory<BeaconPortalEntryPoint> portalFactory)
    {
        var composite = (CompositeParticipantTokenValidator)portalFactory.Services.GetRequiredService<IParticipantTokenValidator>();
        return composite.HmacValidator!;
    }

    internal static void RegisterCredential(
        WebApplicationFactory<BeaconPortalEntryPoint> portalFactory,
        ClinicalTenantId tenantKey,
        ClinicalParticipantId participantKey,
        string password,
        string displayName)
    {
        var verifier = (InMemoryParticipantCredentialVerifier)portalFactory.Services.GetRequiredService<IParticipantCredentialVerifier>();
        verifier.RegisterCredential(new EdgeTenantId(tenantKey.Value), new EdgeParticipantId(participantKey.Value), password, displayName);
    }

    internal static HttpClient CreateParticipantClient(
        WebApplicationFactory<BeaconPortalEntryPoint> portalFactory,
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalParticipantId participantKey,
        string displayName)
    {
        HmacParticipantTokenValidator validator = GetHmacValidator(portalFactory);
        string token = validator.IssueParticipantToken(
            new EdgeTenantId(tenantKey.Value),
            new EdgeParticipantId(participantKey.Value),
            displayName,
            studyKey.ToString());
        HttpClient client = portalFactory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    internal static async Task PinTemplateAsync(
        SingleProductTestHost backendHost,
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        CancellationToken ct,
        string templateCode = "ICF-PORTAL",
        string revision = "v1.0",
        string locale = "en-US")
    {
        using IServiceScope scope = backendHost.Services.CreateScope();
        IBeaconConsentService consentService = scope.ServiceProvider.GetRequiredService<IBeaconConsentService>();
        var staffCaller = new GxPCallerContext(
            "crc-portal-test",
            tenantKey,
            new HashSet<string>(["crc"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["SITE-01"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            false,
            null,
            "CRC Portal Test");

        await consentService.PinTemplateAsync(
            staffCaller,
            tenantKey,
            studyKey,
            new ConsentTemplateSummary(templateCode, revision, locale, "P-1.0", SampleDigest, 80, false, DateTimeOffset.UnixEpoch, DefaultAnswerKey),
            ct).ConfigureAwait(false);
    }

    internal static async Task<string> ObtainComprehensionTokenAsync(
        HttpClient client,
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalParticipantId participantKey,
        CancellationToken ct,
        string templateCode = "ICF-PORTAL",
        string revision = "v1.0",
        string locale = "en-US")
    {
        HttpResponseMessage response = await client.PostAsJsonAsync(
            $"/api/v1/participant/studies/{studyKey}/consent/comprehension-attempts",
            new EdgeComprehensionAttemptRequest(
                new EdgeTenantId(tenantKey.Value), new EdgeStudyId(studyKey.Value), new EdgeParticipantId(participantKey.Value), templateCode, revision, locale, SampleDigest, DefaultAnswerKey),
            ct).ConfigureAwait(false);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        EdgeComprehensionAttemptOutcome? outcome = await response.Content.ReadFromJsonAsync<EdgeComprehensionAttemptOutcome>(ct).ConfigureAwait(false);
        outcome.Should().NotBeNull();
        outcome!.Passed.Should().BeTrue();
        outcome.AttestationToken.Should().NotBeNullOrWhiteSpace();
        return outcome.AttestationToken!;
    }

    internal static async Task<string> ObtainStepUpTokenAsync(
        HttpClient client,
        string password,
        string action,
        string semanticAction,
        CancellationToken ct)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/v1/participant/auth/signature-verification",
            new ParticipantSignatureVerificationRequest(null, password, null, action, semanticAction, null),
            ct).ConfigureAwait(false);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        ParticipantSignatureTokenResponse? body = await response.Content.ReadFromJsonAsync<ParticipantSignatureTokenResponse>(ct).ConfigureAwait(false);
        body.Should().NotBeNull();
        body!.SigToken.Should().NotBeNullOrWhiteSpace();
        return body.SigToken;
    }

    internal static string IssueLivenessToken(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalSiteId siteKey,
        ClinicalParticipantId participantKey,
        decimal score = 0.97m) =>
        BiometricLivenessTokenService.IssueToken(
            subjectPseudonym: participantKey.ToString(),
            antiSpoofScore: score,
            isLive: true,
            mode: BiometricLivenessTokenService.CameraMode,
            secret: TestSecurityContext.BiometricLivenessKeyBytes,
            now: SystemClock.Instance.UtcNow,
            tenantId: tenantKey.ToString(),
            issuerId: participantKey.ToString(),
            studyId: studyKey.ToString(),
            siteId: siteKey.ToString());

    internal static string MintOidcJwt(
        string sub,
        string tenantId,
        string audience,
        string azp,
        IReadOnlyList<string> roles,
        IReadOnlyList<string>? studyIds = null)
    {
        DateTime now = SystemClock.Instance.UtcNow.UtcDateTime;
        var claims = new List<Claim>
        {
            new("sub", sub),
            new("tenant_id", tenantId),
            new("azp", azp),
            new("preferred_username", "participant.oidc"),
        };
        foreach (string role in roles)
        {
            claims.Add(new Claim("role", role));
        }

        if (studyIds is not null)
        {
            foreach (string studyId in studyIds)
            {
                claims.Add(new Claim("study_ids", studyId));
            }
        }

        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = TestOidcIssuer,
            Audience = audience,
            Subject = new ClaimsIdentity(claims),
            NotBefore = now.AddMinutes(-1),
            Expires = now.AddMinutes(10),
            SigningCredentials = new SigningCredentials(TestOidcSigningKey, SecurityAlgorithms.HmacSha256),
        };
        var handler = new JwtSecurityTokenHandler();
        return handler.WriteToken(handler.CreateToken(descriptor));
    }

    internal sealed class LiveGxPClock : IGxPClock
    {
        public static LiveGxPClock Instance { get; } = new();

        public DateTimeOffset UtcNow => SystemClock.Instance.UtcNow;
    }

    internal sealed class PortalTestLivenessEvaluator : IBeaconBiometricLivenessEvaluator
    {
        public Task<BeaconBiometricLivenessVerdict> EvaluateAsync(
            BeaconBiometricLivenessCheck check,
            CancellationToken cancellationToken = default)
        {
            if (string.Equals(check.ChallengeId, "force-unavailable", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(new BeaconBiometricLivenessVerdict(
                    BeaconBiometricLivenessVerdictStatus.Unavailable, 0m, "Biometric upstream unavailable"));
            }

            return Task.FromResult(new BeaconBiometricLivenessVerdict(
                BeaconBiometricLivenessVerdictStatus.Verified, 0.96m, null));
        }
    }

    internal sealed class FixedTenantAccessor(ClinicalTenantId tenantId) : ICurrentTenantAccessor
    {
        public Guid? GetCurrentTenantId() => tenantId.Value;

        public ValueTask<Guid?> GetCurrentTenantIdAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<Guid?>(tenantId.Value);

        public bool IsSystemSuppressed => false;

        public bool HasHttpRequestWithoutTenant => false;

        public bool IsCurrentTenantReadOnly => false;

        public bool IsHttpWriteExemptFromExpiry => true;

        public bool IsHttpProductFamilyExempt => true;

        public IReadOnlyList<string>? CurrentTenantProductFamilies => null;

        public TenantScopingCaps? CurrentTenantScoping => null;
    }

    internal sealed class TenantRlsConnectionInterceptor(ClinicalTenantId tenantId) : DbConnectionInterceptor
    {
        public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData)
        {
            using DbCommand cmd = connection.CreateCommand();
            cmd.CommandText = $"SELECT set_config('cadence.tenant_id', '{tenantId.Value:D}', false);";
            cmd.ExecuteNonQuery();
        }

        public override async Task ConnectionOpenedAsync(
            DbConnection connection,
            ConnectionEndEventData eventData,
            CancellationToken cancellationToken = default)
        {
            await using DbCommand cmd = connection.CreateCommand();
            cmd.CommandText = $"SELECT set_config('cadence.tenant_id', '{tenantId.Value:D}', false);";
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
    }
}
