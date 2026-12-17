using System;
using System.Collections.Generic;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Beacon.Edge.Contracts;
using Cadence.Beacon.Portal;

using FluentAssertions;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

using Xunit;

namespace Cadence.Products.Beacon.UnitTests;

public sealed class KeycloakParticipantCredentialVerifierTests
{
    private const string TokenEndpoint = "https://idp.cadence.test/realms/cadence/protocol/openid-connect/token";
    private const string LogoutEndpoint = "https://idp.cadence.test/realms/cadence/protocol/openid-connect/logout";

    [Fact]
    public async Task VerifyAsync_ValidCredentials_PostsDedicatedClientAndTotp_VerifiesSub_AndRevokesRefreshToken()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        EdgeTenantId tenantId = EdgeTenantId.New();
        string subject = EdgeParticipantId.New().ToString();
        string accessToken = MintBackChannelJwt(subject);

        var captured = new List<(Uri Uri, Dictionary<string, string> Form)>();
        using var handler = new StubHttpHandler(async (req, token) =>
        {
            Dictionary<string, string> form = await ReadFormAsync(req, token);
            captured.Add((req.RequestUri!, form));

            if (req.RequestUri!.AbsoluteUri == TokenEndpoint)
            {
                return JsonResponse(HttpStatusCode.OK, new { access_token = accessToken, refresh_token = "ephemeral-refresh-1" });
            }

            return new HttpResponseMessage(HttpStatusCode.NoContent);
        });

        using HttpClient httpClient = new(handler);
        var caller = new ParticipantCallerIdentity(
            ActorId: subject,
            TenantId: tenantId,
            Roles: new HashSet<string>(["participant"], StringComparer.OrdinalIgnoreCase),
            AssignedStudies: new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            ParticipantSubject: subject,
            DisplayName: "Jane Participant",
            PreferredUsername: "participant.jane");
        var httpContext = new DefaultHttpContext();
        httpContext.Items[ParticipantPortalHttpContextKeys.CallerItemKey] = caller;

        var verifier = new KeycloakParticipantCredentialVerifier(
            httpClient,
            Options.Create(new ParticipantSignatureCredentialOptions
            {
                TokenEndpoint = new Uri(TokenEndpoint),
                ClientId = ParticipantSignatureCredentialOptions.DefaultClientId,
                ClientSecret = "confidential-secret", // pragma: allowlist secret
            }),
            NullLogger<KeycloakParticipantCredentialVerifier>.Instance,
            new HttpContextAccessor { HttpContext = httpContext });

        ParticipantCredentialCheckResult result = await verifier.VerifyAsync(
            tenantId, subject, "valid-pass-1!", "123456", ct);

        result.Outcome.Should().Be(ParticipantCredentialCheckOutcome.Verified);
        result.Subject.Should().Be(subject);
        result.DisplayName.Should().Be("Jane Participant");

        captured.Should().HaveCount(2);
        captured[0].Uri.AbsoluteUri.Should().Be(TokenEndpoint);
        captured[0].Form["grant_type"].Should().Be("password");
        captured[0].Form["scope"].Should().Be("openid");
        captured[0].Form["client_id"].Should().Be("cadence-participant-esignature");
        captured[0].Form["client_secret"].Should().Be("confidential-secret");
        captured[0].Form["username"].Should().Be("participant.jane");
        captured[0].Form["password"].Should().Be("valid-pass-1!");
        captured[0].Form["totp"].Should().Be("123456");

        captured[1].Uri.AbsoluteUri.Should().Be(LogoutEndpoint);
        captured[1].Form["client_id"].Should().Be("cadence-participant-esignature");
        captured[1].Form["refresh_token"].Should().Be("ephemeral-refresh-1");
    }

    [Fact]
    public async Task VerifyAsync_MismatchedJwtSub_ReturnsInvalid_AndStillRevokesRefreshToken()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        EdgeTenantId tenantId = EdgeTenantId.New();
        string expectedSubject = EdgeParticipantId.New().ToString();
        string otherSubject = EdgeParticipantId.New().ToString();
        bool logoutCalled = false;

        using var handler = new StubHttpHandler((req, _) =>
        {
            if (req.RequestUri!.AbsoluteUri == TokenEndpoint)
            {
                return Task.FromResult(JsonResponse(
                    HttpStatusCode.OK,
                    new { access_token = MintBackChannelJwt(otherSubject), refresh_token = "ephemeral-refresh-2" }));
            }

            if (req.RequestUri.AbsoluteUri == LogoutEndpoint)
            {
                logoutCalled = true;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent));
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        });

        using HttpClient httpClient = new(handler);
        var verifier = new KeycloakParticipantCredentialVerifier(
            httpClient,
            Options.Create(new ParticipantSignatureCredentialOptions { TokenEndpoint = new Uri(TokenEndpoint) }),
            NullLogger<KeycloakParticipantCredentialVerifier>.Instance);

        ParticipantCredentialCheckResult result = await verifier.VerifyAsync(
            tenantId, expectedSubject, "valid-pass-2!", null, ct);

        result.Outcome.Should().Be(ParticipantCredentialCheckOutcome.Invalid);
        logoutCalled.Should().BeTrue();
    }

    [Fact]
    public async Task VerifyAsync_InvalidGrant_ReturnsInvalid()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using var handler = new StubHttpHandler((_, _) =>
            Task.FromResult(JsonResponse(HttpStatusCode.Unauthorized, new { error = "invalid_grant" })));

        using HttpClient httpClient = new(handler);
        var verifier = new KeycloakParticipantCredentialVerifier(
            httpClient,
            Options.Create(new ParticipantSignatureCredentialOptions { TokenEndpoint = new Uri(TokenEndpoint) }),
            NullLogger<KeycloakParticipantCredentialVerifier>.Instance);

        ParticipantCredentialCheckResult result = await verifier.VerifyAsync(
            EdgeTenantId.New(), EdgeParticipantId.New().ToString(), "wrong-pass", null, ct);

        result.Outcome.Should().Be(ParticipantCredentialCheckOutcome.Invalid);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, "invalid_client")]
    [InlineData(HttpStatusCode.BadRequest, "unauthorized_client")]
    [InlineData(HttpStatusCode.InternalServerError, "server_error")]
    public async Task VerifyAsync_MisconfiguredOrServerError_ReturnsUnavailable(HttpStatusCode statusCode, string errorCode)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using var handler = new StubHttpHandler((_, _) =>
            Task.FromResult(JsonResponse(statusCode, new { error = errorCode })));

        using HttpClient httpClient = new(handler);
        var verifier = new KeycloakParticipantCredentialVerifier(
            httpClient,
            Options.Create(new ParticipantSignatureCredentialOptions { TokenEndpoint = new Uri(TokenEndpoint) }),
            NullLogger<KeycloakParticipantCredentialVerifier>.Instance);

        ParticipantCredentialCheckResult result = await verifier.VerifyAsync(
            EdgeTenantId.New(), EdgeParticipantId.New().ToString(), "any-pass", null, ct);

        result.Outcome.Should().Be(ParticipantCredentialCheckOutcome.Unavailable);
    }

    [Fact]
    public async Task VerifyAsync_TimeoutOrNetworkFailure_ReturnsUnavailable()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using var handler = new StubHttpHandler((_, _) => throw new TaskCanceledException("Simulated HTTP timeout"));

        using HttpClient httpClient = new(handler);
        var verifier = new KeycloakParticipantCredentialVerifier(
            httpClient,
            Options.Create(new ParticipantSignatureCredentialOptions { TokenEndpoint = new Uri(TokenEndpoint) }),
            NullLogger<KeycloakParticipantCredentialVerifier>.Instance);

        ParticipantCredentialCheckResult result = await verifier.VerifyAsync(
            EdgeTenantId.New(), EdgeParticipantId.New().ToString(), "any-pass", null, ct);

        result.Outcome.Should().Be(ParticipantCredentialCheckOutcome.Unavailable);
    }

    [Fact]
    public void TryResolveTokenEndpoint_HandlesExplicitAuthorityDiscoveryAndMalformedValues()
    {
        ParticipantSignatureCredentialOptions.TryResolveTokenEndpoint(
            "https://idp.example/custom/token",
            "https://idp.example/realms/cadence",
            out Uri? explicitUri).Should().BeTrue();
        explicitUri!.AbsoluteUri.Should().Be("https://idp.example/custom/token");

        ParticipantSignatureCredentialOptions.TryResolveTokenEndpoint(
            null,
            "https://idp.example/realms/cadence/",
            out Uri? derivedUri).Should().BeTrue();
        derivedUri!.AbsoluteUri.Should().Be("https://idp.example/realms/cadence/protocol/openid-connect/token");

        ParticipantSignatureCredentialOptions.TryResolveTokenEndpoint(
            "ftp://invalid.example/token",
            "https://idp.example/realms/cadence",
            out Uri? rejectedUri).Should().BeFalse();
        rejectedUri.Should().BeNull();
    }

    private static string MintBackChannelJwt(string subject)
    {
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes("cadence-unit-test-backchannel-signing-key-0123456789")); // pragma: allowlist secret
        var descriptor = new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity([new Claim("sub", subject)]),
            SigningCredentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256),
        };
        var handler = new JwtSecurityTokenHandler();
        return handler.WriteToken(handler.CreateToken(descriptor));
    }

    private static HttpResponseMessage JsonResponse(HttpStatusCode status, object payload) =>
        new(status)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json"),
        };

    private static async Task<Dictionary<string, string>> ReadFormAsync(HttpRequestMessage request, CancellationToken ct)
    {
        string body = await request.Content!.ReadAsStringAsync(ct);
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string pair in body.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            int idx = pair.IndexOf('=', StringComparison.Ordinal);
            if (idx > 0)
            {
                string key = Uri.UnescapeDataString(pair[..idx].Replace('+', ' '));
                string val = Uri.UnescapeDataString(pair[(idx + 1)..].Replace('+', ' '));
                result[key] = val;
            }
        }

        return result;
    }

    private sealed class StubHttpHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            responder(request, cancellationToken);
    }
}
