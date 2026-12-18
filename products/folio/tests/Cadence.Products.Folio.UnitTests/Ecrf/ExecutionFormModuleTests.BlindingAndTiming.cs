using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.Domain;
using Cadence.Kernel;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Explanations;
using Cadence.Kernel.Knowledge;
using Cadence.Kernel.Lineage;
using Cadence.Kernel.Modules;
using Cadence.Kernel.Protocol;
using Cadence.Kernel.Protocol.Design;
using Cadence.Kernel.References;
using Cadence.Kernel.Standards;
using Cadence.Kernel.Time;
using Cadence.Kernel.Trust;
using Cadence.Kernel.Validation;
using Cadence.Products.Folio.Ecrf.Domain;
using Cadence.Products.Folio.Ecrf.Endpoints;
using Cadence.Products.Folio.Ecrf.Infrastructure;
using Cadence.Testing;

using FluentAssertions;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Cadence.Products.Folio.UnitTests.Ecrf;

public sealed partial class ExecutionFormModuleTests
{

    /// <summary>
    /// When <see cref="CollectionInstanceRecord.BlindedItemIds"/> and <see cref="CollectionInstanceRecord.BlindedObservationIds"/>
    /// are precomputed by persistence, blinded <c>GetAsync</c> and <c>SaveAsync</c> redact blinded items and superseded
    /// <c>SignedValues</c> without querying <see cref="IProtocolVersionReader"/> or <see cref="IConceptRegistry"/>.
    /// </summary>
    [Fact(DisplayName = "FormEndpoints_GetAndSaveAsync_ReusePrecomputedBlindingSets_WithoutQueryingProtocolsOrConcepts")]
    public async Task FormEndpointsGetAndSaveAsyncReusePrecomputedBlindingSetsWithoutQueryingProtocolsOrConcepts()
    {
        var ct = TestContext.Current.CancellationToken;
        var tenant = TenantId.New();
        var sbpObs = ObservationId.New();
        var trtObs = ObservationId.New();
        var priorSignedTrtObs = ObservationId.New();
        var items = new[] { Item("sbp", required: true), Item("trt_arm", required: true) };
        var record = new CollectionInstanceRecord(
            CollectionInstanceId.New(),
            EnrollmentId.New(),
            ParticipantId.New(),
            StudyId.New(),
            StudySiteId.New(),
            ProtocolVersionId.New(),
            "cs.day1",
            "act.day1",
            At,
            "crc@example.test",
            At,
            3,
            items,
            [
                new CollectedValueView("sbp", sbpObs, ConceptRef.New(), new QuantityValue(124m, "mm[Hg]"), At, 2, "crc@example.test", At),
                new CollectedValueView("trt_arm", trtObs, ConceptRef.New(), new TextValue("SECRET-ARM-A"), At, 2, "irt@example.test", At),
            ],
            [],
            [],
            [
                new FormAttestationView(
                    AttestationId.New(),
                    AttestationMeaning.Approved,
                    "pi@example.test",
                    At.AddMinutes(-5),
                    "hash-v1",
                    "PI review",
                    Superseded: true,
                    SignedValues:
                    [
                        new SignedValueView("sbp", sbpObs, 1, new QuantityValue(120m, "mm[Hg]")),
                        new SignedValueView("trt_arm", priorSignedTrtObs, 1, new TextValue("SECRET-PRIOR-ARM")),
                    ]),
            ],
            "hash-v2",
            "Day 1 Visit",
            BlindedItemIds: FrozenSet.Create(StringComparer.Ordinal, "trt_arm"),
            BlindedObservationIds: FrozenSet.Create(trtObs));

        var services = new ServiceCollection()
            .AddSingleton<IProtocolVersionReader>(new ThrowingProtocolVersionReader())
            .AddSingleton<IConceptRegistry>(new ThrowingConceptRegistry())
            .BuildServiceProvider();

        var contexts = new InMemoryFormContextFactory($"exec-forms-precomputed-{Guid.NewGuid():N}");
        var getHttp = await ContextWithTenantAsync(tenant, services);
        var getResponse = await FormEndpoints.GetAsync(
            record.CollectionInstanceId.Value,
            getHttp,
            new StubCollectionInstanceRecords([], [record]),
            contexts,
            new StubReadAccess(canSee: true, canSign: true, canUnblind: false),
            ct);

        var got = getResponse.Result.Should().BeOfType<Ok<FormResponse>>().Subject.Value!;
        var maskedItem = got.Items.Single(i => i.ItemId == "trt_arm");
        maskedItem.ObservationId.Should().BeNull();
        maskedItem.RecordedBy.Should().BeNull();
        maskedItem.Value.Should().Be(new MissingValue(NullFlavor.Masked));
        got.Items.Single(i => i.ItemId == "sbp").Value.Should().Be(new QuantityValue(124m, "mm[Hg]"));

        var signedTrt = got.Signatures.Single().SignedValues!.Single(sv => sv.ItemId == "trt_arm");
        signedTrt.ObservationId.Should().Be(Guid.Empty);
        signedTrt.Value.Should().Be(new MissingValue(NullFlavor.Masked));

        var saveHttp = await ContextWithTenantAsync(tenant, services);
        saveHttp.Request.Headers[FormEndpoints.IdempotencyKeyHeader] = "idem-blinded-save";
        var sender = new StubCommandSender(
            new CollectedValuesState(
                record.CollectionInstanceId,
                4,
                [
                    new CollectedValueState("sbp", sbpObs, new QuantityValue(126m, "mm[Hg]"), 3, true),
                    new CollectedValueState("trt_arm", trtObs, new TextValue("SECRET-ARM-A"), 2, false),
                ]));
        var updated = record with
        {
            Version = 4,
            Values =
            [
                new CollectedValueView("sbp", sbpObs, ConceptRef.New(), new QuantityValue(126m, "mm[Hg]"), At, 3, "crc@example.test", At),
                new CollectedValueView("trt_arm", trtObs, ConceptRef.New(), new TextValue("SECRET-ARM-A"), At, 2, "irt@example.test", At),
            ],
        };
        var saveResponse = await FormEndpoints.SaveAsync(
            record.CollectionInstanceId.Value,
            new SaveFormValuesRequest([new FormValueRequest("sbp", new QuantityValue(126m, "mm[Hg]"), 2, null, null)]),
            saveHttp,
            new StubCollectionInstanceRecords([], [record, updated]),
            sender,
            new FixedChangeReason("Updated systolic BP"),
            ct,
            contexts,
            new StubReadAccess(canSee: true, canSign: true, canUnblind: false));

        var saved = saveResponse.Result.Should().BeOfType<Ok<FormSavedResponse>>().Subject.Value!;
        var savedTrt = saved.Values.Single(v => v.ItemId == "trt_arm");
        savedTrt.ObservationId.Should().Be(Guid.Empty);
        savedTrt.Value.Should().Be(new MissingValue(NullFlavor.Masked));
        saved.Form!.Items.Single(i => i.ItemId == "trt_arm").Value.Should().Be(new MissingValue(NullFlavor.Masked));
    }

    /// <summary>
    /// When <see cref="CollectionInstanceRecord.BlindedItemIds"/> is <c>null</c> (in-memory test fixtures), blinded reads
    /// batch study designs and item concepts instead of looping per version or per concept.
    /// </summary>
    [Fact(DisplayName = "FormEndpoints_GetAsync_BatchesProtocolDesignsAndConcepts_WhenBlindingSetsAreNull")]
    public async Task FormEndpointsGetAsyncBatchesProtocolDesignsAndConceptsWhenBlindingSetsAreNull()
    {
        var ct = TestContext.Current.CancellationToken;
        var tenant = TenantId.New();
        var studyId = StudyId.New();
        var versionId = ProtocolVersionId.New();
        var blindedConcept = new ConceptRef(ConceptId.New(), 1);
        var sbpConcept = new ConceptRef(ConceptId.New(), 1);
        var staleDbpConcept = new ConceptRef(ConceptId.New(), 9);

        var items = new[]
        {
            new CollectionItem("sbp", sbpConcept, Required: true),
            new CollectionItem("dbp", staleDbpConcept, Required: false),
            new CollectionItem("arm_code", blindedConcept, Required: true),
        };
        var trtObs = ObservationId.New();
        var record = new CollectionInstanceRecord(
            CollectionInstanceId.New(),
            EnrollmentId.New(),
            ParticipantId.New(),
            studyId,
            StudySiteId.New(),
            versionId,
            "cs.baseline",
            "act.day1",
            At,
            "crc@example.test",
            At,
            2,
            items,
            [
                new CollectedValueView("sbp", ObservationId.New(), sbpConcept, new QuantityValue(122m, "mm[Hg]"), At, 1, "crc@example.test", At),
                new CollectedValueView("arm_code", trtObs, blindedConcept, new TextValue("ACTIVE-DOSE-200"), At, 1, "irt@example.test", At),
            ],
            [],
            [],
            [],
            "hash-null-sets",
            "Baseline Visit",
            BlindedItemIds: null,
            BlindedObservationIds: null);

        var protocolReader = new CountingProtocolVersionReader(
            studyId,
            versionId,
            new ProtocolDesign
            {
                Title = "Blinded Trial",
                Interventions = [new Intervention("int.1", "Study Drug", blindedConcept)],
                CollectionSpecs = [new CollectionSpec("cs.baseline", "Baseline Visit", items)],
            });
        var conceptRegistry = new CountingConceptRegistry(
            pinned: new Dictionary<ConceptRef, ConceptVersionView>
            {
                [sbpConcept] = new(sbpConcept, ConceptOrigin.Sponsor, "SBP", ConceptKind.BiomedicalConcept, "Systolic BP", "Systolic blood pressure", ConceptStatus.Active, 1, ConceptMappingState.Unmapped, At),
                [blindedConcept] = new(blindedConcept, ConceptOrigin.Sponsor, "ARM", ConceptKind.BiomedicalConcept, "Assigned Arm", "Randomized treatment arm", ConceptStatus.Active, 1, ConceptMappingState.Unmapped, At),
            },
            current: new Dictionary<ConceptId, ConceptVersionView>
            {
                [staleDbpConcept.ConceptId] = new(new ConceptRef(staleDbpConcept.ConceptId, 1), ConceptOrigin.Sponsor, "DBP", ConceptKind.BiomedicalConcept, "Diastolic BP", "Diastolic blood pressure", ConceptStatus.Active, 1, ConceptMappingState.Unmapped, At),
            });

        var services = new ServiceCollection()
            .AddSingleton<IProtocolVersionReader>(protocolReader)
            .AddSingleton<IConceptRegistry>(conceptRegistry)
            .BuildServiceProvider();
        var http = await ContextWithTenantAsync(tenant, services);

        var contexts = new InMemoryFormContextFactory($"exec-forms-fallback-{Guid.NewGuid():N}");
        var response = await FormEndpoints.GetAsync(
            record.CollectionInstanceId.Value,
            http,
            new StubCollectionInstanceRecords([], [record]),
            contexts,
            new StubReadAccess(canSee: true, canSign: false, canUnblind: false),
            ct);

        var got = response.Result.Should().BeOfType<Ok<FormResponse>>().Subject.Value!;
        got.Items.Single(i => i.ItemId == "arm_code").Value.Should().Be(new MissingValue(NullFlavor.Masked));
        got.Items.Single(i => i.ItemId == "sbp").Value.Should().Be(new QuantityValue(122m, "mm[Hg]"));

        protocolReader.GetDesignsForStudyCalls.Should().Be(1);
        protocolReader.SingleGetDesignCalls.Should().Be(0);
        conceptRegistry.ResolveManyCalls.Should().Be(1);
        conceptRegistry.GetCurrentManyCalls.Should().Be(1);
        conceptRegistry.SingleResolveCalls.Should().Be(0);
        conceptRegistry.SingleGetCurrentCalls.Should().Be(0);
    }

    /// <summary>
    /// Scheduled forms expose <c>Early</c>, <c>InWindow</c>, and <c>Late</c> timing fields from
    /// <see cref="ExpectedSchedule.Assess"/> across open and list endpoints, and out-of-window opens emit
    /// <c>VISIT_WINDOW</c> deviation events without emitting deviations for in-window visits.
    /// </summary>
    [Fact(DisplayName = "FormEndpoints_And_OpenFormInstanceHandler_AssessVisitTiming_AndEmitVisitWindowDeviations")]
    public async Task FormEndpointsAndOpenFormInstanceHandlerAssessVisitTimingAndEmitVisitWindowDeviations()
    {
        var ct = TestContext.Current.CancellationToken;
        var tenant = TenantId.New();
        var enrollment = EnrollmentId.New();
        var participant = ParticipantId.New();
        var study = StudyId.New();
        var site = StudySiteId.New();
        var versionId = ProtocolVersionId.New();
        var enrolledAt = new DateTimeOffset(2026, 3, 1, 8, 30, 0, TimeSpan.FromHours(1));

        var design = new ProtocolDesign
        {
            SchemaVersion = 1,
            Title = "Timing Assessment Trial",
            Epochs = [new Epoch("ep.treat", "Treatment", 1)],
            PlannedActivities =
            [
                new PlannedActivity(
                    "act.week4",
                    "Week 4",
                    "ep.treat",
                    [ActivityLocation.Site],
                    ["cs.vitals"],
                    new ActivityTiming(Day: 28, WindowBefore: 2, WindowAfter: 2)),
            ],
            CollectionSpecs =
            [
                new CollectionSpec("cs.vitals", "Vital signs", [Item("sbp", required: true)]),
            ],
        };
        var versionReader = new StubProtocolVersionReader(versionId, design);
        var sink = new RecordingDeviationSink();
        var earlyCollected = new DateTimeOffset(2026, 3, 20, 10, 0, 0, TimeSpan.FromHours(1));
        var inWindowCollected = new DateTimeOffset(2026, 3, 28, 10, 0, 0, TimeSpan.FromHours(1));
        var lateCollected = new DateTimeOffset(2026, 4, 5, 10, 0, 0, TimeSpan.FromHours(1));

        var earlyId = CollectionInstanceId.New();
        var inWindowId = CollectionInstanceId.New();
        var lateId = CollectionInstanceId.New();

        CollectionInstanceSummary MakeSummary(CollectionInstanceId id, DateTimeOffset collected) =>
            new(id, enrollment, participant, study, site, versionId, "cs.vitals", "act.week4", collected,
                "crc@example.test", collected, 1, true, 1, 1, "Vital signs", EnrollmentReferenceAt: enrolledAt);

        CollectionInstanceRecord MakeRecord(CollectionInstanceId id, DateTimeOffset collected) =>
            new(id, enrollment, participant, study, site, versionId, "cs.vitals", "act.week4", collected,
                "crc@example.test", collected, 1, [Item("sbp", required: true)], [], [], [], [], null, "Vital signs",
                EnrollmentReferenceAt: enrolledAt);

        var records = new StubCollectionInstanceRecords(
            [MakeSummary(earlyId, earlyCollected), MakeSummary(inWindowId, inWindowCollected), MakeSummary(lateId, lateCollected)],
            [MakeRecord(lateId, lateCollected), MakeRecord(inWindowId, inWindowCollected), MakeRecord(earlyId, earlyCollected)]);

        var services = new ServiceCollection()
            .AddSingleton<IProtocolVersionReader>(versionReader)
            .AddSingleton<ICollectionInstanceRecords>(records)
            .AddSingleton<IVisitWindowDeviationSink>(sink)
            .BuildServiceProvider();
        var http = await ContextWithTenantAsync(tenant, services);
        http.Request.Headers[FormEndpoints.IdempotencyKeyHeader] = "idem-open-late";

        // 1. ListForEnrollment computes Early, InWindow, and Late + VISIT_WINDOW category from ExpectedSchedule.Assess.
        var listResult = await FormEndpoints.ListForEnrollmentAsync(enrollment.Value, http, records, new StubReadAccess(true), ct);
        var listed = listResult.Result.Should().BeOfType<Ok<IReadOnlyList<FormSummaryResponse>>>().Subject.Value!;
        listed.Select(s => s.VisitTiming).Should().Equal("Early", "InWindow", "Late");
        listed.Select(s => s.DeviationCategory).Should().Equal("VISIT_WINDOW", null, "VISIT_WINDOW");
        listed[0].DaysOutsideWindow.Should().BeGreaterThan(0);
        listed[1].DaysOutsideWindow.Should().Be(0);
        listed[2].DaysOutsideWindow.Should().BeGreaterThan(0);
        listed[1].TargetDate.Should().Be(new DateOnly(2026, 3, 28));
        listed[1].WindowStart.Should().Be(new DateOnly(2026, 3, 26));
        listed[1].WindowEnd.Should().Be(new DateOnly(2026, 3, 30));

        // 2. OpenAsync returns VisitTiming on FormStateResponse and notifies IVisitWindowDeviationSink for out-of-window opens.
        var openSender = new StubOpenCommandSender(
            new CollectionInstanceState(lateId, enrollment, versionId, "cs.vitals", "act.week4", lateCollected, 1));
        var openRes = await FormEndpoints.OpenAsync(
            new OpenFormRequest(lateId.Value, enrollment.Value, "cs.vitals", "act.week4", lateCollected),
            http,
            openSender,
            new FixedChangeReason("Open late Week 4 vitals"),
            ct);
        var created = openRes.Result.Should().BeOfType<Created<FormStateResponse>>().Subject.Value!;
        created.VisitTiming.Should().Be("Late");
        created.DeviationCategory.Should().Be("VISIT_WINDOW");
        created.DaysOutsideWindow.Should().Be(6);
        sink.Events.Should().ContainSingle().Which.Should().Match<VisitWindowDeviationDetected>(e =>
            e.FormId == lateId
            && e.Category == "VISIT_WINDOW"
            && e.Timing == "Late"
            && e.DaysOutsideWindow == 6);

        // 3. OpenFormInstanceHandler raises VisitWindowDeviationDetected on out-of-window forms and not on in-window forms.
        var handler = new Cadence.Products.Folio.Ecrf.Application.OpenFormInstanceHandler(records, versionReader);
        var inWindowWork = new RecordingModuleUnitOfWork();
        var inWindowOutcome = await handler.HandleAsync(
            new Cadence.Products.Folio.Ecrf.Application.OpenFormInstance(tenant, inWindowId, enrollment, "idem-in", "Open in-window"),
            new StubCommandContext(tenant, inWindowWork),
            ct);
        inWindowOutcome.IsSuccess.Should().BeTrue();
        inWindowWork.RaisedEvents.Should().BeEmpty();

        var earlyWork = new RecordingModuleUnitOfWork();
        var earlyOutcome = await handler.HandleAsync(
            new Cadence.Products.Folio.Ecrf.Application.OpenFormInstance(tenant, earlyId, enrollment, "idem-early", "Open early"),
            new StubCommandContext(tenant, earlyWork),
            ct);
        earlyOutcome.IsSuccess.Should().BeTrue();
        earlyWork.RaisedEvents.OfType<VisitWindowDeviationDetected>().Should().ContainSingle().Which.Should().Match<VisitWindowDeviationDetected>(e =>
            e.FormId == earlyId
            && e.Category == "VISIT_WINDOW"
            && e.Timing == "Early"
            && e.DaysOutsideWindow == 6);
    }

    [Fact(DisplayName = "FormEndpoints_GetAsync_SurfacesCanRecordFalseAndCaptureExplanation_WhenQualificationMissing")]
    [GxPRequirement("PRD-TRN-002")]
    public async Task FormEndpointsGetAsyncSurfacesCanRecordFalseAndCaptureExplanationWhenQualificationMissing()
    {
        var ct = TestContext.Current.CancellationToken;
        var tenant = TenantId.New();
        var record = Record([Item("sbp", required: true)], Value("sbp", new QuantityValue(120m, "mm[Hg]")));
        var contexts = new InMemoryFormContextFactory($"exec-forms-qual-{Guid.NewGuid():N}");
        var http = await ContextWithTenantAsync(tenant);

        var explanation = ProblemExplanation.From(
            new Cadence.Kernel.Explanations.Explanation(
                NodeRef.For(record.EnrollmentId),
                "collection.record requires current protocol_training qualification (K-AUTH-6).",
                "kernel.authorization",
                [],
                [
                    new Cadence.Kernel.Explanations.EvaluatedCondition(
                        "K-AUTH-6",
                        "Actor lacks active Training qualification 'protocol_training' for Protocol V3.",
                        false,
                        []),
                ],
                []));

        var gatedAccess = new StubReadAccess(canSee: true, canSign: false, canRecord: false, captureExplanation: explanation);
        var gatedResult = await FormEndpoints.GetAsync(
            record.CollectionInstanceId.Value,
            http,
            new StubCollectionInstanceRecords([], [record]),
            contexts,
            gatedAccess,
            ct);

        var gatedForm = gatedResult.Result.Should().BeOfType<Ok<FormResponse>>().Subject.Value!;
        gatedForm.CanRecord.Should().BeFalse();
        gatedForm.CaptureExplanation.Should().NotBeNull();
        gatedForm.CaptureExplanation!.Conditions.Should().ContainSingle(c => c.Code == "K-AUTH-6" && !c.Met);

        var qualifiedAccess = new StubReadAccess(canSee: true, canSign: true, canRecord: true);
        var qualifiedResult = await FormEndpoints.GetAsync(
            record.CollectionInstanceId.Value,
            http,
            new StubCollectionInstanceRecords([], [record]),
            contexts,
            qualifiedAccess,
            ct);

        var qualifiedForm = qualifiedResult.Result.Should().BeOfType<Ok<FormResponse>>().Subject.Value!;
        qualifiedForm.CanRecord.Should().BeTrue();
        qualifiedForm.CaptureExplanation.Should().BeNull();
    }
}
