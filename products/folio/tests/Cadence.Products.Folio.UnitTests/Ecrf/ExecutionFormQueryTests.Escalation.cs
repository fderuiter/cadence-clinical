using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Background;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Execution;
using Cadence.Kernel.Knowledge;
using Cadence.Kernel.Modules;
using Cadence.Kernel.Navigation;
using Cadence.Kernel.Protocol;
using Cadence.Kernel.Protocol.Design;
using Cadence.Kernel.References;
using Cadence.Kernel.Tenancy;
using Cadence.Products.Folio.Ecrf.Application;
using Cadence.Products.Folio.Ecrf.Domain;
using Cadence.Products.Folio.Ecrf.Endpoints;
using Cadence.Products.Folio.Ecrf.Infrastructure;
using Cadence.Testing.Time;

using FluentAssertions;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;

using NSubstitute;

using Xunit;

namespace Cadence.Products.Folio.UnitTests.Ecrf;

public sealed partial class ExecutionFormQueryTests
{
    [Fact(DisplayName = "FormQueryEndpoints_ListQueries_SkipsUnblindProbeForNonBlindedQueries_AndBatchesOnlyBlindedEnrollments")]
    public async Task FormQueryEndpointsListQueriesSkipsUnblindProbeForNonBlindedQueriesAndBatchesOnlyBlindedEnrollments()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new FakeClock(At);
        var tenant = TenantId.New();
        var study = StudyId.New();
        var siteA = StudySiteId.New();
        var siteB = StudySiteId.New();
        var enrollmentNonBlinded = EnrollmentId.New();
        var enrollmentMasked = EnrollmentId.New();
        var enrollmentUnblinded = EnrollmentId.New();
        var http = await ContextWithTenantAsync(tenant);
        var dbName = $"form-queries-blinding-{Guid.NewGuid():N}";
        var contexts = new InMemoryQueryContextFactory(dbName);

        var formNonBlindedId = CollectionInstanceId.New();
        var formMaskedId = CollectionInstanceId.New();
        var formUnblindedId = CollectionInstanceId.New();
        var obsNonBlinded1 = ObservationId.New();
        var obsNonBlinded2 = ObservationId.New();
        var obsMasked = ObservationId.New();
        var obsUnblinded = ObservationId.New();
        var sbpConcept = ConceptRef.New();
        var armConcept = ConceptRef.New();

        CollectionItem[] items =
        [
            new("item.sbp", sbpConcept, Required: true, ValueKind: ObservationValueKind.Quantity, Unit: "mmHg"),
            new("item.trt_arm", armConcept, Required: true, ValueKind: ObservationValueKind.Text),
        ];

        CollectionInstanceRecord BuildForm(
            CollectionInstanceId id,
            EnrollmentId enrollment,
            StudySiteId site,
            ObservationId sbpObs,
            ObservationId? armObs,
            IReadOnlySet<string> blindedItems,
            IReadOnlySet<ObservationId> blindedObs) =>
            new(
                id,
                enrollment,
                ParticipantId.New(),
                study,
                site,
                ProtocolVersionId.New(),
                "spec.day1",
                "act.day1",
                At,
                "crc@site.test",
                At,
                1,
                items,
                armObs is { } armId
                    ? [
                        new CollectedValueView("item.sbp", sbpObs, sbpConcept, new QuantityValue(122m, "mmHg"), At, 1, "crc@site.test", At),
                        new CollectedValueView("item.trt_arm", armId, armConcept, new TextValue("ARM-ACTIVE-CANARY"), At, 1, "irt@system.test", At),
                    ]
                    : [new CollectedValueView("item.sbp", sbpObs, sbpConcept, new QuantityValue(122m, "mmHg"), At, 1, "crc@site.test", At)],
                [],
                [],
                [],
                null,
                "Day 1 Visit",
                BlindedItemIds: blindedItems,
                BlindedObservationIds: blindedObs);

        var forms = new StubQueryForms(
        [
            BuildForm(
                formNonBlindedId,
                enrollmentNonBlinded,
                siteA,
                obsNonBlinded1,
                null,
                new HashSet<string>(StringComparer.Ordinal),
                new HashSet<ObservationId>()),
            BuildForm(
                formMaskedId,
                enrollmentMasked,
                siteA,
                obsNonBlinded2,
                obsMasked,
                new HashSet<string>(StringComparer.Ordinal) { "item.trt_arm" },
                new HashSet<ObservationId> { obsMasked }),
            BuildForm(
                formUnblindedId,
                enrollmentUnblinded,
                siteB,
                ObservationId.New(),
                obsUnblinded,
                new HashSet<string>(StringComparer.Ordinal) { "item.trt_arm" },
                new HashSet<ObservationId> { obsUnblinded }),
        ]);

        var navigator = new StubStudyNavigator(
            study,
            [
                new StudyEnrollmentNode(enrollmentNonBlinded, "017-0001", siteA, "017"),
                new StudyEnrollmentNode(enrollmentMasked, "017-0002", siteA, "017"),
                new StudyEnrollmentNode(enrollmentUnblinded, "022-0001", siteB, "022"),
            ]);
        var access = new StubBatchReadAccess(
            [
                NodeRef.For(study),
                NodeRef.For(enrollmentNonBlinded),
                NodeRef.For(enrollmentMasked),
                NodeRef.For(enrollmentUnblinded),
            ],
            [enrollmentUnblinded]);

        var nonBlindedQueryA = FormQuery.Raise(
            FormQueryId.New(), tenant, formNonBlindedId, enrollmentNonBlinded, "item.sbp", obsNonBlinded1, 1,
            "Confirm systolic reading", AssertionId.New(), "cra", At, "SDV").Query;
        var nonBlindedQueryB = FormQuery.Raise(
            FormQueryId.New(), tenant, formMaskedId, enrollmentMasked, "item.sbp", obsNonBlinded2, 1,
            "Verify cuff size", AssertionId.New(), "cra", At.AddMinutes(1), "SDV").Query;

        await using (var db = contexts.Create(tenant))
        {
            using var _ = db.PermitCommandWrites();
            db.FormQueries.AddRange(nonBlindedQueryA, nonBlindedQueryB);
            await db.SaveChangesAsync(ct);
        }

        // 1. Worklist containing only non-blinded queries must issue zero unblind checks.
        var nonBlindedList = await FormQueryEndpoints.ListQueriesAsync(
            new FormQueryListFilter(StudyId: study.Value), http, forms, contexts, access, navigator, clock, ct);
        var nonBlindedResponses = nonBlindedList.Result.Should().BeOfType<Ok<IReadOnlyList<FormQueryResponse>>>().Which.Value!;
        nonBlindedResponses.Should().HaveCount(2);
        nonBlindedResponses.Select(r => r.Text).Should().Contain(["Confirm systolic reading", "Verify cuff size"]);
        access.CanUnblindCalls.Should().Be(0);
        access.CanUnblindManyCalls.Should().Be(0);

        // 2. Adding blinded queries on two enrollments batches CanUnblindManyAsync once for ONLY those two enrollments.
        var maskedQuery = FormQuery.Raise(
            FormQueryId.New(), tenant, formMaskedId, enrollmentMasked, "item.trt_arm", obsMasked, 1,
            "Masked arm canary text", AssertionId.New(), "unblinded-dm", At.AddMinutes(2), "Kit check").Query;
        var unblindedQuery = FormQuery.Raise(
            FormQueryId.New(), tenant, formUnblindedId, enrollmentUnblinded, "item.trt_arm", obsUnblinded, 1,
            "Unblinded arm canary text", AssertionId.New(), "unblinded-dm", At.AddMinutes(3), "Kit check").Query;

        await using (var db = contexts.Create(tenant))
        {
            using var _ = db.PermitCommandWrites();
            db.FormQueries.AddRange(maskedQuery, unblindedQuery);
            await db.SaveChangesAsync(ct);
        }

        var mixedList = await FormQueryEndpoints.ListQueriesAsync(
            new FormQueryListFilter(StudyId: study.Value), http, forms, contexts, access, navigator, clock, ct);
        var mixedResponses = mixedList.Result.Should().BeOfType<Ok<IReadOnlyList<FormQueryResponse>>>().Which.Value!;
        mixedResponses.Should().HaveCount(4);
        access.CanUnblindCalls.Should().Be(0);
        access.CanUnblindManyCalls.Should().Be(1);
        access.LastUnblindEnrollmentBatch.Should().BeEquivalentTo([enrollmentMasked, enrollmentUnblinded]);

        var shapedMasked = mixedResponses.Single(r => r.QueryId == maskedQuery.Id.Value);
        shapedMasked.Text.Should().Be("masked");
        shapedMasked.RaisedBy.Should().Be("masked");
        shapedMasked.Messages.Should().OnlyContain(m => m.Text == "masked" && m.By == "masked");

        var shapedUnblinded = mixedResponses.Single(r => r.QueryId == unblindedQuery.Id.Value);
        shapedUnblinded.Text.Should().Be("Unblinded arm canary text");
        shapedUnblinded.ObservationId.Should().Be(obsUnblinded.Value);
        shapedUnblinded.RaisedBy.Should().Be("unblinded-dm");

        mixedResponses.Single(r => r.QueryId == nonBlindedQueryB.Id.Value).Text.Should().Be("Verify cuff size");
    }

    [Fact(DisplayName = "FormQuery_RoleFlipTransitions_ClearStaleAssigneeUnlessReplacementSupplied")]
    public void FormQueryRoleFlipTransitionsClearStaleAssigneeUnlessReplacementSupplied()
    {
        var (query, _) = Raise(assignee: " crc.alice ");
        query.OwnerRole.Should().Be(FormQueryOwnerRole.Site);
        query.Assignee.Should().Be("crc.alice");

        // Answering flips OwnerRole from Site -> Monitor and clears stale site assignee when no replacement is supplied.
        query.Answer("Confirmed on source", AssertionId.New(), "crc.alice", At.AddHours(1), "Site chart check")
            .Should().NotBeNull();
        query.OwnerRole.Should().Be(FormQueryOwnerRole.Monitor);
        query.Assignee.Should().BeNull();

        // Reopening with an explicit replacement assignee sets the new site assignee.
        query.Reopen("Source flowsheet reads 128", AssertionId.New(), "cra", At.AddHours(2), "Follow-up SDV", assignee: " crc.bob ")
            .Should().NotBeNull();
        query.OwnerRole.Should().Be(FormQueryOwnerRole.Site);
        query.Assignee.Should().Be("crc.bob");

        // Answering with an explicit monitor assignee routes directly to that reviewer.
        query.Answer("Updated to 128", AssertionId.New(), "crc.bob", At.AddHours(3), "Corrected", assignee: " cra.lead ")
            .Should().NotBeNull();
        query.OwnerRole.Should().Be(FormQueryOwnerRole.Monitor);
        query.Assignee.Should().Be("cra.lead");

        // Reopening without a replacement assignee clears the stale monitor assignee on Monitor -> Site flip.
        query.Reopen("Please attach ECG strip reference", AssertionId.New(), "cra.lead", At.AddHours(4), "Missing source note")
            .Should().NotBeNull();
        query.OwnerRole.Should().Be(FormQueryOwnerRole.Site);
        query.Assignee.Should().BeNull();
    }

    [Fact(DisplayName = "FormQuery_Reassign_RecordsBitemporalPeriodsAndMessages_AndRefusesTerminalStates")]
    public void FormQueryReassignRecordsBitemporalPeriodsAndMessagesAndRefusesTerminalStates()
    {
        var (query, _) = Raise(assignee: "crc.alice");
        var tReassign1 = At.AddHours(2);
        var tReassign2 = At.AddHours(4);

        query.Reassign(" crc.bob ", null, "cra", tReassign1, "Coordinator shift handoff", "Handed off to evening coordinator")
            .Should().BeTrue();
        query.OwnerRole.Should().Be(FormQueryOwnerRole.Site);
        query.Assignee.Should().Be("crc.bob");
        query.Messages[^1].Should().Match<FormQueryMessage>(m =>
            m.Kind == FormQueryMessageKind.Reassigned
            && m.Text == "Handed off to evening coordinator"
            && m.ReasonForChange == "Coordinator shift handoff"
            && m.By == "cra");

        // Clearing assignee (unassigning) and changing OwnerRole to DataManager generates a default note and preserves bitemporal history.
        query.Reassign("   ", FormQueryOwnerRole.DataManager, "cra", tReassign2, "Escalated to data management review")
            .Should().BeTrue();
        query.OwnerRole.Should().Be(FormQueryOwnerRole.DataManager);
        query.Assignee.Should().BeNull();
        query.Messages[^1].Kind.Should().Be(FormQueryMessageKind.Reassigned);
        query.Messages[^1].ReasonForChange.Should().Be("Escalated to data management review");

        // Bitemporal StateAsOf reconstructs each prior assignee and owner role accurately.
        var asOfInitial = query.StateAsOf(At.AddHours(1), tReassign2)!;
        asOfInitial.Assignee.Should().Be("crc.alice");
        asOfInitial.OwnerRole.Should().Be(FormQueryOwnerRole.Site);

        var asOfFirstReassign = query.StateAsOf(tReassign1.AddMinutes(30), tReassign2)!;
        asOfFirstReassign.Assignee.Should().Be("crc.bob");
        asOfFirstReassign.OwnerRole.Should().Be(FormQueryOwnerRole.Site);

        var asOfSecondReassign = query.StateAsOf(tReassign2.AddMinutes(30), tReassign2.AddMinutes(30))!;
        asOfSecondReassign.Assignee.Should().BeNull();
        asOfSecondReassign.OwnerRole.Should().Be(FormQueryOwnerRole.DataManager);

        // Missing reason throws; terminal Cancelled/Closed queries refuse Reassign.
        var missingReason = () => query.Reassign("crc.carol", null, "cra", tReassign2.AddHours(1), " ");
        missingReason.Should().Throw<ArgumentException>();

        query.Cancel("Withdrawn", AssertionId.New(), "cra", tReassign2.AddHours(2), "Duplicate query").Should().NotBeNull();
        query.Reassign("crc.carol", null, "cra", tReassign2.AddHours(3), "Attempt after cancel").Should().BeFalse();
    }

    [Fact(DisplayName = "FormQueryEscalationHostedService_SkipsWhenLeaderLockBusy_AndSweepsActiveCaptureTenantsAsDedicatedServiceAccount")]
    public async Task FormQueryEscalationHostedServiceSkipsWhenLeaderLockBusyAndSweepsActiveCaptureTenantsAsDedicatedServiceAccount()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new FakeClock(new DateTimeOffset(2026, 6, 15, 8, 30, 0, TimeSpan.Zero)); // deid-ignore: fixed test instant
        var activeCaptureTenant = TenantId.New();
        var expiredTenant = TenantId.New();
        var nonCaptureTenant = TenantId.New();
        var studyId = StudyId.New();

        var tenants = new StubTenantDirectory([activeCaptureTenant, expiredTenant, nonCaptureTenant]);
        var studies = new StubStudyDirectory(new Dictionary<TenantId, IReadOnlyList<StudyDirectoryEntry>>
        {
            [activeCaptureTenant] =
            [
                new StudyDirectoryEntry(studyId, 1, "CAD-101", "Cadence 101", "Phase II", OrganizationId.New(), 1, "SPON", "Sponsor", 2),
            ],
        });
        var entitlements = new StubEntitlementReader(new Dictionary<TenantId, TenantEntitlementSnapshot>
        {
            [activeCaptureTenant] = new(
                activeCaptureTenant, SubscriptionId.New(), CommercialTier.Select, SubscriptionStatus.Active,
                At, null, IsReadOnly: false, [ProductFamily.Capture]),
            [expiredTenant] = new(
                expiredTenant, SubscriptionId.New(), CommercialTier.Individual, SubscriptionStatus.Expired,
                At, At.AddDays(14), IsReadOnly: true, [ProductFamily.Capture]),
            [nonCaptureTenant] = new(
                nonCaptureTenant, SubscriptionId.New(), CommercialTier.Select, SubscriptionStatus.Active,
                At, null, IsReadOnly: false, [ProductFamily.Vigil]),
        });

        var calls = new List<(TenantId Tenant, StudyId Study, Actor? ServiceActor, string Reason)>();
        var services = new ServiceCollection()
            .AddScoped<ModuleServiceActor>()
            .AddScoped<IFormQueryEscalationService>(sp => new RecordingEscalationService(
                sp.GetRequiredService<ModuleServiceActor>(),
                calls))
            .BuildServiceProvider();

        // 1. When another replica holds the advisory leader lock, no tenant or study is touched.
        var contended = new FormQueryEscalationHostedService(
            new StubLeaderLock(acquire: false),
            tenants,
            studies,
            services.GetRequiredService<IServiceScopeFactory>(),
            clock,
            new FormQueryEscalationOptions(),
            NullLogger<FormQueryEscalationHostedService>.Instance,
            entitlements);

        var contendedSummary = await contended.RunSweepOnceAsync(ct);
        contendedSummary.Should().Be(new FormQueryEscalationSweepSummary(false, 0, 0, 0, 0));
        calls.Should().BeEmpty();

        // 2. Leader replica evaluates only active Capture-entitled tenants and executes under svc:execution-query-sla.
        var leader = new FormQueryEscalationHostedService(
            new StubLeaderLock(acquire: true),
            tenants,
            studies,
            services.GetRequiredService<IServiceScopeFactory>(),
            clock,
            new FormQueryEscalationOptions(),
            NullLogger<FormQueryEscalationHostedService>.Instance,
            entitlements);

        var summary = await leader.RunSweepOnceAsync(ct);
        summary.Should().Be(new FormQueryEscalationSweepSummary(
            AcquiredLeaderLock: true,
            TenantsVisited: 1,
            StudiesEvaluated: 1,
            EscalatedQueries: 2,
            DigestsGenerated: 2));

        calls.Should().ContainSingle().Which.Should().Be((
            activeCaptureTenant,
            studyId,
            Actor.ServiceAccount(FormQueryEscalationHostedService.ServiceAccountName),
            "Scheduled 14-day query SLA sweep for CAD-101 on 2026-06-15"));
    }

    [Fact(DisplayName = "FormQueryAgingDigestAlerts_MaskBlindedEntries_AndDeduplicateByIdempotencyKey")]
    public async Task FormQueryAgingDigestAlertsMaskBlindedEntriesAndDeduplicateByIdempotencyKey()
    {
        var ct = TestContext.Current.CancellationToken;
        var entry = new FormQueryAgingDigestEntry(
            Guid.NewGuid(),
            Guid.NewGuid(),
            "RAND_ARM",
            "SITE-01",
            "01-0001",
            "site",
            "high",
            At,
            At.AddDays(14),
            16);

        var masked = entry.MaskBlinded();
        masked.QueryId.Should().Be(Guid.Empty);
        masked.FormId.Should().Be(Guid.Empty);
        masked.ItemId.Should().Be(FormQueryAgingDigestEntry.MaskedLiteral);
        masked.SubjectCode.Should().Be("01-0001");

        var dispatcher = new InMemoryFormQueryAgingDigestAlertDispatcher(
            NullLogger<InMemoryFormQueryAgingDigestAlertDispatcher>.Instance);
        var tenant = TenantId.New();
        var study = StudyId.New();
        var digestId = Guid.NewGuid();
        var alert = new FormQueryAgingDigestAlert(
            IdempotencyKey: $"query-digest-alert:{tenant.Value:D}:{digestId:D}",
            TenantId: tenant,
            DigestId: digestId,
            StudyId: study,
            StudySiteId: null,
            ScopeKey: "study",
            RecipientRole: "study_lead",
            RecipientActorIds: ["lead-1", "lead-2"],
            DigestDate: new DateOnly(2026, 6, 15),
            GeneratedAt: At.AddDays(15),
            StudyCode: "CAD-101",
            SiteCode: null,
            EscalatedCount: 1,
            Entries: [masked]);

        (await dispatcher.SendAsync(alert, ct)).Should().BeTrue();
        (await dispatcher.SendAsync(alert, ct)).Should().BeFalse("replayed outbox deliveries with the same idempotency key must be suppressed");
        dispatcher.GetSentAlerts(tenant, study).Should().ContainSingle().Which.Entries.Single().ItemId.Should().Be("masked");
    }
}
