using System;
using System.Linq;
using System.Threading.Tasks;

using Cadence.Apps.Notifications.Infrastructure.Consumers;
using Cadence.Apps.Notifications.Infrastructure.Persistence;
using Cadence.Contracts;
using Cadence.Testing;

using FluentAssertions;

using MassTransit;
using MassTransit.Testing;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Cadence.UnitTests.Notifications.Consumers;

public sealed class NotificationDispatchRequestedConsumerTests
{
    private static async Task<(ServiceProvider Provider, AsyncServiceScope Scope, ITestHarness Harness, NotificationsDbContext Db)> CreateHarnessAsync()
    {
        var dbName = $"NotifDispatchConsumer_{Guid.NewGuid():N}";
        var provider = new ServiceCollection()
            .AddDbContext<NotificationsDbContext>(o => o.UseInMemoryDatabase(dbName))
            .AddMassTransitTestHarness(x =>
            {
                x.AddConsumer<NotificationDispatchRequestedConsumer>();
            })
            .BuildServiceProvider(true);

        var harness = provider.GetRequiredService<ITestHarness>();
        await harness.Start();

        var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NotificationsDbContext>();
        return (provider, scope, harness, db);
    }

    [Fact]
    [GxPRequirement("PRD-SYS-001")]
    public async Task Consume_ValidDispatchEvent_PersistsRecordDeliveriesAndAuditLog()
    {
        var ct = TestContext.Current.CancellationToken;
        var (provider, scope, harness, db) = await CreateHarnessAsync();
        await using var _ = provider;
        await using var __ = scope;

        var now = new DateTimeOffset(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);
        var msg = new NotificationDispatchRequested(
            NotificationId: "NOTIF-CTMS-00000001",
            RecipientUserId: "investigator@site017.org",
            RecipientRoleId: "PRINCIPAL_INVESTIGATOR",
            Category: "VISIT_LETTER_DISPATCH",
            Priority: "HIGH",
            Channels: "EMAIL,IN_APP",
            MessageContent: "Official Monitoring Visit Letter is ready: /api/v1/ctms/letters/LTR-001/pdf",
            RelatedEntityId: "LTR-001",
            RelatedEntityType: "CTMS_VISIT_LETTER",
            RequestedBy: "jane.cra",
            RequestedAt: now,
            ReasonForChange: "Automated email notification dispatch for visit letter finalization.");

        await harness.Bus.Publish(msg, ct);
        (await harness.Consumed.Any<NotificationDispatchRequested>(ct)).Should().BeTrue();

        var record = await db.NotificationRecords.FirstOrDefaultAsync(r => r.Id == msg.NotificationId, ct);
        record.Should().NotBeNull();
        record!.RecipientUserId.Should().Be("investigator@site017.org");
        record.Category.Should().Be("VISIT_LETTER_DISPATCH");
        record.Status.Should().Be("SENT");
        record.DeliveryState.Should().Be("COMPLETED");
        record.MessageContent.Should().Contain("/api/v1/ctms/letters/LTR-001/pdf");

        var deliveries = await db.NotificationDeliveries.Where(d => d.NotificationId == msg.NotificationId).ToListAsync(ct);
        deliveries.Should().HaveCount(2);
        deliveries.Select(d => d.Channel).Should().BeEquivalentTo("EMAIL", "IN_APP");

        var audit = await db.NotificationAuditLogs.FirstOrDefaultAsync(a => a.Action == "NOTIFICATION_DISPATCH", ct);
        audit.Should().NotBeNull();
        audit!.Details.Should().Contain(msg.NotificationId);
    }

    [Fact]
    [GxPRequirement("PRD-SYS-001")]
    public async Task Consume_DuplicateDispatchEvent_IsIdempotent()
    {
        var ct = TestContext.Current.CancellationToken;
        var (provider, scope, harness, db) = await CreateHarnessAsync();
        await using var _ = provider;
        await using var __ = scope;

        var now = new DateTimeOffset(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);
        var msg = new NotificationDispatchRequested(
            NotificationId: "NOTIF-CTMS-DUP00001",
            RecipientUserId: "investigator@site017.org",
            RecipientRoleId: "PRINCIPAL_INVESTIGATOR",
            Category: "VISIT_LETTER_DISPATCH",
            Priority: "HIGH",
            Channels: "EMAIL",
            MessageContent: "Visit letter ready.",
            RelatedEntityId: "LTR-DUP1",
            RelatedEntityType: "CTMS_VISIT_LETTER",
            RequestedBy: "jane.cra",
            RequestedAt: now,
            ReasonForChange: "Idempotency verification.");

        await harness.Bus.Publish(msg, ct);
        await harness.Bus.Publish(msg, ct);

        int consumedCount = 0;
        await foreach (var consumed in harness.Consumed.SelectAsync<NotificationDispatchRequested>(ct))
        {
            consumed.Should().NotBeNull();
            consumedCount++;
            if (consumedCount >= 2)
            {
                break;
            }
        }

        (await db.NotificationRecords.CountAsync(r => r.Id == msg.NotificationId, ct)).Should().Be(1);
        (await db.NotificationDeliveries.CountAsync(d => d.NotificationId == msg.NotificationId, ct)).Should().Be(1);
    }

    [Fact]
    [GxPRequirement("PRD-SYS-001")]
    public async Task Consume_MalformedEventWithEmptyRecipient_SkipsPersistence()
    {
        var ct = TestContext.Current.CancellationToken;
        var (provider, scope, harness, db) = await CreateHarnessAsync();
        await using var _ = provider;
        await using var __ = scope;

        var msg = new NotificationDispatchRequested(
            NotificationId: "NOTIF-CTMS-BAD00001",
            RecipientUserId: " ",
            RecipientRoleId: "PRINCIPAL_INVESTIGATOR",
            Category: "VISIT_LETTER_DISPATCH",
            Priority: "HIGH",
            Channels: "EMAIL",
            MessageContent: "Visit letter ready.",
            RelatedEntityId: "LTR-BAD1",
            RelatedEntityType: "CTMS_VISIT_LETTER",
            RequestedBy: "jane.cra",
            RequestedAt: new DateTimeOffset(2026, 12, 16, 12, 0, 0, TimeSpan.Zero),
            ReasonForChange: "Malformed event test.");

        await harness.Bus.Publish(msg, ct);
        (await harness.Consumed.Any<NotificationDispatchRequested>(ct)).Should().BeTrue();
        (await db.NotificationRecords.CountAsync(ct)).Should().Be(0);
    }
}
