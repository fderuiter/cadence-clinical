using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Knowledge;
using Cadence.Kernel.Protocol.Design;
using Cadence.Kernel.References;
using Cadence.Kernel.Standards;
using Cadence.Kernel.Validation;
using Cadence.Rules.Evaluation;
using Cadence.Rules.Expressions;
using Cadence.Rules.Packs;
using Cadence.Testing;
using Cadence.TestSupport.Kernel.Protocol;

using FluentAssertions;

using Xunit;

namespace Cadence.UnitTests.Kernel.Rules;

/// <summary>
/// Verifies <see cref="CollectionValidationService"/> cross-form sibling precedence, finding deduplication (K-FIND-1),
/// treatment-blinding masking (K-AUTH-4), and linear memory scaling per enrollment.
/// </summary>
public sealed class CollectionValidationServiceTests
{
    private static readonly TenantId Tenant = TenantId.New();
    private static readonly StudyId Study = StudyId.New();
    private static readonly StudySiteId Site = StudySiteId.New();
    private static readonly ProtocolVersionId ProtocolVersion = ProtocolVersionId.New();
    private static readonly DateOnly AsOf = new(2026, 9, 30);
    private static readonly DateTimeOffset BaseTime = new(2026, 9, 30, 10, 0, 0, TimeSpan.Zero);

    [Fact(DisplayName = "CollectionValidationService_PreservesCrossFormPrecedenceAcrossPreviewAndValidation")]
    [Trait("Category", "Unit")]
    public async Task CollectionValidationServicePreservesCrossFormPrecedenceAcrossPreviewAndValidation()
    {
        var enrollment = EnrollmentId.New();
        var participant = ParticipantId.New();

        // Two instances of "vitals" (older and newer), two instances of "labs" (older and newer), plus "demog".
        var vitalsOlder = Form(
            enrollment,
            participant,
            "vitals",
            BaseTime.AddMinutes(1),
            ("sbp", new QuantityValue(150m, "mm[Hg]")),
            ("shared", new TextValue("from-vitals-older")),
            ("null_target", null));
        var vitalsNewer = Form(
            enrollment,
            participant,
            "vitals",
            BaseTime.AddMinutes(5),
            ("sbp", new QuantityValue(110m, "mm[Hg]")),
            ("shared", new TextValue("from-vitals-newer")),
            ("null_target", new TextValue("non-null-on-other-vitals")));
        var labsOlder = Form(
            enrollment,
            participant,
            "labs",
            BaseTime.AddMinutes(2),
            ("potassium", new QuantityValue(4.0m, "mmol/L")),
            ("shared", new TextValue("from-labs-older")),
            ("null_target", new TextValue("from-labs-older")));
        var labsNewer = Form(
            enrollment,
            participant,
            "labs",
            BaseTime.AddMinutes(6),
            ("potassium", new QuantityValue(6.2m, "mmol/L")),
            ("shared", new TextValue("from-labs-newer")),
            ("null_target", new TextValue("from-labs-newer")));
        var demog = Form(
            enrollment,
            participant,
            "demog",
            BaseTime.AddMinutes(3),
            ("cohort", new TextValue("A")),
            ("shared", new TextValue("from-demog")));

        IReadOnlyList<CollectionInstanceRecord> forms = [vitalsOlder, labsOlder, demog, vitalsNewer, labsNewer];

        var pack = new RulePack(
            RuleAuthority.Sponsor,
            "Cross-form precedence pack",
            [
                // Fires on vitalsOlder only when vitals.sbp uses target's own 150 (not vitalsNewer's 110) AND latest labs.potassium is 6.2.
                MakeRule(
                    "CF-OWN-AND-LATEST-SIBLING",
                    "vitals",
                    And(
                        Eq(Var("vitals.sbp"), Num(150m)),
                        Eq(Var("potassium"), Num(6.2m)),
                        Eq(Var("labs.potassium"), Num(6.2m)))),
                // Must NEVER fire on vitalsOlder because target's own null_target (even though null) shadows labs.null_target!
                MakeRule(
                    "CF-NULL-TARGET-SHADOWS-SIBLING",
                    "vitals",
                    IsNotEmpty(Var("null_target"))),
                // Fires on demog when unqualified "shared" resolves to first-seen sibling spec ("vitals" -> vitalsNewer = "from-vitals-newer").
                MakeRule(
                    "CF-FIRST-SIBLING-SPEC-WINS",
                    "demog",
                    Eq(Var("shared"), Txt("from-vitals-newer"))),
            ]);

        var evaluator = new DotNetRuleEvaluator();
        var context = new RuleEvaluationContext(ValidationStage.Collection, AsOf);

        // Baseline: static BuildRuleRecord for every form and narrow CollectionRuleInput in the enrollment.
        var expectedViolations = evaluator.Evaluate(
            pack,
            context,
            forms.Select(f => CollectionValidationService.BuildRuleRecord(f, forms, draftOverlay: null)));
        IReadOnlyList<CollectionRuleInput> ruleInputs = [.. forms.Select(CollectionRuleInput.From)];
        var expectedInputViolations = evaluator.Evaluate(
            pack,
            context,
            ruleInputs.Select(f => CollectionValidationService.BuildRuleRecord(f, ruleInputs, draftOverlay: null)));
        expectedInputViolations.Should().BeEquivalentTo(expectedViolations);

        var packId = LibraryItemId.New();
        var registry = new StubStandardsRegistry(Study, packId, "sponsor.crossform", pack);
        var collectionStore = new StubCollectionRecords(forms);
        var findingStore = new StubValidationFindings();
        var commandSender = new CapturingCommandSender();
        var service = new CollectionValidationService(
            new RulePackLoader(registry),
            registry,
            evaluator,
            collectionStore,
            findingStore,
            commandSender);

        var previewPack = await service.PreviewRulePackAsync(
            Tenant,
            Study,
            packId,
            AsOf,
            TestContext.Current.CancellationToken);
        previewPack.Violations.Select(v => (Key: v.FormId.Value.ToString("D"), v.RuleId))
            .Should().Equal(expectedViolations.Select(v => (v.RecordKey, v.RuleId)));

        var previewOlderVitals = await service.PreviewFormAsync(
            Tenant,
            vitalsOlder,
            new Dictionary<string, ObservationValue?>(StringComparer.Ordinal),
            AsOf,
            TestContext.Current.CancellationToken);
        previewOlderVitals.Select(w => w.RuleId).Should().Equal("CF-OWN-AND-LATEST-SIBLING");

        var validationResult = await service.ValidateStudyCollectionsAsync(
            Tenant,
            Study,
            AsOf,
            BaseTime.AddHours(1),
            "idem-1",
            "Cross-form validation check",
            cancellationToken: TestContext.Current.CancellationToken);
        validationResult.IsSuccess.Should().BeTrue();
        commandSender.LastRun.Should().NotBeNull();
        commandSender.LastRun!.Detections.Select(d => (d.Target.Key, d.RuleId))
            .Should().Equal(expectedViolations.Select(v => (v.RecordKey, v.RuleId)));
    }

    [Fact(DisplayName = "CollectionValidationService_BlindedPreviewMasksBlindedSiblingAndTargetVariables")]
    [Trait("Category", "Unit")]
    public async Task CollectionValidationServiceBlindedPreviewMasksBlindedSiblingAndTargetVariables()
    {
        var enrollment = EnrollmentId.New();
        var participant = ParticipantId.New();

        var randomizationForm = Form(
            enrollment,
            participant,
            "randomization",
            BaseTime.AddMinutes(1),
            ("treatment_assignment", new TextValue("ACTIVE_DRUG")));
        var vitalsForm = Form(
            enrollment,
            participant,
            "vitals",
            BaseTime.AddMinutes(2),
            ("sbp", new QuantityValue(135m, "mm[Hg]")));

        IReadOnlyList<CollectionInstanceRecord> forms = [randomizationForm, vitalsForm];
        var pack = new RulePack(
            RuleAuthority.Sponsor,
            "Blinding check pack",
            [
                MakeRule(
                    "BLIND-CROSS-FORM",
                    "vitals",
                    And(
                        Eq(Var("sbp"), Num(135m)),
                        Eq(Var("randomization.treatment_assignment"), Txt("ACTIVE_DRUG")))),
            ]);

        var packId = LibraryItemId.New();
        var registry = new StubStandardsRegistry(Study, packId, "sponsor.blinding", pack);
        var collectionStore = new StubCollectionRecords(forms);
        var service = new CollectionValidationService(
            new RulePackLoader(registry),
            registry,
            new DotNetRuleEvaluator(),
            collectionStore,
            new StubValidationFindings());

        var blindedWarnings = await service.PreviewFormAsync(
            Tenant,
            vitalsForm,
            new Dictionary<string, ObservationValue?>(StringComparer.Ordinal),
            AsOf,
            unblinded: false,
            TestContext.Current.CancellationToken);
        blindedWarnings.Should().BeEmpty("blinded callers must not infer treatment assignment via cross-form edit checks (K-AUTH-4)");

        var unblindedWarnings = await service.PreviewFormAsync(
            Tenant,
            vitalsForm,
            new Dictionary<string, ObservationValue?>(StringComparer.Ordinal),
            AsOf,
            unblinded: true,
            TestContext.Current.CancellationToken);
        unblindedWarnings.Select(w => w.RuleId).Should().Equal("BLIND-CROSS-FORM");

        var blindedPackPreview = await service.PreviewRulePackAsync(
            Tenant,
            Study,
            packId,
            AsOf,
            Actor.Person("blinded.cra@cadence.test"),
            unblindedEnrollments: new HashSet<EnrollmentId>(),
            TestContext.Current.CancellationToken);
        blindedPackPreview.Violations.Should().BeEmpty();

        var unblindedPackPreview = await service.PreviewRulePackAsync(
            Tenant,
            Study,
            packId,
            AsOf,
            Actor.Person("unblinded.pharmacist@cadence.test"),
            unblindedEnrollments: new HashSet<EnrollmentId> { enrollment },
            TestContext.Current.CancellationToken);
        unblindedPackPreview.Violations.Select(v => v.RuleId).Should().Equal("BLIND-CROSS-FORM");
    }

    [Fact(DisplayName = "CollectionValidationService_PreHydratedPreviewRulePackSkipsListForStudyAndPreservesMasking")]
    [Trait("Category", "Unit")]
    public async Task CollectionValidationServicePreHydratedPreviewRulePackSkipsListForStudyAndPreservesMasking()
    {
        var unblindedEnrollment = EnrollmentId.New();
        var blindedEnrollment = EnrollmentId.New();
        var hiddenEnrollment = EnrollmentId.New();

        var unblindedRand = Form(
            unblindedEnrollment,
            ParticipantId.New(),
            "randomization",
            BaseTime.AddMinutes(1),
            ("treatment_assignment", new TextValue("ACTIVE_DRUG")));
        var unblindedVitals = Form(
            unblindedEnrollment,
            ParticipantId.New(),
            "vitals",
            BaseTime.AddMinutes(2),
            ("sbp", new QuantityValue(135m, "mm[Hg]")));

        var blindedRand = Form(
            blindedEnrollment,
            ParticipantId.New(),
            "randomization",
            BaseTime.AddMinutes(3),
            ("treatment_assignment", new TextValue("ACTIVE_DRUG")));
        var blindedVitals = Form(
            blindedEnrollment,
            ParticipantId.New(),
            "vitals",
            BaseTime.AddMinutes(4),
            ("sbp", new QuantityValue(135m, "mm[Hg]")));

        var hiddenRand = Form(
            hiddenEnrollment,
            ParticipantId.New(),
            "randomization",
            BaseTime.AddMinutes(5),
            ("treatment_assignment", new TextValue("ACTIVE_DRUG")));
        var hiddenVitals = Form(
            hiddenEnrollment,
            ParticipantId.New(),
            "vitals",
            BaseTime.AddMinutes(6),
            ("sbp", new QuantityValue(135m, "mm[Hg]")));

        IReadOnlyList<CollectionInstanceRecord> studyForms =
        [
            unblindedRand,
            unblindedVitals,
            blindedRand,
            blindedVitals,
            hiddenRand,
            hiddenVitals,
        ];

        var pack = new RulePack(
            RuleAuthority.Sponsor,
            "Pre-hydrated preview parity pack",
            [
                MakeRule(
                    "BLIND-CROSS-FORM",
                    "vitals",
                    And(
                        Eq(Var("sbp"), Num(135m)),
                        Eq(Var("randomization.treatment_assignment"), Txt("ACTIVE_DRUG")))),
            ]);

        var packId = LibraryItemId.New();
        var registry = new StubStandardsRegistry(Study, packId, "sponsor.prehydrated", pack);
        var collectionStore = new StubCollectionRecords(studyForms);
        var visibility = new StubNodeVisibility(new Dictionary<NodeRef, MaskReason>
        {
            [NodeRef.For(hiddenEnrollment)] = MaskReason.NotPermitted,
        });
        var service = new CollectionValidationService(
            new RulePackLoader(registry),
            registry,
            new DotNetRuleEvaluator(),
            collectionStore,
            new StubValidationFindings(),
            visibility: visibility);

        var caller = Actor.Person("cra@cadence.test");
        var unblindedSet = new HashSet<EnrollmentId> { unblindedEnrollment };
        var ct = TestContext.Current.CancellationToken;

        var prehydratedPreview = await service.PreviewRulePackAsync(
            Tenant,
            Study,
            packId,
            studyForms,
            AsOf,
            caller,
            unblindedSet,
            ct);
        collectionStore.ListForStudyCalls.Should().Be(0, "pre-hydrated PreviewRulePackAsync must reuse supplied studyForms without calling ListForStudyAsync");
        prehydratedPreview.FormsEvaluated.Should().Be(4, "hiddenEnrollment's 2 forms are masked by INodeVisibility");
        prehydratedPreview.Violations.Should().ContainSingle()
            .Which.FormId.Should().Be(unblindedVitals.CollectionInstanceId);

        var storeFetchedPreview = await service.PreviewRulePackAsync(
            Tenant,
            Study,
            packId,
            AsOf,
            caller,
            unblindedSet,
            ct);
        collectionStore.ListForStudyCalls.Should().Be(1);
        prehydratedPreview.Should().BeEquivalentTo(storeFetchedPreview);
    }

    [Fact(DisplayName = "CollectionValidationService_NarrowPreviewFormAsync_AvoidsFindAsync_MatchesRecordParity_AndResolvesReferencedConceptsOnly")]
    [Trait("Category", "Unit")]
    [KernelRule("K-AUTH-4")]
    public async Task CollectionValidationServiceNarrowPreviewFormAsyncAvoidsFindAsyncMatchesRecordParityAndResolvesReferencedConceptsOnly()
    {
        var ct = TestContext.Current.CancellationToken;
        var enrollment = EnrollmentId.New();
        var participant = ParticipantId.New();

        var sbpConcept = new ConceptRef(ConceptId.New(), 1);
        var dbpConcept = new ConceptRef(ConceptId.New(), 1);
        var armConcept = new ConceptRef(ConceptId.New(), 1);
        var unreferencedBiomarkerConcept = new ConceptRef(ConceptId.New(), 1);
        var designStageOnlyConcept = new ConceptRef(ConceptId.New(), 1);

        var vitals = new CollectionInstanceRecord(
            CollectionInstanceId.New(),
            enrollment,
            participant,
            Study,
            Site,
            ProtocolVersion,
            "vitals",
            PlannedActivityId: "visit.1",
            CollectedAt: BaseTime.AddMinutes(2),
            OpenedBy: "coord@cadence.test",
            OpenedAt: BaseTime.AddMinutes(2),
            Version: 1,
            Items:
            [
                new CollectionItem("sbp", sbpConcept, "mm[Hg]", Required: true),
                new CollectionItem("dbp", dbpConcept, "mm[Hg]", Required: true),
            ],
            Values:
            [
                new CollectedValueView("sbp", ObservationId.New(), sbpConcept, new QuantityValue(130m, "mm[Hg]"), BaseTime.AddMinutes(2), 1, "coord@cadence.test", BaseTime.AddMinutes(2)),
                new CollectedValueView("dbp", ObservationId.New(), dbpConcept, new QuantityValue(85m, "mm[Hg]"), BaseTime.AddMinutes(2), 1, "coord@cadence.test", BaseTime.AddMinutes(2)),
            ],
            Locks: [],
            Assertions: [],
            Attestations: [],
            ContentHash: "sha256:vitals");

        var dispense = new CollectionInstanceRecord(
            CollectionInstanceId.New(),
            enrollment,
            participant,
            Study,
            Site,
            ProtocolVersion,
            "dispense",
            PlannedActivityId: "visit.1",
            CollectedAt: BaseTime.AddMinutes(1),
            OpenedBy: "pharmacist@cadence.test",
            OpenedAt: BaseTime.AddMinutes(1),
            Version: 1,
            Items: [new CollectionItem("arm_code", armConcept, ValueKind: ObservationValueKind.Text, Required: true)],
            Values:
            [
                new CollectedValueView("arm_code", ObservationId.New(), armConcept, new TextValue("ACTIVE"), BaseTime.AddMinutes(1), 1, "pharmacist@cadence.test", BaseTime.AddMinutes(1)),
            ],
            Locks: [],
            Assertions: [],
            Attestations: [],
            ContentHash: "sha256:dispense");

        var design = ProtocolDesignSamples.MinimalDesign() with
        {
            CollectionSpecs =
            [
                new CollectionSpec("vitals", "Vital Signs", vitals.Items),
                new CollectionSpec("dispense", "Drug Dispense", dispense.Items),
                new CollectionSpec(
                    "oncology_panel",
                    "Unreferenced Panel",
                    [
                        new CollectionItem("biomarker_secret", unreferencedBiomarkerConcept, ValueKind: ObservationValueKind.Text),
                        new CollectionItem("design_only_item", designStageOnlyConcept, ValueKind: ObservationValueKind.Text),
                    ]),
            ],
        };

        var designOnlyRule = new Rule(
            "DESIGN-STAGE-ONLY",
            1,
            RuleAuthority.Sponsor,
            new SourceCitation("Protocol Design Spec", "§2", null),
            new RuleApplicability(ValidationStage.Design, null, null, null, "oncology_panel"),
            ValidationSeverity.Warning,
            IsNotEmpty(Var("oncology_panel.design_only_item")),
            "Design-stage rule only.",
            null,
            EffectivePeriod.Always);

        var pack = new RulePack(
            RuleAuthority.Sponsor,
            "Narrow preview parity pack",
            [
                MakeRule("SINGLE-FORM-SBP", "vitals", Eq(Var("sbp"), Num(215m))),
                MakeRule(
                    "CROSS-FORM-BLINDED-ARM",
                    "vitals",
                    And(Eq(Var("sbp"), Num(215m)), Eq(Var("dispense.arm_code"), Txt("ACTIVE")))),
                designOnlyRule,
            ]);

        var packId = LibraryItemId.New();
        var registry = new StubStandardsRegistry(Study, packId, "sponsor.narrow.preview", pack);
        var collectionStore = new StubCollectionRecords([dispense, vitals]);
        var findingStore = new StubValidationFindings();
        var protocolReader = new CountingProtocolVersionReader(ProtocolVersion, design);
        var conceptRegistry = new CountingConceptRegistry(new Dictionary<ConceptRef, ConceptTextMetadata>
        {
            [sbpConcept] = new(null, "Systolic Blood Pressure", "Brachial systolic BP."),
            [dbpConcept] = new(null, "Diastolic Blood Pressure", "Brachial diastolic BP."),
            [armConcept] = new(null, "Investigational Arm Assignment", "Randomization treatment assignment."),
            [unreferencedBiomarkerConcept] = new(null, "Unreferenced Biomarker", "Never opened on enrollment."),
            [designStageOnlyConcept] = new(null, "Design Only Item", "Referenced only by Design-stage rule."),
        });

        var service = new CollectionValidationService(
            new RulePackLoader(registry),
            registry,
            new DotNetRuleEvaluator(),
            collectionStore,
            findingStore,
            protocols: protocolReader,
            concepts: conceptRegistry);

        var overlay = new Dictionary<string, ObservationValue?>(StringComparer.Ordinal)
        {
            ["sbp"] = new QuantityValue(215m, "mm[Hg]"),
        };

        var header = new CollectionInstanceHeader(
            vitals.CollectionInstanceId,
            vitals.EnrollmentId,
            vitals.ParticipantId,
            vitals.StudyId,
            vitals.StudySiteId,
            vitals.ProtocolVersionId,
            vitals.CollectionSpecId,
            vitals.PlannedActivityId,
            vitals.CollectedAt,
            vitals.OpenedAt,
            vitals.Version);

        var blindedHeaderWarnings = await service.PreviewFormAsync(Tenant, header, overlay, AsOf, unblinded: false, ct);
        collectionStore.FindCalls.Should().Be(0, "narrow header PreviewFormAsync must not hydrate CollectionInstanceRecord via FindAsync");
        collectionStore.FindHeaderCalls.Should().Be(0, "caller already supplied CollectionInstanceHeader");
        collectionStore.ListRuleInputsCalls.Should().Be(1);
        findingStore.ListCalls.Should().Be(0);
        conceptRegistry.ResolveTextMetadataManyCalls.Should().Be(1);
        conceptRegistry.LastRequestedRefs.Should().BeEquivalentTo([sbpConcept, dbpConcept, armConcept]);
        conceptRegistry.LastRequestedRefs.Should().NotContain(unreferencedBiomarkerConcept);
        conceptRegistry.LastRequestedRefs.Should().NotContain(designStageOnlyConcept);
        blindedHeaderWarnings.Select(w => w.RuleId).Should().Equal("SINGLE-FORM-SBP");

        var blindedByIdWarnings = await service.PreviewFormAsync(Tenant, vitals.CollectionInstanceId, overlay, AsOf, unblinded: false, ct);
        collectionStore.FindCalls.Should().Be(0, "ID overload must resolve FindHeaderAsync instead of FindAsync");
        collectionStore.FindHeaderCalls.Should().Be(1);
        blindedByIdWarnings.Should().BeEquivalentTo(blindedHeaderWarnings);

        var blindedRecordBaseline = await service.PreviewFormAsync(Tenant, vitals, overlay, AsOf, unblinded: false, ct);
        blindedHeaderWarnings.Should().BeEquivalentTo(blindedRecordBaseline);

        conceptRegistry.ResetCounts();
        var unblindedHeaderWarnings = await service.PreviewFormAsync(Tenant, header, overlay, AsOf, unblinded: true, ct);
        conceptRegistry.ResolveTextMetadataManyCalls.Should().Be(0, "unblinded preview needs no blinded concept lookup");
        var unblindedRecordBaseline = await service.PreviewFormAsync(Tenant, vitals, overlay, AsOf, unblinded: true, ct);
        unblindedHeaderWarnings.Select(w => w.RuleId).Should().Equal("SINGLE-FORM-SBP", "CROSS-FORM-BLINDED-ARM");
        unblindedHeaderWarnings.Should().BeEquivalentTo(unblindedRecordBaseline);
    }

    [Fact(DisplayName = "CollectionValidationService_ScalesLinearlyWithFormsPerEnrollment")]
    [Trait("Category", "Unit")]
    public async Task CollectionValidationServiceScalesLinearlyWithFormsPerEnrollment()
    {
        var pack = new RulePack(
            RuleAuthority.Sponsor,
            "Linear scaling pack",
            [
                MakeRule(
                    "CROSS-FORM-CHECK",
                    "spec_0",
                    And(
                        Eq(Var("item_0"), Num(999m)),
                        Eq(Var("spec_1.item_1"), Num(1m)))),
            ]);
        var packId = LibraryItemId.New();
        var registry = new StubStandardsRegistry(Study, packId, "sponsor.scaling", pack);
        var evaluator = new DotNetRuleEvaluator();

        // Warm up JIT and pack compilation first.
        await RunStudyValidationAllocationAsync(registry, evaluator, enrollments: 2, formsPerEnrollment: 5);

        var smallAllocated = await RunStudyValidationAllocationAsync(registry, evaluator, enrollments: 20, formsPerEnrollment: 10);
        var fourTimesFormsAllocated = await RunStudyValidationAllocationAsync(registry, evaluator, enrollments: 20, formsPerEnrollment: 40);

        // O(M) sibling indexing scales ~4x when forms per enrollment grow 4x (10 -> 40), whereas O(M^2) scaled ~16x.
        var growthRatio = (double)fourTimesFormsAllocated / smallAllocated;
        growthRatio.Should().BeLessThan(6.0, "pre-indexing sibling forms once per enrollment must scale linearly O(M) rather than quadratically O(M^2)");
    }

    private static async Task<long> RunStudyValidationAllocationAsync(
        StubStandardsRegistry registry,
        DotNetRuleEvaluator evaluator,
        int enrollments,
        int formsPerEnrollment)
    {
        var forms = new List<CollectionInstanceRecord>(enrollments * formsPerEnrollment);
        for (var e = 0; e < enrollments; e++)
        {
            var enrollment = EnrollmentId.New();
            var participant = ParticipantId.New();
            for (var f = 0; f < formsPerEnrollment; f++)
            {
                var specId = string.Create(CultureInfo.InvariantCulture, $"spec_{f}");
                forms.Add(Form(
                    enrollment,
                    participant,
                    specId,
                    BaseTime.AddMinutes(f),
                    ("item_0", new QuantityValue(120m, "1")),
                    ("item_1", new QuantityValue(1m, "1")),
                    ("item_2", new TextValue("ok")),
                    ("item_3", new BooleanValue(true))));
            }
        }

        var service = new CollectionValidationService(
            new RulePackLoader(registry),
            registry,
            evaluator,
            new StubCollectionRecords(forms),
            new StubValidationFindings(),
            new CapturingCommandSender());

        var before = GC.GetAllocatedBytesForCurrentThread();
        var result = await service.ValidateStudyCollectionsAsync(
            Tenant,
            Study,
            AsOf,
            BaseTime.AddHours(2),
            "idem-scale",
            "Scaling measurement",
            cancellationToken: TestContext.Current.CancellationToken);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        result.IsSuccess.Should().BeTrue();
        return allocated;
    }

    [Theory(DisplayName = "CollectionValidationService_NamesTheDeclaredItem_InPreviewsAndRecordedFindings")]
    [Trait("Category", "Unit")]
    [KernelRule("K-FIND-1")]
    [InlineData("obs.reason", "reason")]
    [InlineData("reason", "reason")]
    [InlineData(null, "mode")]
    [InlineData("screening.consent", "mode")]
    [InlineData("obs.not_on_the_form", "mode")]
    public async Task CollectionValidationServiceNamesTheDeclaredItemInPreviewsAndRecordedFindings(string? declared, string expected)
    {
        var form = ManualForm(EnrollmentId.New(), BaseTime);
        var sender = new CapturingCommandSender();
        var (service, packId) = ManualReasonService(declared, [form], new StubValidationFindings(), sender);
        var ct = TestContext.Current.CancellationToken;

        var preview = await service.PreviewFormAsync(
            Tenant, form, new Dictionary<string, ObservationValue?>(StringComparer.Ordinal), AsOf, ct);
        var packPreview = await service.PreviewRulePackAsync(Tenant, Study, packId, AsOf, ct);
        await service.ValidateStudyCollectionsAsync(Tenant, Study, AsOf, BaseTime.AddHours(1), "idem-declared", "Declared item check", cancellationToken: ct);

        preview.Should().ContainSingle().Which.ItemId.Should().Be(expected);
        packPreview.Violations.Should().ContainSingle().Which.ItemId.Should().Be(expected);
        sender.LastRun!.Detections.Should().ContainSingle().Which.Target.Variable.Should().Be(expected);
    }

    [Theory(DisplayName = "CollectionValidationService_KeepsTheItemOfAnUnresolvedFinding_UntilItResolves")]
    [Trait("Category", "Unit")]
    [KernelRule("K-FIND-1")]
    [InlineData(FindingStatus.Open, "mode")]
    [InlineData(FindingStatus.Investigating, "mode")]
    [InlineData(FindingStatus.Accepted, "mode")]
    [InlineData(FindingStatus.Explained, "mode")]
    [InlineData(FindingStatus.Resolved, "reason")]
    public async Task CollectionValidationServiceKeepsTheItemOfAnUnresolvedFindingUntilItResolves(FindingStatus status, string expected)
    {
        var form = ManualForm(EnrollmentId.New(), BaseTime);

        // The finding on this form is past the first page of the study's findings.
        var findings = Enumerable.Range(0, FindingQuery.MaxTake)
            .Select(_ => ManualFinding(CollectionInstanceId.New(), FindingStatus.Open))
            .Append(ManualFinding(form.CollectionInstanceId, status))
            .ToList();
        var sender = new CapturingCommandSender();
        var (service, _) = ManualReasonService("obs.reason", [form], new StubValidationFindings(findings), sender);

        await service.ValidateStudyCollectionsAsync(
            Tenant, Study, AsOf, BaseTime.AddHours(1), "idem-unresolved", "Unresolved item check", cancellationToken: TestContext.Current.CancellationToken);

        sender.LastRun!.Detections.Should().ContainSingle().Which.Target.Variable.Should().Be(expected);
    }

    [Fact(DisplayName = "CollectionValidationService_BlindedPreviewMasksARuleThatDeclaresABlindedItem")]
    [Trait("Category", "Unit")]
    public async Task CollectionValidationServiceBlindedPreviewMasksARuleThatDeclaresABlindedItem()
    {
        var form = Form(
            EnrollmentId.New(),
            ParticipantId.New(),
            "obs",
            BaseTime,
            ("mode", new TextValue("MANUAL")),
            ("reason", null),
            ("treatment_assignment", new TextValue("ACTIVE_DRUG")));
        var (service, packId) = ManualReasonService("obs.treatment_assignment", [form], new StubValidationFindings(), new CapturingCommandSender());
        var ct = TestContext.Current.CancellationToken;
        var noDraft = new Dictionary<string, ObservationValue?>(StringComparer.Ordinal);

        (await service.PreviewFormAsync(Tenant, form, noDraft, AsOf, unblinded: false, ct)).Should().BeEmpty();
        (await service.PreviewRulePackAsync(
            Tenant, Study, packId, AsOf, Actor.Person("blinded.cra@cadence.test"), unblindedEnrollments: new HashSet<EnrollmentId>(), ct))
            .Violations.Should().BeEmpty();
        (await service.PreviewFormAsync(Tenant, form, noDraft, AsOf, unblinded: true, ct))
            .Should().ContainSingle().Which.ItemId.Should().Be("treatment_assignment");
    }

    private const string ManualPackKey = "sponsor.manual";
    private const string ManualRuleId = "MANUAL-REASON";

    private static CollectionInstanceRecord ManualForm(EnrollmentId enrollment, DateTimeOffset openedAt) =>
        Form(enrollment, ParticipantId.New(), "obs", openedAt, ("signal", new QuantityValue(50m, "1")), ("mode", new TextValue("MANUAL")), ("reason", null));

    /// <summary>A service over a rule shaped like ARC-01 EC02: it reads the mode first and is about the reason.</summary>
    private static (CollectionValidationService Service, LibraryItemId PackId) ManualReasonService(
        string? declared, IReadOnlyList<CollectionInstanceRecord> forms, IValidationFindings findings, IKernelCommandSender sender)
    {
        var pack = new RulePack(
            RuleAuthority.Sponsor,
            "Manual reason pack",
            [
                MakeRule(
                    ManualRuleId,
                    "obs",
                    And(Eq(Var("obs.mode"), Txt("MANUAL")), new FunctionExpression(RuleFunction.IsEmpty, [Var("obs.reason")])),
                    declared),
            ]);
        var packId = LibraryItemId.New();
        var registry = new StubStandardsRegistry(Study, packId, ManualPackKey, pack);
        var service = new CollectionValidationService(
            new RulePackLoader(registry), registry, new DotNetRuleEvaluator(), new StubCollectionRecords(forms), findings, sender);
        return (service, packId);
    }

    private static ValidationFindingView ManualFinding(CollectionInstanceId form, FindingStatus status)
    {
        var target = new FindingTarget(FindingTargetKind.DatasetRecord, "obs", form.Value.ToString("D"), "mode");
        return new ValidationFindingView(
            ValidationFindingId.For(Tenant, new FindingIdentity(Study, ValidationStage.Collection, ManualPackKey, ManualRuleId, target)),
            Study,
            ValidationStage.Collection,
            ManualPackKey,
            LibraryItemId.New(),
            ManualRuleId,
            RuleVersion: 1,
            ValidationSeverity.Warning,
            target,
            "Manual without a reason.",
            Expected: null,
            Observed: [],
            Standard: null,
            StandardVersion: null,
            Agency: null,
            status,
            FirstDetectedRun: ValidationRunId.New(BaseTime),
            LastDetectedRun: ValidationRunId.New(BaseTime),
            ResolvedBy: null,
            Classification: null,
            Decision: null);
    }

    private static CollectionInstanceRecord Form(
        EnrollmentId enrollment,
        ParticipantId participant,
        string specId,
        DateTimeOffset openedAt,
        params (string ItemId, ObservationValue? Value)[] items)
    {
        var specItems = new List<CollectionItem>(items.Length);
        var values = new List<CollectedValueView>(items.Length);
        foreach (var (itemId, value) in items)
        {
            var concept = new ConceptRef(ConceptId.New(), 1);
            specItems.Add(new CollectionItem(itemId, concept));
            if (value is not null)
            {
                values.Add(new CollectedValueView(
                    itemId,
                    ObservationId.New(),
                    concept,
                    value,
                    openedAt,
                    Revision: 1,
                    RecordedBy: "coord@cadence.test",
                    RecordedAt: openedAt));
            }
        }

        return new CollectionInstanceRecord(
            CollectionInstanceId.New(),
            enrollment,
            participant,
            Study,
            Site,
            ProtocolVersion,
            specId,
            PlannedActivityId: null,
            CollectedAt: openedAt,
            OpenedBy: "coord@cadence.test",
            OpenedAt: openedAt,
            Version: 1,
            specItems,
            values,
            Locks: [],
            Assertions: [],
            Attestations: [],
            ContentHash: null);
    }

    private static Rule MakeRule(string id, string dataset, RuleExpression condition, string? variable = null) =>
        new(
            id,
            Version: 1,
            RuleAuthority.Sponsor,
            new SourceCitation("Sponsor Edit Check Specification", "§1", null),
            new RuleApplicability(ValidationStage.Collection, null, null, null, dataset, variable),
            ValidationSeverity.Warning,
            condition,
            $"Rule {id} triggered.",
            "Verify recorded values.",
            EffectivePeriod.Always);

    private static VariableExpression Var(string name) => new(name);

    private static LiteralExpression Num(decimal value) => new(RuleValue.FromNumber(value));

    private static LiteralExpression Txt(string value) => new(RuleValue.FromText(value));

    private static ComparisonExpression Eq(RuleExpression left, RuleExpression right) =>
        new(ComparisonOperator.Equal, left, right);

    private static LogicalExpression And(params RuleExpression[] items) =>
        new(LogicalOperator.And, items);

    private static FunctionExpression IsNotEmpty(RuleExpression arg) =>
        new(RuleFunction.IsNotEmpty, [arg]);

    private sealed class StubStandardsRegistry : IStandardsRegistry
    {
        private readonly StudyId _study;
        private readonly LibraryItemView _item;
        private readonly StudyStandardsProfileView _profile;

        public StubStandardsRegistry(StudyId study, LibraryItemId itemId, string key, RulePack pack)
        {
            _study = study;
            _item = new LibraryItemView(
                itemId,
                LibraryItemKind.RulePack,
                key,
                1,
                pack.Title,
                RulePackJson.ToJson(pack),
                new string('c', 64),
                GovernanceStatus.Approved,
                [],
                AttestationId.New(),
                null);
            _profile = new StudyStandardsProfileView(StudyStandardsProfileId.New(), study, 1, [], [], [itemId]);
        }

        public Task<LibraryItemView?> FindLibraryItemAsync(TenantId tenant, LibraryItemId id, CancellationToken cancellationToken) =>
            Task.FromResult(id == _item.Id ? _item : null);

        public Task<StudyStandardsProfileView?> FindStudyStandardsAsync(TenantId tenant, StudyId study, CancellationToken cancellationToken) =>
            Task.FromResult(study == _study ? _profile : null);

        public Task<IReadOnlyList<StandardVersionSummary>> ListStandardVersionsAsync(TenantId tenant, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<StandardVersionSummary>>([]);

        public Task<StandardVersionSummary?> FindStandardVersionAsync(TenantId tenant, StandardVersionId id, CancellationToken cancellationToken) =>
            Task.FromResult<StandardVersionSummary?>(null);

        public Task<StandardVersionSummary?> FindStandardVersionAsync(TenantId tenant, string standardCode, string version, CancellationToken cancellationToken) =>
            Task.FromResult<StandardVersionSummary?>(null);

        public Task<StandardPackage?> GetStandardPackageAsync(TenantId tenant, StandardVersionId id, CancellationToken cancellationToken) =>
            Task.FromResult<StandardPackage?>(null);

        public Task<IReadOnlyList<LibraryItemView>> ListLibraryItemVersionsAsync(TenantId tenant, LibraryItemKind kind, string key, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<LibraryItemView>>([]);
    }

    private sealed class StubCollectionRecords(IReadOnlyList<CollectionInstanceRecord> records) : ICollectionInstanceRecords
    {
        public int FindCalls { get; private set; }
        public int FindHeaderCalls { get; private set; }
        public int ListRuleInputsCalls { get; private set; }
        public int ListForStudyCalls { get; private set; }

        public Task<CollectionInstanceRecord?> FindAsync(TenantId tenant, CollectionInstanceId instance, CancellationToken cancellationToken)
        {
            FindCalls++;
            return Task.FromResult(records.FirstOrDefault(r => r.CollectionInstanceId == instance));
        }

        public Task<CollectionInstanceHeader?> FindHeaderAsync(TenantId tenant, CollectionInstanceId instance, CancellationToken cancellationToken = default)
        {
            FindHeaderCalls++;
            var r = records.FirstOrDefault(x => x.CollectionInstanceId == instance);
            return Task.FromResult(r is null
                ? null
                : new CollectionInstanceHeader(
                    r.CollectionInstanceId,
                    r.EnrollmentId,
                    r.ParticipantId,
                    r.StudyId,
                    r.StudySiteId,
                    r.ProtocolVersionId,
                    r.CollectionSpecId,
                    r.PlannedActivityId,
                    r.CollectedAt,
                    r.OpenedAt,
                    r.Version));
        }

        public Task<IReadOnlyList<CollectionRuleInput>> ListRuleInputsForEnrollmentAsync(TenantId tenant, EnrollmentId enrollment, CancellationToken cancellationToken = default)
        {
            ListRuleInputsCalls++;
            return Task.FromResult<IReadOnlyList<CollectionRuleInput>>([.. records.Where(r => r.EnrollmentId == enrollment).Select(CollectionRuleInput.From)]);
        }

        public Task<IReadOnlyList<CollectionInstanceSummary>> ListForEnrollmentAsync(TenantId tenant, EnrollmentId enrollment, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<CollectionInstanceSummary>>([]);

        public Task<IReadOnlyList<CollectionInstanceRecord>> ListRecordsForEnrollmentAsync(TenantId tenant, EnrollmentId enrollment, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<CollectionInstanceRecord>>([.. records.Where(r => r.EnrollmentId == enrollment)]);

        public Task<IReadOnlyList<CollectionInstanceRecord>> ListForStudyAsync(TenantId tenant, StudyId study, CancellationToken cancellationToken)
        {
            ListForStudyCalls++;
            return Task.FromResult<IReadOnlyList<CollectionInstanceRecord>>([.. records.Where(r => r.StudyId == study)]);
        }
    }

    private sealed class StubNodeVisibility(IReadOnlyDictionary<NodeRef, MaskReason> configuredMasks) : INodeVisibility
    {
        public ValueTask<IReadOnlyDictionary<NodeRef, MaskReason>> MaskAsync(
            TenantId tenant,
            Actor reader,
            IReadOnlyCollection<NodeRef> nodes,
            CancellationToken cancellationToken)
        {
            var matched = new Dictionary<NodeRef, MaskReason>();
            foreach (var node in nodes)
            {
                if (configuredMasks.TryGetValue(node, out var reason))
                {
                    matched[node] = reason;
                }
            }

            return ValueTask.FromResult<IReadOnlyDictionary<NodeRef, MaskReason>>(matched);
        }
    }

    private sealed class StubValidationFindings(params IReadOnlyList<ValidationFindingView> views) : IValidationFindings
    {
        public int ListCalls { get; private set; }

        public Task<ValidationFindingView?> FindAsync(TenantId tenant, ValidationFindingId finding, CancellationToken cancellationToken) =>
            Task.FromResult<ValidationFindingView?>(null);

        public Task<FindingPage> ListAsync(TenantId tenant, FindingQuery query, CancellationToken cancellationToken)
        {
            ListCalls++;
            return Task.FromResult(new FindingPage([.. views.Skip(query.Skip).Take(query.Take)], views.Count));
        }

        public Task<ValidationRunSummary?> FindRunAsync(TenantId tenant, ValidationRunId run, CancellationToken cancellationToken) =>
            Task.FromResult<ValidationRunSummary?>(null);
    }

    private sealed class CountingProtocolVersionReader(ProtocolVersionId versionId, ProtocolDesign design)
        : Cadence.Kernel.Protocol.IProtocolVersionReader
    {
        public Task<IReadOnlyList<Cadence.Kernel.Protocol.ProtocolVersionSummary>> ListForStudyAsync(TenantId tenant, StudyId study, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Cadence.Kernel.Protocol.ProtocolVersionSummary>>([]);

        public Task<Cadence.Kernel.Protocol.ProtocolVersionSummary?> GetAsync(TenantId tenant, ProtocolVersionId version, CancellationToken cancellationToken) =>
            Task.FromResult<Cadence.Kernel.Protocol.ProtocolVersionSummary?>(null);

        public Task<SoaMatrix?> GetScheduleOfActivitiesAsync(TenantId tenant, ProtocolVersionId version, CancellationToken cancellationToken) =>
            Task.FromResult<SoaMatrix?>(null);

        public Task<ProtocolDesign?> GetDesignAsync(TenantId tenant, ProtocolVersionId version, CancellationToken cancellationToken) =>
            Task.FromResult(version == versionId ? design : null);

        public Task<IReadOnlyDictionary<ProtocolVersionId, ProtocolDesign>> GetDesignsForStudyAsync(
            TenantId tenant, StudyId study, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<ProtocolVersionId, ProtocolDesign>>(
                new Dictionary<ProtocolVersionId, ProtocolDesign> { [versionId] = design });
    }

    private sealed class CountingConceptRegistry(IReadOnlyDictionary<ConceptRef, ConceptTextMetadata> metadata) : IConceptRegistry
    {
        public int ResolveTextMetadataManyCalls { get; private set; }
        public IReadOnlyCollection<ConceptRef> LastRequestedRefs { get; private set; } = [];

        public void ResetCounts()
        {
            ResolveTextMetadataManyCalls = 0;
            LastRequestedRefs = [];
        }

        public Task<IReadOnlyDictionary<ConceptId, ConceptTextMetadata>> ResolveTextMetadataManyAsync(
            TenantId tenant, IReadOnlyCollection<ConceptRef> concepts, CancellationToken cancellationToken = default)
        {
            ResolveTextMetadataManyCalls++;
            LastRequestedRefs = [.. concepts];
            var found = concepts.Distinct().Where(metadata.ContainsKey).ToDictionary(r => r.ConceptId, r => metadata[r]);
            return Task.FromResult<IReadOnlyDictionary<ConceptId, ConceptTextMetadata>>(found);
        }

        public Task<ConceptVersionView?> ResolveAsync(TenantId tenant, ConceptRef concept, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Preview blinding should use batched ResolveTextMetadataManyAsync, never ResolveAsync.");

        public Task<ConceptVersionView?> GetCurrentAsync(TenantId tenant, ConceptId concept, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Preview blinding should use batched ResolveTextMetadataManyAsync, never GetCurrentAsync.");

        public Task<ConceptVersionView?> FindBiomedicalConceptAsync(TenantId tenant, string cdiscConceptCode, CancellationToken cancellationToken = default) =>
            Task.FromResult<ConceptVersionView?>(null);

        public Task<CodeSystemVersionView?> FindCodeSystemVersionAsync(TenantId tenant, string codeSystemUri, string version, CancellationToken cancellationToken = default) =>
            Task.FromResult<CodeSystemVersionView?>(null);

        public Task<IReadOnlyList<CodeSystemEntryView>> LookupAsync(TenantId tenant, Coding coding, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<CodeSystemEntryView>>([]);

        public Task<IReadOnlyList<CodeSystemEntryView>> GetGroupAsync(TenantId tenant, CodeSystemVersionId version, string groupCode, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<CodeSystemEntryView>>([]);

        public Task<IReadOnlyList<ConceptMappingView>> ResolveCodingAsync(TenantId tenant, Coding coding, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ConceptMappingView>>([]);

        public Task<IReadOnlyList<ConceptMappingView>> GetMappingsAsync(TenantId tenant, ConceptId concept, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ConceptMappingView>>([]);
    }

    private sealed class CapturingCommandSender : IKernelCommandSender
    {
        public RecordValidationRun? LastRun { get; private set; }

        public Task<CommandResult<TResult>> SendAsync<TResult>(
            ICommand<TResult> command,
            CommandMetadata? metadata = null,
            CancellationToken cancellationToken = default)
        {
            if (command is RecordValidationRun run)
            {
                LastRun = run;
                var outcome = new ValidationRunOutcome(run.RunId, run.Detections.Count, run.Detections.Count, 0);
                return Task.FromResult(CommandResult<TResult>.Success((TResult)(object)outcome));
            }

            throw new NotSupportedException($"Unexpected command {command.GetType().Name}");
        }
    }
}
