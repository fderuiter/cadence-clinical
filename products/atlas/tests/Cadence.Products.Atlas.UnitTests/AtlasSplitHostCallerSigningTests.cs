using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Security;
using Cadence.Security.Authentication;
using Cadence.Security.Rbac;
using Cadence.Testing;
using Cadence.Testing.Security;

using FluentAssertions;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using Xunit;

namespace Cadence.Products.Atlas.UnitTests;

/// <summary>
/// Unit tests wiring <see cref="GxPProductKernelCallerHandler"/> directly into
/// <see cref="GatewayAuthenticationHandler"/> to verify HMAC-SHA256 signing of <c>X-Change-Reason</c>
/// (ASCII and UTF-8 via RFC 8187) and <c>X-Sig-Token</c>, backward-compatible header extraction,
/// duplicate-header prevention, and rejection of unsigned or tampered headers.
/// </summary>
[Trait("Category", "Unit")]
public sealed class AtlasSplitHostCallerSigningTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 16, 10, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("Delegate eCRF entry to CRC", "sig-token-ascii-001")]
    [InlineData("IRB approval — signed (日本語) & verified", "sig-token-utf8-002")]
    [GxPRequirement("ATLA-FEAT-751")]
    [GxPRequirement("ATLA-FEAT-753")]
    public async Task GxPProductKernelCallerHandler_TypedOptions_SignsChangeReasonAndSigToken_VerifiedByGatewayAuth(
        string changeReason,
        string sigToken)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        HttpRequestMessage? captured = null;
        using HttpClient client = CreateSignedKernelClient(req => captured = req);

        using var request = new HttpRequestMessage(HttpMethod.Post, "https://kernel.internal/api/v1/kernel/grants");
        request.Options.Set(GxPKernelRequestOptions.ChangeReason, changeReason);
        request.Options.Set(GxPKernelRequestOptions.SigToken, sigToken);
        // Simulate stale unsigned headers that must be stripped before signing.
        request.Headers.TryAddWithoutValidation(GatewayHeaders.ChangeReason, "stale-unsigned-reason");
        request.Headers.TryAddWithoutValidation(GatewayHeaders.SigToken, "stale-sig-token");

        using HttpResponseMessage resp = await client.SendAsync(request, ct);
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        captured.Should().NotBeNull();

        captured!.Headers.GetValues(GatewayHeaders.ChangeReason).Should().ContainSingle()
            .Which.Should().Be(ChangeReasonHeader.Encode(changeReason));
        captured.Headers.GetValues(GatewayHeaders.SigToken).Should().ContainSingle()
            .Which.Should().Be(sigToken);

        (AuthenticateResult authResult, Principal? principal) = await VerifyWithGatewayAuthAsync(captured);
        authResult.Succeeded.Should().BeTrue(authResult.Failure?.Message);
        principal.Should().NotBeNull();
        principal!.UserId.Should().Be("pi-sign@atlas.test");
        principal.TenantId.Should().Be(TestSecurityContext.TenantCode);
        principal.ChangeReason.Should().Be(changeReason);
    }

    [Fact]
    [GxPRequirement("ATLA-FEAT-751")]
    [GxPRequirement("PLAT-FEAT-701")]
    public async Task GxPProductKernelCallerHandler_PreAttachedHeaders_BackwardCompatibleWithKernelLockClient()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        HttpRequestMessage? captured = null;
        using HttpClient client = CreateSignedKernelClient(req => captured = req);

        const string lockReason = "Final database lock — sponsor sign-off";
        const string lockSigToken = "sig-lock-compat-99";
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://kernel.internal/api/v1/kernel/locks");
        request.Headers.TryAddWithoutValidation(GatewayHeaders.ChangeReason, lockReason);
        request.Headers.TryAddWithoutValidation(GatewayHeaders.SigToken, lockSigToken);

        using HttpResponseMessage resp = await client.SendAsync(request, ct);
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        captured.Should().NotBeNull();

        captured!.Headers.GetValues(GatewayHeaders.ChangeReason).Should().ContainSingle()
            .Which.Should().Be(ChangeReasonHeader.Encode(lockReason));
        captured.Headers.GetValues(GatewayHeaders.SigToken).Should().ContainSingle()
            .Which.Should().Be(lockSigToken);

        (AuthenticateResult authResult, Principal? principal) = await VerifyWithGatewayAuthAsync(captured);
        authResult.Succeeded.Should().BeTrue(authResult.Failure?.Message);
        principal!.ChangeReason.Should().Be(lockReason);
    }

    [Fact]
    [GxPRequirement("ATLA-FEAT-751")]
    public async Task GatewayAuthenticationHandler_RejectsTamperedOrUnsignedChangeReasonHeader()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        HttpRequestMessage? captured = null;
        using HttpClient client = CreateSignedKernelClient(req => captured = req);

        using var request = new HttpRequestMessage(HttpMethod.Post, "https://kernel.internal/api/v1/kernel/grants");
        request.Options.Set(GxPKernelRequestOptions.ChangeReason, "Original signed reason");
        using HttpResponseMessage resp = await client.SendAsync(request, ct);
        resp.StatusCode.Should().Be(HttpStatusCode.OK);

        // Mutate X-Change-Reason after signing to simulate an unsigned/tampered header.
        captured!.Headers.Remove(GatewayHeaders.ChangeReason);
        captured.Headers.TryAddWithoutValidation(GatewayHeaders.ChangeReason, "Tampered unsigned reason");

        (AuthenticateResult authResult, _) = await VerifyWithGatewayAuthAsync(captured);
        authResult.Succeeded.Should().BeFalse("tampered or unsigned X-Change-Reason must fail HMAC verification");
    }

    private static HttpClient CreateSignedKernelClient(Action<HttpRequestMessage> onSend)
    {
        var inboundContext = new DefaultHttpContext();
        var callerPrincipal = new Principal
        {
            UserId = "pi-sign@atlas.test",
            TenantId = TestSecurityContext.TenantCode,
            Roles = ["principal_investigator"],
            RawRoles = ["principal_investigator"],
            AssignedSites = ["SITE-01"],
            AssignedStudies = ["STUDY-01"],
            TenantReadOnly = false,
            ProductFamilies = [],
        };
        inboundContext.Items[GatewayAuthenticationHandler.PrincipalItemKey] = callerPrincipal;
        inboundContext.User = new ClaimsPrincipal(
            new ClaimsIdentity(
                [new Claim(ClaimTypes.NameIdentifier, callerPrincipal.UserId)],
                GatewayAuthenticationHandler.SchemeName));

        var accessor = new HttpContextAccessor { HttpContext = inboundContext };
        var authOptions = new StaticOptionsMonitor<GatewayAuthenticationOptions>(
            new GatewayAuthenticationOptions { GatewaySecret = TestSecurityContext.GatewaySecret });
        var clock = new FixedTestGxPClock(FixedNow);

        var handler = new GxPProductKernelCallerHandler(accessor, authOptions, clock)
        {
            InnerHandler = new DelegateHttpMessageHandler((req, _) =>
            {
                onSend(req);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
            }),
        };

        return new HttpClient(handler);
    }

    private static async Task<(AuthenticateResult Result, Principal? Principal)> VerifyWithGatewayAuthAsync(
        HttpRequestMessage outboundRequest)
    {
        var serverContext = new DefaultHttpContext();
        foreach (KeyValuePair<string, IEnumerable<string>> header in outboundRequest.Headers)
        {
            serverContext.Request.Headers[header.Key] = header.Value.ToArray();
        }

        var optionsMonitor = new StaticOptionsMonitor<GatewayAuthenticationOptions>(
            new GatewayAuthenticationOptions
            {
                GatewaySecret = TestSecurityContext.GatewaySecret,
                AllowedClockSkew = TimeSpan.FromMinutes(2),
                TimeProvider = new FixedTestTimeProvider(FixedNow),
            });
        var authHandler = new GatewayAuthenticationHandler(
            optionsMonitor,
            NullLoggerFactory.Instance,
            UrlEncoder.Default);

        await authHandler.InitializeAsync(
            new AuthenticationScheme(
                GatewayAuthenticationHandler.SchemeName,
                displayName: null,
                typeof(GatewayAuthenticationHandler)),
            serverContext);

        AuthenticateResult result = await authHandler.AuthenticateAsync();
        Principal? principal = serverContext.Items.TryGetValue(GatewayAuthenticationHandler.PrincipalItemKey, out object? item)
            ? item as Principal
            : null;
        return (result, principal);
    }

    private sealed class StaticOptionsMonitor<T>(T currentValue) : IOptionsMonitor<T>
    {
        public T CurrentValue => currentValue;

        public T Get(string? name) => currentValue;

        public IDisposable? OnChange(Action<T, string?> listener) => null;
    }

    private sealed class FixedTestTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
