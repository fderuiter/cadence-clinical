using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Platform.Host;
using Cadence.Security.Authentication;
using Cadence.Testing;

using FluentAssertions;

using Xunit;

namespace Cadence.UnitTests.PlatformHost;

/// <summary>
/// Unit tests for <see cref="KernelLockClient"/> HTTP lock readiness and hard-lock delegation.
/// </summary>
public sealed class KernelLockClientTests
{
    private sealed class StubHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        public HttpRequestMessage? LastRequest { get; private set; }
        public string? LastBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastRequest = request;
            if (request.Content is not null)
            {
                LastBody = await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            }

            return responder(request);
        }
    }

    [Fact]
    [KernelRule("K-TRUTH-1")]
    public async Task GetLockReadinessAsync_ParsesAuthoritativeKernelPayload()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();

        var handler = new StubHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(
                """
                {
                  "ready_for_lock": false,
                  "open_query_count": 3,
                  "unsigned_form_count": 2,
                  "unverified_value_count": 1,
                  "unopened_visit_count": 0,
                  "missing_required_item_count": 0,
                  "open_error_finding_count": 1,
                  "screening_enrollment_count": 2,
                  "pending_scheduled_visit_count": 0,
                  "unreviewed_value_count": 0
                }
                """,
                Encoding.UTF8,
                "application/json"),
        });

        using var http = new HttpClient(handler) { BaseAddress = new Uri("http://localhost:5000") };
        var client = new KernelLockClient(http);

        GxPKernelLockReadiness readiness = await client.GetLockReadinessAsync(tenantKey, studyKey, ct);
        readiness.IsAvailable.Should().BeTrue();
        readiness.ReadyForLock.Should().BeFalse();
        readiness.OpenQueryCount.Should().Be(3);
        readiness.UnsignedFormCount.Should().Be(2);
        readiness.UnverifiedValueCount.Should().Be(1);
        readiness.OpenErrorFindingCount.Should().Be(1);
        readiness.ScreeningEnrollmentCount.Should().Be(2);
        handler.LastRequest!.RequestUri!.PathAndQuery.Should().Be(
            $"/api/v1/kernel/studies/study%3A{studyKey.Value:D}/locks/readiness?milestone=FinalDatabaseLock");
    }

    [Fact]
    [KernelRule("K-TRUTH-1")]
    public async Task GetLockReadinessAsync_FailsClosed_OnNonSuccessStatus()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var handler = new StubHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        using var http = new HttpClient(handler) { BaseAddress = new Uri("http://localhost:5000") };
        var client = new KernelLockClient(http);

        GxPKernelLockReadiness readiness = await client.GetLockReadinessAsync(ClinicalTenantId.New(), ClinicalStudyId.New(), ct);
        readiness.IsAvailable.Should().BeFalse();
        readiness.ReadyForLock.Should().BeFalse();
        readiness.FailureReason.Should().Contain("503");
    }

    [Fact]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-PROV-1")]
    public async Task ApplyStudyLockAsync_PostsHardLockWithForwardedGovernanceHeaders()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();

        var handler = new StubHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.Created)
        {
            Content = new StringContent("{\"lock_id\":\"lock-1\"}", Encoding.UTF8, "application/json"),
        });

        using var http = new HttpClient(handler) { BaseAddress = new Uri("http://localhost:5000") };
        var client = new KernelLockClient(http);

        GxPKernelApplyLockResult result = await client.ApplyStudyLockAsync(
            tenantKey,
            studyKey,
            "Final database lock",
            "idem-lock-001",
            "sig-token-xyz",
            ct);

        result.Succeeded.Should().BeTrue();
        handler.LastRequest!.Method.Should().Be(HttpMethod.Post);
        handler.LastRequest.RequestUri!.PathAndQuery.Should().Be("/api/v1/kernel/locks");
        handler.LastRequest.Headers.GetValues("Idempotency-Key").Should().ContainSingle("idem-lock-001");
        handler.LastRequest.Headers.GetValues("X-Change-Reason").Should().ContainSingle("Final database lock");
        handler.LastRequest.Headers.GetValues(GatewayHeaders.SigToken).Should().ContainSingle("sig-token-xyz");
        handler.LastBody.Should().Contain("\"kind\":\"Locked\"");
        handler.LastBody.Should().Contain($"\"study_ref\":\"study:{studyKey.Value:D}\"");
    }
}
