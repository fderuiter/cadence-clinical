using System;
using System.Collections.Generic;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Security.Claims;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Beacon.Edge.Contracts;
using Cadence.Beacon.Portal;
using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Persistence;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Signatures;
using Cadence.Core.GxP.Time;
using Cadence.Database;
using Cadence.Products.Beacon.Consent;
using Cadence.Products.Beacon.Contracts;
using Cadence.Products.Beacon.Epro;
using Cadence.Products.Beacon.OfflineSync;
using Cadence.Products.Beacon.Persistence;
using Cadence.Products.Beacon.Security;
using Cadence.Security.Authentication;
using Cadence.Testing;
using Cadence.Testing.Security;
using Cadence.Testing.Time;

using FluentAssertions;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

using Xunit;

namespace Cadence.Products.Beacon.UnitTests;

public sealed class BeaconStudyScopeAndEdgeCodecTests
{
    private const string SampleDigestV1 = "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855"; // pragma: allowlist secret
    private const string TestOidcIssuer = "https://auth.cadence.test/realms/cadence";
    private const string TestOidcSigningSecret = "cadence-unit-test-participant-oidc-hs256-key-0123456789"; // pragma: allowlist secret

    private static readonly SymmetricSecurityKey TestOidcSigningKey =
        new(Encoding.UTF8.GetBytes(TestOidcSigningSecret));

    private static readonly DateTimeOffset FixedNow = new(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);

    private static readonly IReadOnlyDictionary<string, string> DefaultAnswerKey =
        new Dictionary<string, string>(StringComparer.Ordinal) { ["q1"] = "yes" };

    [Fact]
    [KernelRule("K-SCOPE-1")]
    public void HmacParticipantTokenValidator_FailsClosedOnOmittedOrWildcardStudyClaims()
    {
        var clock = new FakeClock(FixedNow);
        var validator = new HmacParticipantTokenValidator(TestSecurityContext.BeaconPortalSignatureSecret, clock);
        EdgeTenantId tenantId = EdgeTenantId.New();
        EdgeParticipantId participantId = EdgeParticipantId.New();
        Guid studyA = Guid.CreateVersion7();

        // 1. Omitted assignedStudies -> empty AssignedStudies (never ["*"]).
        string omittedToken = validator.IssueParticipantToken(tenantId, participantId, "Test Participant");
        ParticipantCallerIdentity? omitted = validator.Validate(omittedToken);
        omitted.Should().NotBeNull();
        omitted!.AssignedStudies.Should().BeEmpty();
        omitted.AssignedStudies.Should().NotContain("*");

        // 2. Explicit wildcard "*" -> stripped to empty set.
        string wildcardToken = validator.IssueParticipantToken(tenantId, participantId, "Test Participant", "*");
        ParticipantCallerIdentity? wildcard = validator.Validate(wildcardToken);
        wildcard.Should().NotBeNull();
        wildcard!.AssignedStudies.Should().BeEmpty();

        // 3. Mixed "*", studyA -> strips "*" and retains exact studyA.
        string mixedToken = validator.IssueParticipantToken(tenantId, participantId, "Test Participant", "*", studyA.ToString("D"));
        ParticipantCallerIdentity? mixed = validator.Validate(mixedToken);
        mixed.Should().NotBeNull();
        mixed!.AssignedStudies.Should().ContainSingle().Which.Should().Be(studyA.ToString("D"));
    }

    [Fact]
    [KernelRule("K-SCOPE-1")]
    public async Task OidcParticipantTokenValidator_FailsClosedOnOmittedOrWildcardStudyClaims()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var options = Options.Create(new BeaconPortalAuthOptions
        {
            OidcValidIssuer = TestOidcIssuer,
            OidcSigningKey = TestOidcSigningKey,
            OidcAudience = BeaconPortalAuthOptions.DefaultOidcAudience,
        });
        var clock = new FakeClock(FixedNow);
        var validator = new OidcParticipantTokenValidator(options, clock);
        Guid tenantId = Guid.CreateVersion7();
        Guid participantId = Guid.CreateVersion7();
        Guid studyA = Guid.CreateVersion7();

        // 1. Omitted study_ids claim -> succeeds for /context hydration with empty AssignedStudies (never ["*"]).
        string omittedJwt = MintOidcJwt(participantId, tenantId, studyIds: null);
        ParticipantCallerIdentity? omitted = await validator.ValidateAsync(omittedJwt, ct);
        omitted.Should().NotBeNull();
        omitted!.AssignedStudies.Should().BeEmpty();
        omitted.AssignedStudies.Should().NotContain("*");

        // 2. Wildcard study_ids: ["*"] -> stripped to empty set.
        string wildcardJwt = MintOidcJwt(participantId, tenantId, studyIds: ["*"]);
        ParticipantCallerIdentity? wildcard = await validator.ValidateAsync(wildcardJwt, ct);
        wildcard.Should().NotBeNull();
        wildcard!.AssignedStudies.Should().BeEmpty();

        // 3. Mixed ["*", studyA] -> strips "*" and retains studyA.
        string mixedJwt = MintOidcJwt(participantId, tenantId, studyIds: ["*", studyA.ToString("D")]);
        ParticipantCallerIdentity? mixed = await validator.ValidateAsync(mixedJwt, ct);
        mixed.Should().NotBeNull();
        mixed!.AssignedStudies.Should().ContainSingle().Which.Should().Be(studyA.ToString("D"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("Jane Participant")]
    [InlineData("José García")]
    [InlineData("محمد العلي")]
    [InlineData("田中太郎")]
    [InlineData("Ελένη Παπαδοπούλου — Site #4")]
    public void BeaconInternalEdgeProtocol_DisplayNameCodec_RoundTripsExactUnicodeViaAsciiSafeBase64Url(string displayName)
    {
        string encoded = BeaconInternalEdgeProtocol.EncodeDisplayName(displayName);

        foreach (char c in encoded)
        {
            bool isBase64UrlChar = (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c is '-' or '_';
            isBase64UrlChar.Should().BeTrue("wire header must be strictly ASCII Base64Url without padding");
        }

        bool decodedOk = BeaconInternalEdgeProtocol.TryDecodeDisplayName(encoded, out string decoded);
        decodedOk.Should().BeTrue();
        decoded.Should().Be(displayName);
    }

    [Theory]
    [InlineData("Signed Participant")] // Contains space (raw unencoded value)
    [InlineData("SGVsbG8=")] // Padded Base64 (must be unpadded Base64Url)
    [InlineData("ab+c")] // Standard Base64 '+'
    [InlineData("ab/c")] // Standard Base64 '/'
    [InlineData("José")] // Non-ASCII raw text
    [InlineData("A")] // Invalid Base64 length (mod 4 == 1)
    [InlineData("__8")] // Decodes to invalid UTF-8 bytes [0xFF, 0xFF]
    [InlineData("AB")] // Non-canonical trailing bits ('A','B' decodes to [0x00] which canonically encodes as "AA")
    public void BeaconInternalEdgeProtocol_DisplayNameCodec_RejectsMalformedWireValues(string invalidEncoded)
    {
        bool ok = BeaconInternalEdgeProtocol.TryDecodeDisplayName(invalidEncoded, out string decoded);
        ok.Should().BeFalse();
        decoded.Should().BeEmpty();
    }

    [Fact]
    [KernelRule("K-SCOPE-1")]
    public void BeaconStudyScopeGuard_EnforcesExactNonWildcardGuidMembership()
    {
        ClinicalTenantId tenantId = ClinicalTenantId.New();
        ClinicalStudyId studyA = ClinicalStudyId.New();
        ClinicalStudyId studyB = ClinicalStudyId.New();
        ClinicalParticipantId participantId = ClinicalParticipantId.New();

        GxPCallerContext emptyCaller = MakeParticipantCaller(tenantId, participantId, []);
        GxPCallerContext wildcardCaller = MakeParticipantCaller(tenantId, participantId, ["*"]);
        GxPCallerContext otherStudyCaller = MakeParticipantCaller(tenantId, participantId, [studyB.ToString()]);
        GxPCallerContext assignedCaller = MakeParticipantCaller(tenantId, participantId, [studyA.ToString()]);

        BeaconStudyScopeGuard.CanParticipantAccessStudy(emptyCaller, studyA).Should().BeFalse();
        BeaconStudyScopeGuard.CanParticipantAccessStudy(wildcardCaller, studyA).Should().BeFalse();
        BeaconStudyScopeGuard.CanParticipantAccessStudy(otherStudyCaller, studyA).Should().BeFalse();
        BeaconStudyScopeGuard.CanParticipantAccessStudy(assignedCaller, studyA).Should().BeTrue();
        BeaconStudyScopeGuard.CanParticipantAccessStudy(assignedCaller, studyB).Should().BeFalse();
    }

    [Fact]
    [KernelRule("K-SCOPE-1")]
    public async Task BeaconServices_FailClosed_WhenParticipantCallerLacksTargetStudyAssignment()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var clock = new FakeGxPClock(FixedNow);
        var services = new ServiceCollection();
        services.AddSingleton<IGxPClock>(clock);
        services.AddCadenceCoreGxP();
        using ServiceProvider sp = services.BuildServiceProvider();

        DbContextOptions<BeaconDbContext> dbOptions = new DbContextOptionsBuilder<BeaconDbContext>()
            .UseInMemoryDatabase($"BeaconScopeDefense_{Guid.NewGuid():N}")
            .UseInternalServiceProvider(Cadence.TestSupport.Database.TestEfServiceProviders.InMemoryIgnoringTransactions)
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .AddInterceptors(new GxPAuditInterceptor(() => "beacon-scope-test", new FakeClock(FixedNow)))
            .Options;
        await using var db = new BeaconDbContext(dbOptions);
        IGxPMerkleAuditService<BeaconDbContext> audit = sp.GetRequiredService<IGxPMerkleAuditService<BeaconDbContext>>();

        var consent = new BeaconConsentService(
            db,
            clock,
            audit,
            sp.GetRequiredService<IGxPESignatureService>(),
            new SigTokenUseStoreGxPAdapter(new ReplayCache(new FakeClock(FixedNow))),
            new BiometricLivenessGxPVerifier(TestSecurityContext.BiometricLivenessOptions),
            Options.Create(new BeaconComprehensionOptions { KeyBase64 = TestSecurityContext.BeaconComprehensionKeyBase64 }),
            AlwaysWritableClinicalLock.Instance);
        var epro = new BeaconEproIngestionService(db, clock, audit, AlwaysWritableClinicalLock.Instance);
        var offline = new BeaconOfflineReplayService(db, clock, audit, AlwaysWritableClinicalLock.Instance);

        ClinicalTenantId tenantId = ClinicalTenantId.New();
        ClinicalStudyId targetStudy = ClinicalStudyId.New();
        ClinicalStudyId otherStudy = ClinicalStudyId.New();
        ClinicalSiteId siteId = ClinicalSiteId.New();
        ClinicalParticipantId participantId = ClinicalParticipantId.New();

        GxPCallerContext[] unauthorizedCallers =
        [
            MakeParticipantCaller(tenantId, participantId, []),
            MakeParticipantCaller(tenantId, participantId, ["*"]),
            MakeParticipantCaller(tenantId, participantId, [otherStudy.ToString()]),
        ];

        foreach (GxPCallerContext caller in unauthorizedCallers)
        {
            Func<Task> getTemplate = () => consent.GetParticipantConsentTemplateAsync(caller, tenantId, targetStudy, "en-US", ct);
            await getTemplate.Should().ThrowAsync<UnauthorizedAccessException>();

            ParticipantLivenessVerificationOutcome livenessOutcome = await consent.VerifyParticipantLivenessAsync(
                caller,
                new ParticipantLivenessVerificationRequest(tenantId, targetStudy, siteId, participantId, ["ZmFrZQ=="], "blink"),
                ct);
            livenessOutcome.IsLive.Should().BeFalse();
            livenessOutcome.FailureCode.Should().Be("BEACON.SCOPE_DENIED");

            ParticipantComprehensionAttemptOutcome compOutcome = await consent.SubmitComprehensionAttemptAsync(
                caller,
                new ParticipantComprehensionAttemptRequest(tenantId, targetStudy, participantId, "ICF-MAIN", "v1.0", "en-US", SampleDigestV1, DefaultAnswerKey),
                ct);
            compOutcome.Passed.Should().BeFalse();
            compOutcome.FailureCode.Should().Be("BEACON.SCOPE_DENIED");

            ParticipantConsentCaptureOutcome consentOutcome = await consent.SubmitConsentAsync(
                caller,
                new ParticipantConsentSubmissionRequest(
                    tenantId, targetStudy, siteId, participantId,
                    "ICF-MAIN", "v1.0", "en-US", "comp-token", "live-token", "I consent", SampleDigestV1),
                ct);
            consentOutcome.Succeeded.Should().BeFalse();
            consentOutcome.FailureCode.Should().Be("BEACON.SCOPE_DENIED");

            Func<Task> withdraw = () => consent.WithdrawConsentAsync(caller, tenantId, targetStudy, participantId, "Withdraw", ct);
            await withdraw.Should().ThrowAsync<UnauthorizedAccessException>();

            BeaconEproIngestionResult eproOutcome = await epro.IngestSubmissionAsync(
                caller,
                tenantId,
                targetStudy,
                new BeaconEproSubmissionRequest(participantId, "DIARY-01", "idem-1", "v1.0", FixedNow, "{\"pain\":2}"),
                ct);
            eproOutcome.Accepted.Should().BeFalse();
            eproOutcome.StatusCode.Should().Be(403);
            eproOutcome.DenialCode.Should().Be("BEACON.PARTICIPANT_SCOPE_DENIED");

            OfflineSubmissionResult offlineOutcome = await offline.ProcessOfflineSubmissionAsync(
                caller,
                tenantId,
                targetStudy,
                new OfflineSubmissionEnvelope("idem-off-1", "v1.0", participantId, FixedNow, SampleDigestV1, "en-US"),
                ct);
            offlineOutcome.Accepted.Should().BeFalse();
            offlineOutcome.StatusCode.Should().Be(403);
            offlineOutcome.DenialCode.Should().Be("BEACON.PARTICIPANT_SCOPE_DENIED");
        }
    }

    [Fact]
    [KernelRule("K-SCOPE-1")]
    public void BeaconPortalForwardedHeadersOptions_ParsesCadenceTrustedProxiesAddressesAndCidrs()
    {
        IConfiguration config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [BeaconPortalForwardedHeadersOptions.TrustedProxiesKey] = " 10.0.0.0/8, 172.16.0.0/12, 192.168.0.0/16, 192.0.2.10 , fd00::/8 ",
            })
            .Build();

        BeaconPortalForwardedHeadersOptions portalOptions = BeaconPortalForwardedHeadersOptions.FromConfiguration(config);
        var forwarded = new ForwardedHeadersOptions();
        portalOptions.ApplyTo(forwarded);

        forwarded.ForwardedHeaders.Should().Be(ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto);
        forwarded.ForwardLimit.Should().BeNull();
        forwarded.KnownIPNetworks.Should().Contain(System.Net.IPNetwork.Parse("10.0.0.0/8"));
        forwarded.KnownIPNetworks.Should().Contain(System.Net.IPNetwork.Parse("172.16.0.0/12"));
        forwarded.KnownIPNetworks.Should().Contain(System.Net.IPNetwork.Parse("192.168.0.0/16"));
        forwarded.KnownIPNetworks.Should().Contain(System.Net.IPNetwork.Parse("fd00::/8"));
        forwarded.KnownProxies.Should().Contain(IPAddress.Parse("192.0.2.10"));
        forwarded.KnownProxies.Should().Contain(IPAddress.IPv6Loopback,
            "default loopback trust must remain intact so empty configuration never fails open");
        forwarded.KnownIPNetworks.Should().Contain(System.Net.IPNetwork.Parse("127.0.0.0/8"),
            "default IPv4 loopback network trust must remain intact");
    }

    [Theory]
    [InlineData("CADENCE_TRUSTED_PROXIES", "gateway")]
    [InlineData("CADENCE_TRUSTED_PROXIES", "10.0.0.0/33")]
    [InlineData("CADENCE_TRUSTED_PROXIES", "10.0.0.1,not-an-ip")]
    [InlineData("BeaconPortal:ForwardedHeaders:KnownProxies:0", "not-an-ip")]
    [InlineData("BeaconPortal:ForwardedHeaders:KnownNetworks:0", "10.0.0.1")]
    [InlineData("BeaconPortal:ForwardedHeaders:KnownNetworks:0", "10.0.0.0/33")]
    [InlineData("BeaconPortal:ForwardedHeaders:ForwardLimit", "0")]
    [KernelRule("K-SCOPE-1")]
    public void BeaconPortalForwardedHeadersOptions_ThrowsOnMalformedConfigurationEntry(string key, string value)
    {
        IConfiguration config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [key] = value })
            .Build();

        BeaconPortalForwardedHeadersOptions portalOptions = BeaconPortalForwardedHeadersOptions.FromConfiguration(config);

        Action validate = portalOptions.Validate;
        validate.Should().Throw<InvalidOperationException>();
    }

    private static GxPCallerContext MakeParticipantCaller(
        ClinicalTenantId tenantId,
        ClinicalParticipantId participantId,
        IReadOnlyList<string> assignedStudies) =>
        new(
            participantId.ToString(),
            tenantId,
            new HashSet<string>(["participant"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(assignedStudies, StringComparer.OrdinalIgnoreCase),
            IsParticipant: true,
            ParticipantSubject: participantId.ToString(),
            DisplayName: "Scoped Participant");

    private static string MintOidcJwt(Guid participantId, Guid tenantId, IReadOnlyList<string>? studyIds)
    {
        DateTime now = FixedNow.UtcDateTime;
        var claims = new List<Claim>
        {
            new("sub", participantId.ToString("D")),
            new("tenant_id", tenantId.ToString("D")),
            new("azp", "cadence-participant"),
            new("role", "participant"),
            new("preferred_username", "participant.oidc"),
        };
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
            Audience = BeaconPortalAuthOptions.DefaultOidcAudience,
            Subject = new ClaimsIdentity(claims),
            NotBefore = now.AddMinutes(-1),
            Expires = now.AddMinutes(10),
            SigningCredentials = new SigningCredentials(TestOidcSigningKey, SecurityAlgorithms.HmacSha256),
        };
        var handler = new JwtSecurityTokenHandler();
        return handler.WriteToken(handler.CreateToken(descriptor));
    }
}
