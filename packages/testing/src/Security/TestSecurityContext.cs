using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Time;
using Cadence.Security;
using Cadence.Security.Audit;
using Cadence.Security.Authentication;
using Cadence.Security.DataProtection;
using Cadence.Security.Exports;
using Cadence.Security.Rbac;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Options;

namespace Cadence.Testing.Security;

/// <summary>
/// Shared gateway-identity helpers for tests: a fixed test secret, signed identity headers, an
/// <see cref="HttpClient"/> handler that signs every request the way the gateway does, and claims principals
/// shaped like the ones gateway-signature authentication produces.
/// </summary>
public static class TestSecurityContext
{
    /// <summary>Test-only gateway secret; long enough to pass the host's startup validation.</summary>
    public const string GatewaySecret = "cadence-test-gateway-secret-0123456789abcdef"; // pragma: allowlist secret

    /// <summary>Test-only audit-trail HMAC secret; long enough to pass <c>AddCadenceSecurity</c> startup validation.</summary>
    public const string AuditLogSecretKey = "cadence-test-audit-log-secret-0123456789abcdef"; // pragma: allowlist secret

    /// <summary>Test-only execution demographics key (32 zero bytes); a valid AES-256 key for startup validation.</summary>
    public const string DemographicsKeyBase64 = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA="; // pragma: allowlist secret

    /// <summary>Test-only execution randomisation key (base64 of 32 bytes, #5607), distinct from the demographics key.</summary>
    public const string RandomizationKeyBase64 = "cmFuZG9taXphdGlvbi10ZXN0LWtleS0wMDAwMDAwMDA="; // pragma: allowlist secret

    /// <summary>Test-only execution CGT barcode HMAC key (base64 of 32 ASCII bytes, ADR-2666), distinct from other keys.</summary>
    public const string CgtBarcodeKeyBase64 = "Y2FkZW5jZS10ZXN0LWNndC1iYXJjb2RlLWtleS0wMDE="; // pragma: allowlist secret

    /// <summary>Decoded 32-byte test CGT barcode HMAC key.</summary>
    public static byte[] CgtBarcodeKeyBytes => Convert.FromBase64String(CgtBarcodeKeyBase64);

    /// <summary>Test-only SCE lock-token signing key (base64 of 32 ASCII bytes) for the interop host (#5382).</summary>
    public const string SceSigningKeyBase64 = "Y2FkZW5jZS10ZXN0LXNjZS1zaWduaW5nLWtleS0wMDE="; // pragma: allowlist secret

    /// <summary>Test-only AES-256-GCM master key (base64 of 32 ASCII bytes) for persistent Data Protection tests.</summary>
    public const string DataProtectionKeyBase64 = "Y2FkZW5jZS10ZXN0LWRwLW1hc3Rlci1rZXktMDAwMDE="; // pragma: allowlist secret

    /// <summary>Distinct second test-only AES-256-GCM master key (base64 of 32 ASCII bytes) for wrong-key Data Protection tests.</summary>
    public const string AlternateDataProtectionKeyBase64 = "Y2FkZW5jZS10ZXN0LWRwLW1hc3Rlci1rZXktMDAwMDI="; // pragma: allowlist secret

    private static readonly string s_testLockCertPrivateKeyPem = CreateTestEcdsaPrivateKeyPem();

    /// <summary>Ephemeral test-only ECDSA P-256 PKCS#8 private key PEM for <c>AuditCheckpointKeyStartupCheck</c> outside Development.</summary>
    public static string AuditCheckpointPrivateKeyPem { get; } = CreateTestEcdsaPrivateKeyPem();

    /// <summary>Ephemeral test-only ECDSA P-256 PKCS#8 private key PEM for <c>ProtectedExportKeyStartupCheck</c> outside Development.</summary>
    public static string ExportSigningPrivateKeyPem { get; } = CreateTestEcdsaPrivateKeyPem();

    /// <summary>Shared test-only asymmetric kernel lock certificate signer; interop hosts receive only <see cref="KernelLockCertPublicKeyPem"/>.</summary>
    public static KernelLockCertificateSigner TestLockCertificateSigner { get; } = new(s_testLockCertPrivateKeyPem, keyId: "kernel-lock-test");

    /// <summary>SubjectPublicKeyInfo PEM corresponding to <see cref="TestLockCertificateSigner"/>.</summary>
    public static string KernelLockCertPublicKeyPem => TestLockCertificateSigner.PublicKeyPem;

    /// <summary>Signs a <see cref="Cadence.Kernel.Evidence.DatabaseLockCertificateRecord"/> with the shared test ECDSA P-256 signing key.</summary>
    public static Cadence.Kernel.Evidence.DatabaseLockCertificateRecord SignTestLockCertificate(
        string studyId,
        string? studyCode = null,
        string? lockId = null,
        Cadence.Kernel.Evidence.LockMilestone milestone = Cadence.Kernel.Evidence.LockMilestone.FinalDatabaseLock,
        string tenantId = TenantCode,
        string signedBy = "dm-sce",
        DateTimeOffset? issuedAt = null,
        string? attestationId = null) =>
        DatabaseLockCertificateCrypto.SignCertificate(
            certificateId: $"dblcert-{Guid.NewGuid():N}",
            tenantId: tenantId,
            studyId: studyId,
            studyCode: studyCode ?? studyId,
            lockId: lockId ?? $"LOCK-{studyId}",
            milestone: milestone,
            attestationId: attestationId ?? Guid.Empty.ToString("D"),
            signedBy: signedBy,
            issuedAt: issuedAt ?? new DateTimeOffset(2026, 5, 14, 16, 32, 0, TimeSpan.Zero),
            keyId: TestLockCertificateSigner.KeyId,
            privateKeyPem: s_testLockCertPrivateKeyPem);

    private static string CreateTestEcdsaPrivateKeyPem()
    {
        using var ecdsa = System.Security.Cryptography.ECDsa.Create(System.Security.Cryptography.ECCurve.NamedCurves.nistP256);
        return ecdsa.ExportPkcs8PrivateKeyPem();
    }

    /// <summary>Test-only imaging certificate and manifest signing key (base64 of 32 ASCII bytes) (#5399).</summary>
    public const string ImagingDeidSigningKeyBase64 = "Y2FkZW5jZS10ZXN0LWltYWdpbmctZGVpZC1zaWduLTA="; // pragma: allowlist secret

    /// <summary>Test-only imaging UID pseudonymization key (base64 of 32 ASCII bytes) (#5399).</summary>
    public const string ImagingDeidPseudonymizationKeyBase64 = "Y2FkZW5jZS10ZXN0LWltYWdpbmctcHNldWRvbnltLTE="; // pragma: allowlist secret

    /// <summary>Test-only biometric liveness HMAC key (base64 of 32 ASCII bytes) shared by kernel and econsent (ADR-2660).</summary>
    public const string BiometricLivenessKeyBase64 = "Y2FkZW5jZS10ZXN0LWxpdmVuZXNzLWhtYWMta2V5LTA="; // pragma: allowlist secret

    /// <summary>Test-only IdentityVault master key (base64 of 32 ASCII bytes) so kernel and platform host startup validation passes outside Development.</summary>
    public const string IdentityVaultMasterKeyBase64 = "Y2FkZW5jZS10ZXN0LWlkZW50aXR5LXZhdWx0LWtleTA="; // pragma: allowlist secret

    /// <summary>Decoded 32-byte test biometric liveness HMAC key.</summary>
    public static byte[] BiometricLivenessKeyBytes => Convert.FromBase64String(BiometricLivenessKeyBase64);

    /// <summary>Pre-configured <see cref="BiometricLivenessOptions"/> using <see cref="BiometricLivenessKeyBase64"/>.</summary>
    public static IOptions<BiometricLivenessOptions> BiometricLivenessOptions { get; } =
        Options.Create(new BiometricLivenessOptions { KeyBase64 = BiometricLivenessKeyBase64 });

    /// <summary>Test-only Beacon comprehension attestation HMAC key (base64 of 32 ASCII bytes), distinct from gateway and liveness keys.</summary>
    public const string BeaconComprehensionKeyBase64 = "Y2FkZW5jZS10ZXN0LWJlYWNvbi1jb21wLWtleS0wMDE="; // pragma: allowlist secret

    /// <summary>Test-only isolated participant-edge step-up signing secret for Cadence.Beacon.Portal (distinct from <see cref="GatewaySecret"/>).</summary>
    public const string BeaconPortalSignatureSecret = "cadence-test-beacon-portal-signature-secret-9876543210"; // pragma: allowlist secret

    /// <summary>Test-only dedicated non-staff mutual HMAC key between Cadence.Beacon.Portal and Cadence.Platform.Host.</summary>
    public const string BeaconEdgeInternalKey = "cadence-test-beacon-edge-internal-hmac-key-0123456789"; // pragma: allowlist secret

    /// <summary>Test-only explicit HMAC signing secret for time-bounded participant edge tokens.</summary>
    public const string BeaconPortalParticipantTokenSecret = "cadence-test-beacon-portal-participant-token-key-56789"; // pragma: allowlist secret

    /// <summary>
    /// The tenant code test identities carry, as a sign-in token names one. There is no fallback tenant (#5038), so a
    /// test of a caller without a tenant says so with <c>identity with { TenantId = null }</c>.
    /// </summary>
    public const string TenantCode = "tenant-test";

    /// <summary>
    /// The study assignment test identities carry: every study (ADR-2516). Study scope fails closed, so a test of a caller
    /// outside a study says so with <c>identity with { StudyIds = ["OTHER"] }</c> or <c>[]</c>.
    /// </summary>
    public static IReadOnlyList<string> AllStudies { get; } = [StudyAccessEvaluator.AllStudies];

    /// <summary>
    /// All module product families enabled for general integration and RBAC test identities. Tests verifying commercial
    /// packaging restrictions pass an explicit subset (such as <c>["Blueprint"]</c>) or <c>[]</c>.
    /// </summary>
    public static IReadOnlyList<string> AllProductFamilies { get; } =
    [
        "Blueprint",
        "Capture",
        "Orbit",
        "Engage",
        "Allocate",
        "Vigil",
        "Lens",
        "Assure",
    ];

    /// <summary>The identity signed onto requests when a test does not name one.</summary>
    public static GatewayIdentity DefaultIdentity { get; } = new(
        UserId: "test-user",
        Roles: ["Data Manager", "CRA", "Site Investigator"],
        SiteIds: [],
        TenantId: TenantCode,
        StudyIds: AllStudies,
        ProductFamilies: AllProductFamilies);

    /// <summary>
    /// An identity for <paramref name="userId"/> with <paramref name="roles"/> in <see cref="TenantCode"/>, assigned to
    /// every study and entitled to all product families unless overridden.
    /// </summary>
    public static GatewayIdentity Identity(string userId, params string[] roles) =>
        new(userId, roles, [], TenantId: TenantCode, StudyIds: AllStudies, ProductFamilies: AllProductFamilies);

    /// <summary>Signed gateway headers for <paramref name="identity"/>, issued now unless a time is given.</summary>
    public static IReadOnlyDictionary<string, string> CreateHmacHeaders(
        GatewayIdentity identity,
        DateTimeOffset? issuedAt = null,
        string secret = GatewaySecret) =>
        identity.ToSignedHeaders(issuedAt ?? SystemClock.Instance.UtcNow, GatewayIdentity.EncodeSecret(secret));

    /// <summary>
    /// A fresh e-signature step-up token for <paramref name="userId"/>, bound to <paramref name="action"/> and
    /// <paramref name="semanticAction"/> (and to <paramref name="batchId"/> when one is given), as the gateway issues
    /// after re-authentication.
    /// </summary>
    public static string CreateSigToken(
        string userId,
        string action,
        string semanticAction,
        IReadOnlyList<string>? roles = null,
        DateTimeOffset? issuedAt = null,
        string secret = GatewaySecret,
        string? batchId = null) =>
        SigTokenIssuer.Issue(
            new SigTokenGrant(userId, userId, roles ?? [], action, semanticAction, batchId),
            issuedAt ?? SystemClock.Instance.UtcNow,
            GatewayIdentity.EncodeSecret(secret));

    /// <summary>
    /// Gateway authentication options holding <paramref name="secret"/>, as the host binds them, for application
    /// services that key signature manifests with the gateway secret.
    /// </summary>
    public static IOptionsMonitor<GatewayAuthenticationOptions> GatewayOptions(string? secret = GatewaySecret) =>
        new FixedOptionsMonitor<GatewayAuthenticationOptions>(new GatewayAuthenticationOptions { GatewaySecret = secret });

    /// <summary>An authenticated principal carrying <c>sub</c>, <c>tenant_id</c>, product families, and role claims, as the gateway scheme emits.</summary>
    public static ClaimsPrincipal CreatePrincipal(string userId, params string[] roles)
    {
        var claims = new List<Claim>
        {
            new(CadenceClaimTypes.Subject, userId),
            new(ClaimTypes.NameIdentifier, userId),
            new(CadenceClaimTypes.TenantId, TenantCode),
        };
        claims.AddRange(roles.Select(role => new Claim(ClaimTypes.Role, role)));
        claims.AddRange(AllProductFamilies.Select(family => new Claim(CadenceClaimTypes.ProductFamily, family)));
        return new ClaimsPrincipal(new ClaimsIdentity(claims, GatewayAuthenticationHandler.SchemeName, CadenceClaimTypes.Subject, ClaimTypes.Role));
    }

    /// <summary>
    /// An authenticated principal that also carries the signed study and site assignments (<c>study_ids</c>,
    /// <c>site_id</c>), as the gateway scheme emits them, for handlers that check scope from the claims (ADR-2516).
    /// </summary>
    public static ClaimsPrincipal CreateScopedPrincipal(
        string userId, IReadOnlyList<string> studyIds, IReadOnlyList<string> siteIds, params string[] roles)
    {
        var principal = CreatePrincipal(userId, roles);
        var identity = (ClaimsIdentity)principal.Identity!;
        identity.AddClaims(studyIds.Select(study => new Claim(CadenceClaimTypes.StudyIds, study)));
        identity.AddClaims(siteIds.Select(site => new Claim(CadenceClaimTypes.SiteId, site)));
        return principal;
    }

    /// <summary>
    /// Signs each outgoing request as <paramref name="identity"/>, carrying over the request's own
    /// <c>X-Change-Reason</c> and <c>X-Sig-Token</c> headers into the signature exactly as the gateway does.
    /// </summary>
    public sealed class GatewaySigningHandler(GatewayIdentity identity) : DelegatingHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var signed = identity with
            {
                ChangeReason = DecodedChangeReason(request) ?? identity.ChangeReason,
                SigToken = FirstHeader(request, GatewayHeaders.SigToken) ?? identity.SigToken,
                ProductFamilies = identity.ProductFamilies
                    ?? (string.IsNullOrWhiteSpace(identity.TenantId) ? null : AllProductFamilies),
            };

            foreach (var (name, value) in CreateHmacHeaders(signed))
            {
                request.Headers.Remove(name);
                request.Headers.TryAddWithoutValidation(name, value);
            }

            return base.SendAsync(request, cancellationToken);
        }

        // The gateway signs the decoded reason and re-encodes it on the forwarded header (ADR-2495).
        private static string? DecodedChangeReason(HttpRequestMessage request) =>
            ChangeReasonHeader.TryDecode(FirstHeader(request, GatewayHeaders.ChangeReason), out string? reason) ? reason : null;

        private static string? FirstHeader(HttpRequestMessage request, string name) =>
            request.Headers.TryGetValues(name, out var values) ? values.FirstOrDefault() : null;
    }
}

/// <summary>An options monitor that returns one fixed value for every name.</summary>
internal sealed class FixedOptionsMonitor<T>(T value) : IOptionsMonitor<T>
{
    public T CurrentValue => value;

    public T Get(string? name) => value;

    public IDisposable? OnChange(Action<T, string?> listener) => null;
}

/// <summary>
/// <see cref="WebApplicationFactory{TEntryPoint}"/> helpers for hosts that run gateway-signature authentication.
/// </summary>
public static class SignedClientExtensions
{
    /// <summary>
    /// Creates a client whose requests are signed as <paramref name="identity"/> (or
    /// <see cref="TestSecurityContext.DefaultIdentity"/>), the way the gateway forwards an authenticated caller.
    /// </summary>
    public static HttpClient CreateSignedClient<TEntryPoint>(
        this WebApplicationFactory<TEntryPoint> factory,
        GatewayIdentity? identity = null)
        where TEntryPoint : class =>
        factory.CreateDefaultClient(new TestSecurityContext.GatewaySigningHandler(identity ?? TestSecurityContext.DefaultIdentity));

    /// <summary>Supplies the test gateway and audit-log secrets and ephemeral in-memory Data Protection so offline test hosts write nothing to disk.</summary>
    public static IWebHostBuilder UseTestGatewaySecret(this IWebHostBuilder builder) =>
        builder
            .UseSetting("GATEWAY_SECRET", TestSecurityContext.GatewaySecret)
            .UseSetting(AuditSecretKey.EnvironmentVariable, TestSecurityContext.AuditLogSecretKey)
            .UseSetting(CadenceDataProtectionOptions.UseEphemeralKeysConfigurationKey, "true");

    /// <summary>
    /// Enables persistent filesystem Data Protection on a test host so startup validation and encrypted XML key persistence
    /// are exercised exactly as in non-test deployments.
    /// </summary>
    public static IWebHostBuilder UsePersistentDataProtection(
        this IWebHostBuilder builder,
        string? keysDirectory = null,
        string? masterKeyBase64 = null,
        bool isolateByApplicationName = true)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder
            .UseSetting(CadenceDataProtectionOptions.UseEphemeralKeysConfigurationKey, "false")
            .UseSetting(
                $"{CadenceDataProtectionOptions.SectionName}:{nameof(CadenceDataProtectionOptions.IsolateSubdirectoryByApplicationName)}",
                isolateByApplicationName ? "true" : "false");

        if (keysDirectory is not null)
        {
            builder.UseSetting(CadenceDataProtectionOptions.KeysPathConfigurationKey, keysDirectory);
        }

        builder.UseSetting(CadenceDataProtectionOptions.MasterKeyConfigurationKey, masterKeyBase64 ?? string.Empty);
        return builder;
    }

    /// <summary>Supplies the test demographics encryption key so the execution host's startup validation passes.</summary>
    public static IWebHostBuilder UseTestDemographicsKey(this IWebHostBuilder builder) =>
        builder.UseSetting("DemographicsEncryption:KeyBase64", TestSecurityContext.DemographicsKeyBase64);

    /// <summary>Supplies the test randomisation key (<c>RANDOMIZATION_ALLOCATION_KEY</c>) so the execution host's startup validation passes.</summary>
    public static IWebHostBuilder UseTestRandomizationKey(this IWebHostBuilder builder) =>
        builder.UseSetting("RANDOMIZATION_ALLOCATION_KEY", TestSecurityContext.RandomizationKeyBase64);

    /// <summary>Supplies the test CGT barcode HMAC key (<c>CGT_BARCODE_HMAC_KEY</c>) so the execution host's startup validation passes.</summary>
    public static IWebHostBuilder UseTestCgtBarcodeKey(this IWebHostBuilder builder) =>
        builder.UseSetting("CGT_BARCODE_HMAC_KEY", TestSecurityContext.CgtBarcodeKeyBase64);

    /// <summary>Supplies the test SCE signing key (<c>CADENCE_SCE_SIGNING_KEY</c>) and kernel lock-certificate public key PEM so the interop host's startup validation passes.</summary>
    public static IWebHostBuilder UseTestSceSigningKey(this IWebHostBuilder builder) =>
        builder
            .UseSetting("CADENCE_SCE_SIGNING_KEY", TestSecurityContext.SceSigningKeyBase64)
            .UseSetting("CADENCE_KERNEL_LOCK_CERT_PUBLIC_KEY_PEM", TestSecurityContext.KernelLockCertPublicKeyPem);

    /// <summary>
    /// Supplies the test imaging de-identification keys (<c>CADENCE_IMAGING_DEID_SIGNING_KEY</c> and
    /// <c>CADENCE_IMAGING_DEID_PSEUDONYMIZATION_KEY</c>) so the imaging host's startup validation passes.
    /// </summary>
    public static IWebHostBuilder UseTestImagingDeidentificationKeys(this IWebHostBuilder builder) =>
        builder
            .UseSetting("CADENCE_IMAGING_DEID_SIGNING_KEY", TestSecurityContext.ImagingDeidSigningKeyBase64)
            .UseSetting("CADENCE_IMAGING_DEID_PSEUDONYMIZATION_KEY", TestSecurityContext.ImagingDeidPseudonymizationKeyBase64);

    /// <summary>Supplies the test biometric liveness key (<c>CADENCE_BIOMETRIC_LIVENESS_KEY</c>) so kernel and econsent startup validation passes.</summary>
    public static IWebHostBuilder UseTestBiometricLivenessKey(this IWebHostBuilder builder) =>
        builder.UseSetting(BiometricLivenessOptions.ConfigurationKey, TestSecurityContext.BiometricLivenessKeyBase64);

    /// <summary>Supplies an ephemeral test ECDSA P-256 private key PEM (<c>CADENCE_AUDIT_CHECKPOINT_PRIVATE_KEY_PEM</c>) so kernel and platform host startup validation passes outside Development.</summary>
    public static IWebHostBuilder UseTestAuditCheckpointKey(this IWebHostBuilder builder) =>
        builder.UseSetting(AuditCheckpointSignerOptions.PrivateKeyPemEnvironmentVariable, TestSecurityContext.AuditCheckpointPrivateKeyPem);

    /// <summary>Supplies test S3 Object Lock audit checkpoint custody configuration so kernel and platform host startup validation passes outside Development.</summary>
    public static IWebHostBuilder UseTestAuditCheckpointCustody(this IWebHostBuilder builder) =>
        builder
            .UseSetting("CADENCE_AUDIT_CHECKPOINT_CUSTODY_PROVIDER", "s3")
            .UseSetting("CADENCE_AUDIT_CHECKPOINT_CUSTODY_BUCKET", "cadence-test-audit-custody")
            .UseSetting("CADENCE_AUDIT_CHECKPOINT_CUSTODY_REGION", "us-east-1")
            .UseSetting("CADENCE_AUDIT_CHECKPOINT_CUSTODY_RETENTION_DAYS", "365");

    /// <summary>Supplies an ephemeral test ECDSA P-256 private key PEM (<c>CADENCE_EXPORT_SIGNING_PRIVATE_KEY_PEM</c>) so protected export signing startup validation passes outside Development.</summary>
    public static IWebHostBuilder UseTestExportSigningKey(this IWebHostBuilder builder) =>
        builder.UseSetting(ProtectedExportSignerOptions.PrivateKeyPemEnvironmentVariable, TestSecurityContext.ExportSigningPrivateKeyPem);

    /// <summary>Supplies the test IdentityVault master key (<c>IDENTITY_VAULT_MASTER_KEY_BASE64</c>) so kernel and platform host startup validation passes outside Development.</summary>
    public static IWebHostBuilder UseTestIdentityVaultMasterKey(this IWebHostBuilder builder) =>
        builder.UseSetting("IDENTITY_VAULT_MASTER_KEY_BASE64", TestSecurityContext.IdentityVaultMasterKeyBase64);

    /// <summary>Supplies the test Beacon comprehension attestation key (<c>BEACON_COMPREHENSION_TOKEN_KEY</c>) so Beacon startup validation passes.</summary>
    public static IWebHostBuilder UseTestBeaconComprehensionKey(this IWebHostBuilder builder) =>
        builder.UseSetting("BEACON_COMPREHENSION_TOKEN_KEY", TestSecurityContext.BeaconComprehensionKeyBase64);

    /// <summary>Supplies the isolated test keys required by <c>Cadence.Beacon.Portal</c> startup validation.</summary>
    public static IWebHostBuilder UseTestBeaconPortalKeys(this IWebHostBuilder builder) =>
        builder
            .UseSetting("BEACON_PORTAL_SIGNATURE_SECRET", TestSecurityContext.BeaconPortalSignatureSecret)
            .UseSetting("BEACON_EDGE_INTERNAL_KEY", TestSecurityContext.BeaconEdgeInternalKey)
            .UseSetting("BeaconPortal:ParticipantTokenSecret", TestSecurityContext.BeaconPortalParticipantTokenSecret);
}
