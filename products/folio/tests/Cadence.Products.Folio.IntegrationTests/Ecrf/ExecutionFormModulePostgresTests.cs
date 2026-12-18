using System;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Application.Events;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Events;
using Cadence.Kernel.Modules;
using Cadence.Products.Folio.Ecrf;
using Cadence.Products.Folio.Ecrf.Application;
using Cadence.Products.Folio.Ecrf.Domain;
using Cadence.Products.Folio.Ecrf.Infrastructure;
using Cadence.Testing;

using FluentAssertions;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Npgsql;

using Xunit;

namespace Cadence.Products.Folio.IntegrationTests.Ecrf;

/// <summary>
/// The Execution module on the kernel command path, against a real PostgreSQL server as the application role (ADR-2601,
/// ADR-2622): when the kernel opens a form instance, the module opens its own form for it with the layout snapshotted from
/// the protocol version, as its service account and once in effect however often the event is delivered. Skipped unless
/// <c>CADENCE_TEST_POSTGRES</c> or <c>CADENCE_TEST_DOCKER=1</c> is set.
/// </summary>
[Trait("Category", "Integration")]
public sealed class ExecutionFormModulePostgresTests(FolioEcrfPostgresFixture fixture)
    : IClassFixture<FolioEcrfPostgresFixture>
{
    private const string Reason = "Execution form test";

    /// <summary>
    /// Validates the saga's first step: the opened kernel form instance reaches the module, which opens an Execution form
    /// with the same id, enrollment, spec and visit, the items in the CollectionSpec's order, written as
    /// <c>svc:execution-forms</c> with the delivery's idempotency key.
    /// </summary>
    [Fact(DisplayName = "KernelFormOpened_OpensExecutionFormWithTheSpecsItemOrder")]
    public async Task KernelFormOpenedOpensExecutionFormWithTheSpecsItemOrder()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var form = await new FolioEcrfScenario(fixture).NewFormAsync(ct);

        await RelayAsync(ct);

        var row = await fixture.ReadFormAsync(form.Instance.Value, ct);
        row.Should().NotBeNull();
        row!.TenantId.Should().Be(form.Subject.Tenant.Value);
        row.EnrollmentId.Should().Be(form.Subject.Enrollment.Value);
        row.CollectionSpecId.Should().Be(FolioEcrfScenario.SpecId);
        row.PlannedActivityId.Should().Be(FolioEcrfScenario.VisitId);
        row.ItemOrder.Should().Equal(FolioEcrfScenario.Systolic, FolioEcrfScenario.Diastolic, FolioEcrfScenario.Comment);
        row.CreatedBy.Should().Be($"svc:{OpenFormOnCollectionOpened.Name}");
        row.VersionIndex.Should().Be(1);

        await using var db = fixture.CreateAdminContext();
        var opened = await db.DomainEvents.AsNoTracking()
            .SingleAsync(e => e.TenantId == form.Subject.Tenant && e.Type == nameof(CollectionInstanceOpened), ct);
        var activity = await db.ProvenanceActivities.AsNoTracking()
            .SingleAsync(a => a.TenantId == form.Subject.Tenant && a.CommandType == nameof(OpenFormInstance), ct);
        activity.ActorId.Should().Be($"svc:{OpenFormOnCollectionOpened.Name}");
        activity.IdempotencyKey.Should().Be($"{OpenFormOnCollectionOpened.Name}:{opened.EventId:D}");
        activity.CausationId.Should().Be(opened.EventId);
    }

    /// <summary>
    /// Validates that a redelivered event acts once in effect: the consumer's command replays its stored outcome, so the
    /// module still holds one form and one opening activity.
    /// </summary>
    [Fact(DisplayName = "RedeliveredKernelFormOpened_OpensOneExecutionForm")]
    public async Task RedeliveredKernelFormOpenedOpensOneExecutionForm()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var form = await new FolioEcrfScenario(fixture).NewFormAsync(ct);
        await RelayAsync(ct);

        await fixture.ExecuteAdminAsync(
            $"UPDATE kernel.outbox_messages SET dispatched_at = NULL WHERE tenant_id = '{form.Subject.Tenant.Value:D}'", ct);
        await RelayAsync(ct);

        (await fixture.CountFormsAsync(form.Subject.Tenant, ct)).Should().Be(1);
        await using var db = fixture.CreateAdminContext();
        (await db.ProvenanceActivities.CountAsync(a => a.TenantId == form.Subject.Tenant && a.CommandType == nameof(OpenFormInstance), ct))
            .Should().Be(1);
    }

    /// <summary>
    /// Validates the refusals: a form instance the kernel does not hold, or holds for another enrollment, is
    /// <c>M.Execution.Form.CollectionInstanceUnknown</c> and writes nothing; opening a form the module already holds is
    /// <c>AlreadyExists</c>.
    /// </summary>
    [Fact(DisplayName = "OpenFormInstance_RefusesUnknownMismatchedAndExistingForms")]
    public async Task OpenFormInstanceRefusesUnknownMismatchedAndExistingForms()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var form = await new FolioEcrfScenario(fixture).NewFormAsync(ct);
        var tenant = form.Subject.Tenant;

        var unknown = await OpenAsync(tenant, CollectionInstanceId.New(), form.Subject.Enrollment, ct);
        var mismatched = await OpenAsync(tenant, form.Instance, EnrollmentId.New(), ct);
        await RelayAsync(ct);
        var existing = await OpenAsync(tenant, form.Instance, form.Subject.Enrollment, ct);

        unknown.Error!.Code.Should().Be(FormErrors.CollectionInstanceUnknown.Code);
        mismatched.Error!.Code.Should().Be(FormErrors.CollectionInstanceUnknown.Code);
        existing.Error!.Code.Should().Be(KernelErrors.AlreadyExists.Code);
        (await fixture.CountFormsAsync(tenant, ct)).Should().Be(1);
    }

    private Task<CommandResult<FormInstanceState>> OpenAsync(
        TenantId tenant, CollectionInstanceId instance, EnrollmentId enrollment, CancellationToken ct) =>
        fixture.Sender.SendAsync(
            new OpenFormInstance(tenant, instance, enrollment, $"open-{Guid.NewGuid():N}", Reason), cancellationToken: ct);

    private async Task RelayAsync(CancellationToken ct)
    {
        var relayed = await fixture.OutboxRelay.RelayBatchAsync(10_000, ct);
        relayed.Failed.Should().Be(0);
    }
}
