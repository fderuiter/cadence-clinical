using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Signatures;
using Cadence.Core.GxP.Time;
using Cadence.Testing;

using FluentAssertions;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

using Xunit;

namespace Cadence.UnitTests.Core;

/// <summary>
/// Unit tests for keyed HMAC-SHA256 e-signature receipts, key rotation, tamper detection, and fail-closed
/// startup validation in <see cref="GxPESignatureService"/> and <see cref="ConfiguredGxPSignatureKeyProvider"/>.
/// </summary>
[Trait("Category", "Unit")]
public sealed class GxPESignatureHmacTests
{
    private const string KeyV1 = "gxp-esign-hmac-key-v1-0123456789abcdef0123456789abcdef"; // pragma: allowlist secret
    private const string KeyV2 = "gxp-esign-hmac-key-v2-fedcba9876543210fedcba9876543210"; // pragma: allowlist secret

    [Fact]
    [KernelRule("K-TRUTH-1")]
    [GxPRequirement("SRS-SYS-005")]
    public async Task KeyedHmacReceipt_SupportsRotation_DetectsSingleByteTampering_AndPersistsToStore()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var clock = new FakeGxPClock(new DateTimeOffset(2026, 12, 9, 14, 0, 0, TimeSpan.Zero));
        var sharedReceiptStore = new InMemoryGxPSignatureReceiptStore();

        // 1. Issue receipt under active key v1.
        IConfiguration configV1 = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["GXP_ESIGN_HMAC_KEY_ID"] = "v1",
                ["GXP_ESIGN_HMAC_KEY"] = KeyV1,
            })
            .Build();

        using ServiceProvider providerV1 = new ServiceCollection()
            .AddSingleton<IConfiguration>(configV1)
            .AddSingleton<IGxPClock>(clock)
            .AddCadenceCoreGxP()
            .AddSingleton<IGxPSignatureReceiptStore>(sharedReceiptStore)
            .BuildServiceProvider();

        IGxPESignatureService signerV1 = providerV1.GetRequiredService<IGxPESignatureService>();
        var tenantId = ClinicalTenantId.New();

        GxPSignatureReceipt receiptV1 = signerV1.Sign(new GxPSignatureRequest(
            tenantId,
            "user-pi-01",
            "Dr. Elena Vance, MD",
            "APPROVE",
            "CasebookForm",
            "form-42",
            3,
            "sha256:abc123",
            "Principal investigator sign-off",
            SignatureTokenId: "jti-token-v1-001"));

        receiptV1.KeyId.Should().Be("v1");
        receiptV1.SignatureTokenId.Should().Be("jti-token-v1-001");
        receiptV1.SignatureHash.Should().MatchRegex("^[0-9a-f]{64}$");

        signerV1.Verify(receiptV1, "sha256:abc123", 3).Should().BeTrue();
        (await signerV1.VerifyPersistedAsync(receiptV1.SignatureId, "sha256:abc123", 3, ct)).Should().BeTrue();

        // 2. Single-byte / field tampering must fail verification.
        signerV1.Verify(receiptV1, "sha256:abc124", 3).Should().BeFalse("tampered payload digest");
        signerV1.Verify(receiptV1, "sha256:abc123", 4).Should().BeFalse("tampered revision");
        signerV1.Verify(receiptV1 with { KeyId = "v2" }, "sha256:abc123", 3).Should().BeFalse("tampered kid");
        signerV1.Verify(receiptV1 with { SignatureTokenId = "jti-forged" }, "sha256:abc123", 3).Should().BeFalse("tampered jti");
        signerV1.Verify(receiptV1 with { SignerDisplayName = "Dr. Forged" }, "sha256:abc123", 3).Should().BeFalse("tampered display name");
        signerV1.Verify(receiptV1 with { ReasonForChange = "Forged reason" }, "sha256:abc123", 3).Should().BeFalse("tampered reason");

        char flipped = receiptV1.SignatureHash[0] == '0' ? '1' : '0';
        string tamperedMac = flipped + receiptV1.SignatureHash[1..];
        signerV1.Verify(receiptV1 with { SignatureHash = tamperedMac }, "sha256:abc123", 3).Should().BeFalse("single-char MAC flip");

        // 3. Rotate active key to v2 while keeping v1 in keyring; both v1 and v2 receipts verify.
        IConfiguration configV2 = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["GXP_ESIGN_HMAC_KEY_ID"] = "v2",
                ["GXP_ESIGN_HMAC_KEY"] = KeyV2,
                ["GXP_ESIGN_HMAC_KEYS"] = $"v1={KeyV1};v2={KeyV2}",
            })
            .Build();

        using ServiceProvider providerV2 = new ServiceCollection()
            .AddSingleton<IConfiguration>(configV2)
            .AddSingleton<IGxPClock>(clock)
            .AddCadenceCoreGxP()
            .AddSingleton<IGxPSignatureReceiptStore>(sharedReceiptStore)
            .BuildServiceProvider();

        IGxPESignatureService signerV2 = providerV2.GetRequiredService<IGxPESignatureService>();
        signerV2.Verify(receiptV1, "sha256:abc123", 3).Should().BeTrue("v1 receipt remains verifiable after rotating to v2");
        (await signerV2.VerifyPersistedAsync(receiptV1.SignatureId, "sha256:abc123", 3, ct)).Should().BeTrue();

        GxPSignatureReceipt receiptV2 = signerV2.Sign(new GxPSignatureRequest(
            tenantId,
            "user-pi-01",
            "Dr. Elena Vance, MD",
            "APPROVE",
            "CasebookForm",
            "form-42",
            4,
            "sha256:def456",
            "Follow-up sign-off after rotation",
            SignatureTokenId: "jti-token-v2-002"));

        receiptV2.KeyId.Should().Be("v2");
        signerV2.Verify(receiptV2, "sha256:def456", 4).Should().BeTrue();
        signerV1.Verify(receiptV2, "sha256:def456", 4).Should().BeFalse("old service without v2 key must reject v2 receipt");
    }

    [Fact]
    [GxPRequirement("SRS-SYS-005")]
    public async Task StartupCheck_FailsClosedInProductionWhenUnconfigured_AndPassesWhenConfiguredOrInDevelopment()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        IConfiguration emptyConfig = new ConfigurationBuilder().Build();
        var unconfiguredProvider = new ConfiguredGxPSignatureKeyProvider(emptyConfig);

        // Production without key -> throws InvalidOperationException.
        var prodCheck = new GxPSignatureKeyStartupCheck(unconfiguredProvider, new StubHostEnvironment(Environments.Production));
        Func<Task> prodStart = () => prodCheck.StartAsync(ct);
        await prodStart.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*GXP_ESIGN_HMAC_KEY*");

        // Development without key -> allowed (uses dev fallback).
        var devCheck = new GxPSignatureKeyStartupCheck(unconfiguredProvider, new StubHostEnvironment(Environments.Development));
        await devCheck.StartAsync(ct);

        // Production with explicit key -> passes.
        IConfiguration configured = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["GXP_ESIGN_HMAC_KEY"] = KeyV1,
                ["GXP_ESIGN_HMAC_KEY_ID"] = "prod-k1",
            })
            .Build();
        var configuredProvider = new ConfiguredGxPSignatureKeyProvider(configured);
        configuredProvider.IsExplicitlyConfigured.Should().BeTrue();
        var prodConfiguredCheck = new GxPSignatureKeyStartupCheck(configuredProvider, new StubHostEnvironment(Environments.Production));
        await prodConfiguredCheck.StartAsync(ct);
    }

    [Fact]
    [GxPRequirement("SRS-SYS-005")]
    public void Verify_RejectsReceiptForgedWithUnkeyedSha256OverPublicFields()
    {
        var clock = new FakeGxPClock(new DateTimeOffset(2026, 12, 9, 14, 30, 0, TimeSpan.Zero));
        IConfiguration config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["GXP_ESIGN_HMAC_KEY_ID"] = "v1",
                ["GXP_ESIGN_HMAC_KEY"] = KeyV1,
            })
            .Build();

        using ServiceProvider provider = new ServiceCollection()
            .AddSingleton<IConfiguration>(config)
            .AddSingleton<IGxPClock>(clock)
            .AddCadenceCoreGxP()
            .BuildServiceProvider();

        IGxPESignatureService service = provider.GetRequiredService<IGxPESignatureService>();
        var tenantId = ClinicalTenantId.New();

        GxPSignatureReceipt genuine = service.Sign(new GxPSignatureRequest(
            tenantId,
            "user-pi-02",
            "Dr. Ada Lovelace",
            "APPROVE",
            "CasebookForm",
            "form-99",
            2,
            "sha256:genuine-payload",
            "Legitimate sign-off",
            SignatureTokenId: "jti-genuine-99"));

        string publicPayload = string.Join(
            '|',
            genuine.SignatureId.ToString("D"),
            genuine.TenantId.Value.ToString("D"),
            genuine.SignerId,
            genuine.Intent,
            genuine.TargetEntity,
            genuine.TargetEntityKey,
            genuine.TargetRevision.ToString(System.Globalization.CultureInfo.InvariantCulture),
            genuine.RecordDigest,
            genuine.SignedAtUtc.ToString("O", System.Globalization.CultureInfo.InvariantCulture));
        string unkeyedSha256 = Convert.ToHexStringLower(
            System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(publicPayload)));

        GxPSignatureReceipt forged = genuine with { SignatureHash = unkeyedSha256 };
        service.Verify(forged, "sha256:genuine-payload", 2)
            .Should().BeFalse("receipts computed with unkeyed SHA-256 over public fields must be rejected");
    }

    [Theory]
    [InlineData("too-short-key")]
    [InlineData("0123456789012345678901234567890")] // 31 chars
    [GxPRequirement("SRS-SYS-005")]
    public void ConfiguredKeyProvider_RejectsPrimaryOrRotatedSecretsShorterThanMinimumLength(string shortSecret)
    {
        IConfiguration shortPrimary = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["GXP_ESIGN_HMAC_KEY"] = shortSecret,
            })
            .Build();

        Action buildPrimary = () => _ = new ConfiguredGxPSignatureKeyProvider(shortPrimary);
        buildPrimary.Should().Throw<InvalidOperationException>()
            .WithMessage($"*{ConfiguredGxPSignatureKeyProvider.MinimumSecretLength}*");

        IConfiguration shortRotated = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["GXP_ESIGN_HMAC_KEY"] = KeyV1,
                ["GXP_ESIGN_HMAC_KEYS"] = $"v0={shortSecret}",
            })
            .Build();

        Action buildRotated = () => _ = new ConfiguredGxPSignatureKeyProvider(shortRotated);
        buildRotated.Should().Throw<InvalidOperationException>()
            .WithMessage($"*{ConfiguredGxPSignatureKeyProvider.MinimumSecretLength}*");
    }

    private sealed class StubHostEnvironment(string environmentName) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = environmentName;
        public string ApplicationName { get; set; } = "Cadence.UnitTests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
