using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Security.Claims;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Bitemporal;
using Cadence.Kernel.Events;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Knowledge;
using Cadence.Kernel.Modules;
using Cadence.Kernel.Navigation;
using Cadence.Kernel.Protocol;
using Cadence.Kernel.Protocol.Design;
using Cadence.Kernel.References;
using Cadence.Kernel.Standards;
using Cadence.Kernel.Time;
using Cadence.Kernel.Trust;
using Cadence.Kernel.Validation;
using Cadence.Products.Folio.Ecrf.Application;
using Cadence.Products.Folio.Ecrf.Domain;
using Cadence.Products.Folio.Ecrf.Endpoints;
using Cadence.Products.Folio.Ecrf.Infrastructure;
using Cadence.Rules.Evaluation;
using Cadence.Rules.Expressions;
using Cadence.Rules.Packs;
using Cadence.Testing.Time;

using FluentAssertions;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using NSubstitute;

using Xunit;

namespace Cadence.Products.Folio.UnitTests.Ecrf;

/// <summary>
/// Regression tests verifying narrow projections on <see cref="ICollectionInstanceRecords"/>, summary query assertion IDs,
/// bitemporal query pre-filtering/paging before target hydration, kernel blinding set reuse, and deduplicated consumer reads.
/// </summary>
public sealed partial class ExecutionFormProjectionDedupeTests
{
    private static readonly DateTimeOffset At = new(2026, 4, 10, 9, 0, 0, TimeSpan.Zero); // deid-ignore: fixed test instant

    [Fact(DisplayName = "ICollectionInstanceRecords_DefaultProjections_DelegateAndMaskTitleAndSignedValues")]
    public async Task DefaultProjectionsDelegateAndMaskTitleAndSignedValues()
    {
        var ct = TestContext.Current.CancellationToken;
        var tenant = TenantId.New();
        var obsId = ObservationId.New();
        var item = new CollectionItem("sbp", ConceptRef.New(), Required: true);
        var record = new CollectionInstanceRecord(
            CollectionInstanceId.New(),
            EnrollmentId.New(),
            ParticipantId.New(),
            StudyId.New(),
            StudySiteId.New(),
            ProtocolVersionId.New(),
            "cs.vitals",
            "act.week12",
            At,
            "crc@example.test",
            At,
            2,
            [item],
            [new CollectedValueView("sbp", obsId, item.Concept, new QuantityValue(120m, "mm[Hg]"), At, 2, "crc@example.test", At)],
            [new LockView(AssertionId.New(), LockKind.Frozen, NodeRef.For(StudyId.New()), AttestationId.New(), At, "dm", "Freeze")],
            [],
            [new FormAttestationView(
                AttestationId.New(),
                AttestationMeaning.Approved,
                "pi@example.test",
                At,
                "hash-1",
                "Signed",
                false,
                [new SignedValueView("sbp", obsId, 1, new TextValue("Treatment Arm A"))])],
            "hash-2",
            "Randomization Arm Assignment");

        // MaskBlinded inspects CollectionTitle and Attestations[].SignedValues even when BlindedItemIds is null and current Values are numeric.
        var masked = record.MaskBlinded();
        masked.Values[0].Value.Should().Be(new MissingValue(NullFlavor.Masked));
        masked.Attestations[0].SignedValues![0].Value.Should().Be(new MissingValue(NullFlavor.Masked));
        masked.BlindedItemIds.Should().Contain("sbp");

        ICollectionInstanceRecords port = new MinimalCollectionInstanceRecords([record]);
        var header = await port.FindHeaderAsync(tenant, record.CollectionInstanceId, ct);
        header.Should().NotBeNull();
        header!.CollectionSpecId.Should().Be("cs.vitals");

        var headers = await port.FindHeadersAsync(tenant, [record.CollectionInstanceId], ct);
        headers.Should().ContainKey(record.CollectionInstanceId);

        var blindedTargets = await port.FindQueryTargetsAsync(
            tenant,
            [record.CollectionInstanceId],
            new HashSet<EnrollmentId>(),
            ct);
        blindedTargets[record.CollectionInstanceId].IsQueryBlinded("sbp", obsId).Should().BeTrue();
        blindedTargets[record.CollectionInstanceId].ObservationRevisions.Should().BeEmpty();

        var scopeState = await port.FindScopeStateAsync(tenant, record.CollectionInstanceId, ct);
        scopeState.Should().NotBeNull();
        scopeState!.Locks.Should().ContainSingle(l => l.Kind == LockKind.Frozen);
        scopeState.Values.Should().ContainSingle(v => v.ObservationId == obsId && v.Revision == 2);

        var ruleInputs = await port.ListRuleInputsForEnrollmentAsync(tenant, record.EnrollmentId, ct);
        ruleInputs.Should().ContainSingle(r => r.CollectionInstanceId == record.CollectionInstanceId && r.Values.Count == 1);
    }

    [Fact(DisplayName = "FormEndpoints_ListForEnrollment_MergesSummaryAssertionIdsWithoutListRecordsForEnrollmentAsync")]
    public async Task ListForEnrollmentMergesSummaryAssertionIdsWithoutListRecordsForEnrollmentAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var tenant = TenantId.New();
        var enrollment = EnrollmentId.New();
        var formId = CollectionInstanceId.New();
        var execOpenAssertion = AssertionId.New();
        var execAnsweredAssertion = AssertionId.New();
        var standaloneKernelOpenAssertion = AssertionId.New();

        var summary = new CollectionInstanceSummary(
            formId,
            enrollment,
            ParticipantId.New(),
            StudyId.New(),
            StudySiteId.New(),
            ProtocolVersionId.New(),
            "cs.vitals",
            "act.week12",
            At,
            "crc@example.test",
            At,
            3,
            Complete: false,
            ItemCount: 2,
            RecordedCount: 2,
            CollectionTitle: "Vital signs",
            OpenQueryCount: 2,
            AnsweredQueryCount: 1,
            ActiveQueryAssertionIds: new HashSet<AssertionId> { execOpenAssertion, execAnsweredAssertion, standaloneKernelOpenAssertion },
            AnsweredQueryAssertionIds: new HashSet<AssertionId> { execAnsweredAssertion });

        await using var sqlite = await SqliteExecutionContextFactory.CreateAsync(ct);
        await using (var db = sqlite.Create(tenant))
        {
            var (execOpen, _) = FormQuery.Raise(
                FormQueryId.New(), tenant, formId, enrollment, "sbp", ObservationId.New(), 1,
                "Check SBP", execOpenAssertion, "cra", At, "SDV");
            var (execAnswered, _) = FormQuery.Raise(
                FormQueryId.New(), tenant, formId, enrollment, "dbp", ObservationId.New(), 1,
                "Check DBP", execAnsweredAssertion, "cra", At, "SDV");
            execAnswered.Answer("Confirmed", AssertionId.New(), "crc", At.AddMinutes(5), "Verified");
            db.FormQueries.AddRange(execOpen, execAnswered);
            using (db.PermitCommandWrites())
            {
                await db.SaveChangesAsync(ct);
            }
        }

        var records = new CountingCollectionInstanceRecords(summaries: [summary], throwOnListRecords: true);
        var http = await ContextWithTenantAsync(tenant);

        var result = await FormEndpoints.ListForEnrollmentAsync(
            enrollment.Value,
            http,
            records,
            new StubReadAccess(canSee: true),
            ct,
            sqlite);

        var ok = result.Result.Should().BeOfType<Ok<IReadOnlyList<FormSummaryResponse>>>().Subject;
        var item = ok.Value!.Should().ContainSingle().Subject;
        item.OpenQueryCount.Should().Be(2, "1 execution open query + 1 un-owned standalone kernel open query");
        item.AnsweredQueryCount.Should().Be(1, "1 execution answered query deduplicated against ActiveQueryAssertionIds");
        records.ListSummariesCalls.Should().Be(1);
        records.ListRecordsCalls.Should().Be(0);
    }

    [Fact(DisplayName = "FormEndpoints_GetAndSave_UseFindHeaderBeforeCommandAndReuseKernelBlindingSetsWithoutExtraDbReads")]
    public async Task GetAndSaveUseFindHeaderBeforeCommandAndReuseKernelBlindingSetsWithoutExtraDbReads()
    {
        var ct = TestContext.Current.CancellationToken;
        var tenant = TenantId.New();
        var obsId = ObservationId.New();
        var item = new CollectionItem("arm", ConceptRef.New(), ValueKind: ObservationValueKind.Text, Required: true);
        var header = new CollectionInstanceHeader(
            CollectionInstanceId.New(),
            EnrollmentId.New(),
            ParticipantId.New(),
            StudyId.New(),
            StudySiteId.New(),
            ProtocolVersionId.New(),
            "cs.dispense",
            "act.day1",
            At,
            At,
            1);
        var postSaveRecord = new CollectionInstanceRecord(
            header.CollectionInstanceId,
            header.EnrollmentId,
            header.ParticipantId,
            header.StudyId,
            header.StudySiteId,
            header.ProtocolVersionId,
            header.CollectionSpecId,
            header.PlannedActivityId,
            At,
            "crc@example.test",
            At,
            2,
            [item],
            [new CollectedValueView("arm", obsId, item.Concept, new TextValue("Recorded"), At, 1, "crc@example.test", At)],
            [],
            [],
            [],
            "hash-v2",
            "Vital signs",
            BlindedItemIds: new HashSet<string>(StringComparer.Ordinal) { "arm" },
            BlindedObservationIds: new HashSet<ObservationId> { obsId });

        // Throwing IProtocolVersionReader and IConceptRegistry prove ResolveBlindedFormTargetsAsync makes 0 DB reads
        // when kernel BlindedItemIds is already populated!
        var throwingProtocols = Substitute.For<IProtocolVersionReader>();
        throwingProtocols.GetDesignAsync(Arg.Any<TenantId>(), Arg.Any<ProtocolVersionId>(), Arg.Any<CancellationToken>())
            .Returns<Task<ProtocolDesign?>>(_ => throw new InvalidOperationException("Protocol reader must not be queried when BlindedItemIds is populated."));
        var throwingConcepts = Substitute.For<IConceptRegistry>();
        throwingConcepts.ResolveAsync(Arg.Any<TenantId>(), Arg.Any<ConceptRef>(), Arg.Any<CancellationToken>())
            .Returns<Task<ConceptVersionView?>>(_ => throw new InvalidOperationException("Concept registry must not be queried when BlindedItemIds is populated."));

        var services = new ServiceCollection()
            .AddSingleton(throwingProtocols)
            .AddSingleton(throwingConcepts)
            .BuildServiceProvider();
        var http = await ContextWithTenantAsync(tenant, services);
        http.Request.Headers[FormEndpoints.IdempotencyKeyHeader] = "idem-save-blinded";

        await using var sqlite = await SqliteExecutionContextFactory.CreateAsync(ct);
        var records = new CountingCollectionInstanceRecords(
            headers: new Dictionary<CollectionInstanceId, CollectionInstanceHeader> { [header.CollectionInstanceId] = header },
            findQueue: [postSaveRecord]);
        var sender = new RecordingCommandSender(
            new CollectedValuesState(
                header.CollectionInstanceId,
                2,
                [new CollectedValueState("arm", obsId, new TextValue("Treatment Arm A"), 1, true)]));

        var saveResult = await FormEndpoints.SaveAsync(
            header.CollectionInstanceId.Value,
            new SaveFormValuesRequest([new FormValueRequest("arm", new TextValue("Treatment Arm A"), 0, null, null)]),
            http,
            records,
            sender,
            new FixedChangeReason("Dispense entry"),
            ct,
            contexts: sqlite,
            access: new StubReadAccess(canSee: true, canUnblind: false));

        var saved = saveResult.Result.Should().BeOfType<Ok<FormSavedResponse>>().Subject.Value!;
        records.FindHeaderCalls.Should().Be(1, "SaveAsync checks form existence/enrollment via FindHeaderAsync before sending command");
        records.FindCalls.Should().Be(1, "SaveAsync hydrates full CollectionInstanceRecord only once after saving");
        saved.Values.Single().Value.Should().Be(new MissingValue(NullFlavor.Masked));
        saved.Form!.Items.Single().Value.Should().Be(new MissingValue(NullFlavor.Masked));
    }

    [Fact(DisplayName = "FormQueryHandlersAndEndpoints_UseHeaderAndScopeState_ReuseScopeContext_AndRefreshOnReplay")]
    public async Task FormQueryHandlersAndEndpointsUseHeaderAndScopeStateReuseScopeContextAndRefreshOnReplay()
    {
        var ct = TestContext.Current.CancellationToken;
        var tenant = TenantId.New();
        var formId = CollectionInstanceId.New();
        var enrollmentId = EnrollmentId.New();
        var studyId = StudyId.New();
        var siteId = StudySiteId.New();
        var obsId = ObservationId.New();
        var header = new CollectionInstanceHeader(
            formId, enrollmentId, ParticipantId.New(), studyId, siteId, ProtocolVersionId.New(), "cs.vitals", "act.week12", At, At, 2);
        var scopeState = new CollectionInstanceScopeState(
            formId,
            enrollmentId,
            studyId,
            siteId,
            header.ProtocolVersionId,
            "cs.vitals",
            "act.week12",
            2,
            1,
            [new CollectionScopeValue("sbp", obsId, new QuantityValue(132m, "mm[Hg]"), 1)],
            []);
        var target = new CollectionInstanceQueryTarget(
            formId,
            enrollmentId,
            studyId,
            siteId,
            header.ProtocolVersionId,
            "cs.vitals",
            "act.week12",
            new Dictionary<ObservationId, int> { [obsId] = 3 },
            new Dictionary<string, int>(StringComparer.Ordinal) { ["sbp"] = 3 });

        var records = new CountingCollectionInstanceRecords(
            headers: new Dictionary<CollectionInstanceId, CollectionInstanceHeader> { [formId] = header },
            scopeStates: new Dictionary<CollectionInstanceId, CollectionInstanceScopeState> { [formId] = scopeState },
            queryTargets: new Dictionary<CollectionInstanceId, CollectionInstanceQueryTarget> { [formId] = target },
            throwOnFind: true);

        var navigator = new CountingNavigator(
            studyId,
            siteId,
            enrollmentId,
            siteCode: "017",
            subjectCode: "017-0001");

        // 1. Live RaiseAsync resolves FindHeaderAsync once, RaiseFormQueryHandler reuses ResolvedHeader + calls FindScopeStateAsync once,
        // and RespondAsync reuses state.Scope with 0 FindAsync and 0 FindQueryTargetsAsync calls!
        var work = Substitute.For<IKernelUnitOfWork>();
        work.ExistsAsync<FormQuery>(Arg.Any<object>(), Arg.Any<CancellationToken>()).Returns(false);
        FormQuery? capturedQuery = null;
        work.When(w => w.Add(Arg.Any<FormQuery>())).Do(call => capturedQuery = call.Arg<FormQuery>());
        var cmdContext = Substitute.For<ICommandContext>();
        cmdContext.TenantId.Returns(tenant);
        cmdContext.Actor.Returns(Actor.Person("cra@example.test"));
        cmdContext.RecordedAt.Returns(At);
        cmdContext.Work.Returns(work);
        var raiseHandler = new RaiseFormQueryHandler(records, new AcceptingQueryProjector());

        var sender = new DelegatingQuerySender(async (cmd, token) =>
            await raiseHandler.HandleAsync((RaiseFormQuery)cmd, cmdContext, token));

        var http = await ContextWithTenantAsync(tenant);
        http.Request.Headers[FormEndpoints.IdempotencyKeyHeader] = "idem-raise-1";
        var raiseResponse = await FormQueryEndpoints.RaiseAsync(
            formId.Value,
            new RaiseFormQueryRequest(obsId.Value, 1, "Confirm SBP", null, null, null, null, null),
            http,
            records,
            sender,
            new FixedChangeReason("SDV"),
            new StubReadAccess(canSee: true, canUnblind: true),
            navigator,
            ct);

        var created = raiseResponse.Result.Should().BeOfType<Created<FormQueryResponse>>().Subject.Value!;
        created.CurrentRevision.Should().Be(1);
        created.SiteCode.Should().Be("017");
        created.SubjectCode.Should().Be("017-0001");
        records.FindHeaderCalls.Should().Be(1);
        records.FindScopeStateCalls.Should().Be(1);
        records.FindQueryTargetsCalls.Should().Be(0, "live unblinded response reuses state.Scope");
        records.FindCalls.Should().Be(0);
        navigator.ResolveManyCalls.Should().Be(1);
        navigator.ResolveCalls.Should().Be(0);

        // 2. Idempotent replay (Replayed = true, deserialized Scope = null) refreshes CurrentRevision via FindQueryTargetsAsync!
        var replayedState = JsonSerializer.Deserialize<FormQueryState>(
            JsonSerializer.Serialize(
                FormQueryState.Of(capturedQuery!, 1)));
        var replaySender = new DelegatingQuerySender((_, _) =>
            Task.FromResult(CommandResult<FormQueryState>.Replay(replayedState!)));

        var replayResponse = await FormQueryEndpoints.RaiseAsync(
            formId.Value,
            new RaiseFormQueryRequest(obsId.Value, 1, "Confirm SBP", null, null, null, null, null),
            http,
            records,
            replaySender,
            new FixedChangeReason("SDV"),
            new StubReadAccess(canSee: true, canUnblind: true),
            navigator,
            ct);
        var replayBody = replayResponse.Result.Should().BeOfType<Created<FormQueryResponse>>().Subject.Value!;
        replayBody.CurrentRevision.Should().Be(3, "replayed commands query FindQueryTargetsAsync for fresh current_revision");
        replayBody.ValueChanged.Should().BeTrue();
        records.FindQueryTargetsCalls.Should().Be(1);
        records.FindCalls.Should().Be(0);
    }
}
