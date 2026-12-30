using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Notifications;
using Cadence.Kernel.Persistence.Commands;
using Cadence.Kernel.Persistence.Notifications;
using Cadence.Kernel.Persistence.Outbox;
using Cadence.Kernel.Persistence.Tenancy;
using Cadence.Kernel.References;
using Cadence.Kernel.Tenancy;
using Cadence.Kernel.Time;
using Cadence.Security.Authentication;
using Cadence.Testing;
using Cadence.Testing.Hosting;
using Cadence.Testing.Security;
using Cadence.TestSupport.Kernel.Protocol;

using FluentAssertions;

using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

using Xunit;

namespace Cadence.IntegrationTests.Kernel;

/// <summary>
/// Live PostgreSQL 18 integration tests closing BC-12 Cadence Workspace requirements:
/// <list type="bullet">
/// <item><c>WORK-FEAT-776</c>: Independent per-recipient deferred notification delivery tracking, exponential backoff, terminal failure, competing worker claim protection, and authorized operational queries.</item>
/// <item><c>WORK-FEAT-777</c>: Authorized atomic outbox quarantine requeue with audit attribution, aggregate stream unblocking, competing claim <c>409 Conflict</c>, and unauthorized <c>403 Forbidden</c> denial.</item>
/// </list>
/// </summary>
[Trait("Category", "Integration")]
[Trait("Database", "Postgres")]
public sealed class KernelDeferredNotificationsAndOutboxRequeuePostgresTests(KernelPostgresFixture fixture)
    : IClassFixture<KernelPostgresFixture>
{
    private readonly KernelProtocolScenario _scenario = new(fixture);

    [Fact(DisplayName = "WORK-FEAT-776: Independent recipient outcomes, retry backoff, terminal failure, and competing worker claims")]
    public async Task DeferredNotifications_IndependentRecipientOutcomes_BackoffAndTerminalFailure()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;

        var tenantId = TenantId.New();
        var tenantCode = $"T-N776-{Guid.NewGuid():N}"[..16];
        await _scenario.OkAsync(
            new ProvisionTenant(tenantId, tenantCode, "Notifications 776 Tenant", KernelProtocolScenario.Key(), KernelProtocolScenario.Reason),
            ct);

        var contexts = fixture.TenantContexts;
        var store = new KernelEligibleNotificationStore(contexts);
        var now = KernelTimestamps.ToStoredPrecision(fixture.Clock.UtcNow);
        var eventId = Guid.CreateVersion7(now);
        var subject = NodeRef.For(ObservationId.New(), 1);

        var recipientA = new EligibleNotificationDelivery(
            Guid.CreateVersion7(now),
            tenantId,
            ClinicalNotificationSubscriptionId.New(now),
            eventId,
            "EconsentReconsentRequired",
            subject,
            1,
            NotificationChannelKind.Webhook,
            "https://site101.example.test/webhooks/healthy",
            now,
            $"sub-a|{eventId:D}",
            MaxAttempts: 3);

        var recipientB = new EligibleNotificationDelivery(
            Guid.CreateVersion7(now),
            tenantId,
            ClinicalNotificationSubscriptionId.New(now),
            eventId,
            "EconsentReconsentRequired",
            subject,
            1,
            NotificationChannelKind.Webhook,
            "https://safety.example.test/webhooks/failing",
            now,
            $"sub-b|{eventId:D}",
            MaxAttempts: 3);

        (await store.TryRecordEligibleAsync(recipientA, ct)).Should().BeTrue();
        (await store.TryRecordEligibleAsync(recipientB, ct)).Should().BeTrue();

        var channelDispatcher = new StubChannelDispatcher(d =>
            d.Endpoint.Contains("healthy", StringComparison.Ordinal)
                ? NotificationDispatchResult.Delivered()
                : NotificationDispatchResult.TransientFailure("HTTP 503 Upstream timeout"));

        var dispatcher = new KernelNotificationDispatcher(
            contexts,
            channelDispatcher,
            fixture.Clock,
            NullLogger<KernelNotificationDispatcher>.Instance);

        // Pass 1: Recipient A succeeds; Recipient B fails transiently and is scheduled for retry.
        var pass1 = await dispatcher.DispatchTenantAsync(tenantId, 10, "worker-1", ct);
        pass1.Delivered.Should().Be(1);
        pass1.Retried.Should().Be(1);
        pass1.FailedTerminal.Should().Be(0);

        var afterPass1 = await store.ListOperationalAsync(tenantId, new NotificationDeliveryQuery(Limit: 10), ct);
        var stateA = afterPass1.Items.Single(i => i.DeliveryId == recipientA.DeliveryId);
        var stateB = afterPass1.Items.Single(i => i.DeliveryId == recipientB.DeliveryId);

        stateA.Status.Should().Be(NotificationDeliveryStatus.Delivered);
        stateA.Attempts.Should().Be(1);
        stateA.DeliveredAt.Should().NotBeNull();
        stateA.LastError.Should().BeNull();

        stateB.Status.Should().Be(NotificationDeliveryStatus.RetryScheduled);
        stateB.Attempts.Should().Be(1);
        stateB.NextAttemptAt.Should().Be(now + TimeSpan.FromSeconds(2));
        stateB.FailedAt.Should().BeNull();
        stateB.LastError.Should().Contain("503");

        // Pass 2 (after 2s backoff): Recipient B fails attempt 2/3 -> RetryScheduled (+4s).
        fixture.Clock.Advance(TimeSpan.FromSeconds(3));
        var pass2 = await dispatcher.DispatchTenantAsync(tenantId, 10, "worker-1", ct);
        pass2.Delivered.Should().Be(0);
        pass2.Retried.Should().Be(1);
        pass2.FailedTerminal.Should().Be(0);

        // Pass 3 (after 4s backoff): Recipient B exhausts max_attempts (3/3) -> FailedTerminal.
        fixture.Clock.Advance(TimeSpan.FromSeconds(5));
        var pass3 = await dispatcher.DispatchTenantAsync(tenantId, 10, "worker-1", ct);
        pass3.Delivered.Should().Be(0);
        pass3.Retried.Should().Be(0);
        pass3.FailedTerminal.Should().Be(1);

        var afterPass3 = await store.ListOperationalAsync(tenantId, new NotificationDeliveryQuery(Limit: 10), ct);
        var finalA = afterPass3.Items.Single(i => i.DeliveryId == recipientA.DeliveryId);
        var finalB = afterPass3.Items.Single(i => i.DeliveryId == recipientB.DeliveryId);

        finalA.Status.Should().Be(NotificationDeliveryStatus.Delivered);
        finalB.Status.Should().Be(NotificationDeliveryStatus.FailedTerminal);
        finalB.Attempts.Should().Be(3);
        finalB.FailedAt.Should().NotBeNull();
        finalB.NextAttemptAt.Should().BeNull();
        finalB.LastError.Should().Contain("503");

        // Competing worker claim check: stage one pending delivery and race two claims.
        var racedNow = KernelTimestamps.ToStoredPrecision(fixture.Clock.UtcNow);
        var racedDelivery = new EligibleNotificationDelivery(
            Guid.CreateVersion7(racedNow),
            tenantId,
            ClinicalNotificationSubscriptionId.New(racedNow),
            Guid.CreateVersion7(racedNow),
            "ProtocolAmendmentPublished",
            NodeRef.For(ObservationId.New(), 2),
            2,
            NotificationChannelKind.InProcess,
            "inprocess://audit",
            racedNow,
            $"raced|{Guid.NewGuid():N}",
            MaxAttempts: 5);
        (await store.TryRecordEligibleAsync(racedDelivery, ct)).Should().BeTrue();

        var claims = await Task.WhenAll(
            dispatcher.ClaimDueDeliveriesAsync(tenantId, 10, "worker-a", ct),
            dispatcher.ClaimDueDeliveriesAsync(tenantId, 10, "worker-b", ct));
        var allClaimedIds = claims.SelectMany(c => c).Select(d => d.DeliveryId).ToList();
        allClaimedIds.Should().ContainSingle().Which.Should().Be(racedDelivery.DeliveryId);
    }

    [Fact(DisplayName = "WORK-FEAT-776 & WORK-FEAT-777: Operational endpoints enforce authority, requeue unblocks stream, and competing requeue returns 409")]
    public async Task OperationalEndpoints_EnforceAuthority_RequeueUnblocksStream_AndCompetingClaimReturns409()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;

        var tenantId = TenantId.New();
        var tenantCode = $"T-N777-{Guid.NewGuid():N}"[..16];
        const string operatorUser = "ops-admin@notifications.test";
        const string nonOperatorUser = "viewer@notifications.test";

        await _scenario.OkAsync(
            new ProvisionTenant(tenantId, tenantCode, "Notifications 777 Tenant", KernelProtocolScenario.Key(), KernelProtocolScenario.Reason),
            ct);
        await _scenario.OkAsync(
            new IssueGrant(tenantId, GrantId.New(), Actor.Person(operatorUser), "core.operations.manage", null, AuthorityScope.Tenant(), fixture.Clock.Advance(TimeSpan.FromSeconds(1)), null, false, KernelProtocolScenario.Key(), "Grant operations manage authority"),
            ct);
        await _scenario.OkAsync(
            new IssueGrant(tenantId, GrantId.New(), Actor.Person(nonOperatorUser), "core.operations.read", null, AuthorityScope.Tenant(), fixture.Clock.Advance(TimeSpan.FromSeconds(1)), null, false, KernelProtocolScenario.Key(), "Grant read-only authority"),
            ct);

        // Drain TenantProvisioned so only our target aggregate stream events remain.
        fixture.Publisher.Reset();
        await fixture.OutboxRelay.RelayBatchAsync(10_000, ct);
        fixture.Publisher.Reset();

        // Stage one eligible delivery for operational endpoint verification.
        var contexts = fixture.TenantContexts;
        var deliveryStore = new KernelEligibleNotificationStore(contexts);
        var stageNow = KernelTimestamps.ToStoredPrecision(fixture.Clock.UtcNow);
        var stagedDelivery = new EligibleNotificationDelivery(
            Guid.CreateVersion7(stageNow),
            tenantId,
            ClinicalNotificationSubscriptionId.New(stageNow),
            Guid.CreateVersion7(stageNow),
            "QueryOpened",
            NodeRef.For(ObservationId.New(), 1),
            1,
            NotificationChannelKind.Webhook,
            "https://edc.example.test/hook",
            stageNow,
            $"ops-view|{Guid.NewGuid():N}",
            Status: NotificationDeliveryStatus.FailedTerminal,
            Attempts: 5,
            MaxAttempts: 5,
            FailedAt: stageNow,
            LastError: "Max retries exhausted: TLS handshake failed");
        (await deliveryStore.TryRecordEligibleAsync(stagedDelivery, ct)).Should().BeTrue();

        // Enqueue two events on the SAME aggregate stream (Organization) and quarantine the first via MaxAttempts failure.
        var orgId = OrganizationId.New();
        var orgCode = $"ORG-{Guid.NewGuid():N}"[..12];
        (await fixture.Sender.SendAsync(
            new RegisterOrganization(tenantId, orgId, orgCode, "Initial Org", OrganizationKind.Sponsor, KernelProtocolScenario.Key(), KernelProtocolScenario.Reason),
            cancellationToken: ct)).IsSuccess.Should().BeTrue();

        var dependentEventId = Guid.CreateVersion7(fixture.Clock.Advance(TimeSpan.FromSeconds(1)));
        await using (var adminDb = fixture.CreateAdminContext())
        {
            var firstOutbox = await adminDb.OutboxMessages.AsNoTracking()
                .SingleAsync(o => o.TenantId == tenantId && o.Type == "OrganizationRegistered", ct);
            using var writes = adminDb.PermitPipelineWrites();
            adminDb.OutboxMessages.Add(new OutboxMessageRecord
            {
                Id = Guid.CreateVersion7(fixture.Clock.Advance(TimeSpan.FromSeconds(1))),
                EventId = dependentEventId,
                TenantId = tenantId,
                StreamKey = firstOutbox.StreamKey,
                Type = "OrganizationFollowUp",
                Envelope = firstOutbox.Envelope.Replace(firstOutbox.EventId.ToString("D"), dependentEventId.ToString("D"), StringComparison.Ordinal).Replace("OrganizationRegistered", "OrganizationFollowUp", StringComparison.Ordinal),
                EnqueuedAt = KernelTimestamps.ToStoredPrecision(fixture.Clock.UtcNow),
                Attempts = 0,
            });
            await adminDb.SaveChangesAsync(ct);
        }

        fixture.Publisher.Fail = e => e.Tenant == tenantId && e.Type == "OrganizationRegistered";
        for (var attempt = 0; attempt < KernelOutboxRelay.MaxAttempts; attempt++)
        {
            await fixture.OutboxRelay.RelayBatchAsync(100, ct);
            fixture.Clock.Advance(TimeSpan.FromHours(2));
        }

        // Confirm first event is quarantined and second event on the same stream is still held back.
        Guid quarantineId;
        await using (var adminDb = fixture.CreateAdminContext())
        {
            var q = await adminDb.OutboxQuarantineMessages.AsNoTracking()
                .SingleAsync(x => x.TenantId == tenantId && x.Type == "OrganizationRegistered", ct);
            quarantineId = q.Id;
            q.RequeuedAt.Should().BeNull();

            var heldSecond = await adminDb.OutboxMessages.AsNoTracking()
                .SingleAsync(x => x.TenantId == tenantId && x.Type == "OrganizationFollowUp", ct);
            heldSecond.DispatchedAt.Should().BeNull();
        }

        await using var host = new WebApplicationFactory<Cadence.Kernel.Host.Program>()
            .WithWebHostBuilder(builder => builder
                .UseTestGatewaySecret()
                .UseTestBiometricLivenessKey()
                .UseTestAuditCheckpointKey()
                .UseSetting("ConnectionStrings:cadence", fixture.ConnectionString)
                .UseSetting("Secrets:KernelAuditKey", "configured-live-secret")
                .ConfigureServices(services =>
                {
                    services.RemoveAll<IHostedService>();
                    services.AddSingleton<IClock>(fixture.Clock);
                }));

        using var unauthorizedClient = host.CreateSignedClient(new GatewayIdentity(nonOperatorUser, ["clinician"], [], TenantId: tenantCode));
        using var operatorClient = host.CreateSignedClient(new GatewayIdentity(operatorUser, ["sysadmin"], [], TenantId: tenantCode));

        // 1. Unauthorized caller receives 403 Forbidden on deliveries, quarantine list, and requeue with zero state mutation.
        (await unauthorizedClient.GetAsync("/api/v1/kernel/operations/notifications/deliveries", ct))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await unauthorizedClient.GetAsync("/api/v1/kernel/operations/outbox/quarantine", ct))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await unauthorizedClient.PostAsJsonAsync(
            $"/api/v1/kernel/operations/outbox/quarantine/{quarantineId}/requeue",
            new { reason = "Unauthorized attempt" },
            ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // 2. Authorized operator reads filtered operational delivery outcomes.
        var deliveriesResp = await operatorClient.GetAsync(
            "/api/v1/kernel/operations/notifications/deliveries?status=FailedTerminal&channelKind=Webhook&eventType=QueryOpened",
            ct);
        deliveriesResp.StatusCode.Should().Be(HttpStatusCode.OK, await deliveriesResp.Content.ReadAsStringAsync(ct));
        using (var deliveriesDoc = JsonDocument.Parse(await deliveriesResp.Content.ReadAsStringAsync(ct)))
        {
            deliveriesDoc.RootElement.GetProperty("total_count").GetInt32().Should().Be(1);
            var item = deliveriesDoc.RootElement.GetProperty("items")[0];
            item.GetProperty("delivery_id").GetGuid().Should().Be(stagedDelivery.DeliveryId);
            item.GetProperty("status").GetString().Should().Be("FailedTerminal");
            item.GetProperty("attempts").GetInt32().Should().Be(5);
            item.GetProperty("last_error").GetString().Should().Contain("TLS handshake failed");
        }

        // 3. Authorized operator inspects quarantined outbox and receives 400 on blank reason.
        var quarantineListResp = await operatorClient.GetAsync("/api/v1/kernel/operations/outbox/quarantine", ct);
        quarantineListResp.StatusCode.Should().Be(HttpStatusCode.OK);
        using (var qListDoc = JsonDocument.Parse(await quarantineListResp.Content.ReadAsStringAsync(ct)))
        {
            qListDoc.RootElement.GetProperty("total_count").GetInt32().Should().Be(1);
            qListDoc.RootElement.GetProperty("items")[0].GetProperty("quarantine_id").GetGuid().Should().Be(quarantineId);
        }

        (await operatorClient.PostAsJsonAsync(
            $"/api/v1/kernel/operations/outbox/quarantine/{quarantineId}/requeue",
            new { reason = "   " },
            ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // 4. Competing concurrent requeues: exactly one succeeds (200 OK) and the other fails deterministically (409 Conflict).
        var concurrentRequeues = await Task.WhenAll(
            operatorClient.PostAsJsonAsync(
                $"/api/v1/kernel/operations/outbox/quarantine/{quarantineId}/requeue",
                new { reason = "Downstream consumer TLS certificate renewed" },
                ct),
            operatorClient.PostAsJsonAsync(
                $"/api/v1/kernel/operations/outbox/quarantine/{quarantineId}/requeue",
                new { reason = "Competing operator requeue" },
                ct));

        concurrentRequeues.Count(r => r.StatusCode == HttpStatusCode.OK).Should().Be(1);
        concurrentRequeues.Count(r => r.StatusCode == HttpStatusCode.Conflict).Should().Be(1);

        // Verify audit attribution persisted and stream unblocks when relay resumes.
        await using (var adminDb = fixture.CreateAdminContext())
        {
            var requeued = await adminDb.OutboxQuarantineMessages.AsNoTracking().SingleAsync(x => x.Id == quarantineId, ct);
            requeued.RequeuedAt.Should().NotBeNull();
            requeued.RequeuedBy.Should().Be(operatorUser);
            requeued.RequeueReason.Should().NotBeNullOrWhiteSpace();
        }

        fixture.Publisher.Fail = null;
        fixture.Clock.Advance(TimeSpan.FromSeconds(5));
        var resumed = await fixture.OutboxRelay.RelayBatchAsync(100, ct);
        resumed.Dispatched.Should().Be(2);
        fixture.Publisher.Delivered.Where(e => e.Tenant == tenantId).Select(e => e.Type)
            .Should().Equal("OrganizationRegistered", "OrganizationFollowUp");
    }

    private sealed class StubChannelDispatcher(Func<EligibleNotificationDelivery, NotificationDispatchResult> handler)
        : INotificationChannelDispatcher
    {
        public Task<NotificationDispatchResult> DispatchAsync(
            EligibleNotificationDelivery delivery,
            CancellationToken cancellationToken) =>
            Task.FromResult(handler(delivery));
    }
}
