using System;
using System.Diagnostics.Tracing;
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
using Cadence.Kernel.Domain.Validation;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Knowledge;
using Cadence.Kernel.Persistence.Background;
using Cadence.Kernel.References;
using Cadence.Kernel.Standards;
using Cadence.Kernel.Time;
using Cadence.Kernel.Trust;
using Cadence.Kernel.Validation;
using Cadence.Products.Folio.Ecrf.Application;
using Cadence.Products.Folio.Ecrf.Endpoints;
using Cadence.Rules.Expressions;
using Cadence.Rules.Packs;
using Cadence.Security.Authentication;
using Cadence.Testing;
using Cadence.Testing.Commands;
using Cadence.Testing.Security;
using Cadence.TestSupport.Kernel.Protocol;

using FluentAssertions;

using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Xunit;

using static Cadence.Products.Folio.IntegrationTests.Ecrf.FolioEcrfScenario;

namespace Cadence.Products.Folio.IntegrationTests.Ecrf;

public sealed partial class ExecutionOutboxEditChecksPostgresTests
{
    [Fact(DisplayName = "WarmPreviewTypingBurst_ZeroParsesZeroFindAsync_HitsDelegateCache_PreservesBlindingAndInvalidatesMutableDraft")]
    [KernelRule("K-AUTH-4")]
    [KernelRule("K-AUTH-5")]
    [KernelRule("K-ID-2")]
    public async Task WarmPreviewTypingBurstZeroParsesZeroFindAsyncHitsDelegateCachePreservesBlindingAndInvalidatesMutableDraft()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;

        const string QualifiedPharmacist = "pharmacist.qualified@edit-checks.test";
        const string ExpiredPharmacist = "pharmacist.expired@edit-checks.test";
        const string OutsiderCrc = "outsider.crc@edit-checks.test";

        var baseNow = SystemClock.Instance.UtcNow;
        fixture.Clock.Set(baseNow.AddDays(-12));

        var code = $"T-PV-{Guid.NewGuid():N}"[..16];
        var tenant = TenantId.New();
        await _scenario.OkAsync(
            new ProvisionTenant(tenant, code, "Warm preview burst tenant", FolioEcrfScenario.Key(), FolioEcrfScenario.Reason), ct);
        var (_, study) = await _scenario.NewStudyAsync(tenant, ct);

        // Define concepts: SBP, DBP, AE Term, Blinded Randomization Arm, and an unreferenced panel concept.
        var systolic = await _scenario.OkAsync(
            new DefineConcept(tenant, ConceptId.New(), ConceptOrigin.Sponsor, null, ConceptKind.BiomedicalConcept, "Systolic BP", "Systolic BP.", FolioEcrfScenario.Key(), "Define concept"), ct);
        var diastolic = await _scenario.OkAsync(
            new DefineConcept(tenant, ConceptId.New(), ConceptOrigin.Sponsor, null, ConceptKind.BiomedicalConcept, "Diastolic BP", "Diastolic BP.", FolioEcrfScenario.Key(), "Define concept"), ct);
        var aeTerm = await _scenario.OkAsync(
            new DefineConcept(tenant, ConceptId.New(), ConceptOrigin.Sponsor, null, ConceptKind.DataElement, "AE Term", "Adverse event term.", FolioEcrfScenario.Key(), "Define concept"), ct);
        var blindedArm = await _scenario.OkAsync(
            new DefineConcept(tenant, ConceptId.New(), ConceptOrigin.Sponsor, null, ConceptKind.BiomedicalConcept, "Randomization Treatment Assignment", "Blinded investigational arm.", FolioEcrfScenario.Key(), "Define concept"), ct);
        var unreferencedPanelConcept = await _scenario.OkAsync(
            new DefineConcept(tenant, ConceptId.New(), ConceptOrigin.Sponsor, null, ConceptKind.DataElement, "Unreferenced Panel Field", "Unreferenced panel item.", FolioEcrfScenario.Key(), "Define concept"), ct);

        // Build a frozen protocol version whose serialized Content exceeds the 85 KB LOH threshold (>110 KB JSON, >220 KB UTF-16 string).
        var largePanelItems = Enumerable.Range(1, 700)
            .Select(i => new Cadence.Kernel.Protocol.Design.CollectionItem(
                $"item.panel_{i:D4}",
                unreferencedPanelConcept,
                ValueKind: ObservationValueKind.Text))
            .ToArray();

        var design = ProtocolDesignSamples.MinimalDesign() with
        {
            Epochs = [new Cadence.Kernel.Protocol.Design.Epoch("ep.treatment", "Treatment", 1)],
            PlannedActivities =
            [
                new Cadence.Kernel.Protocol.Design.PlannedActivity(
                    VisitId,
                    "Week 12 visit",
                    "ep.treatment",
                    [Cadence.Kernel.Protocol.Design.ActivityLocation.Site],
                    [SpecId, "cs.ae", "cs.dispense"],
                    new Cadence.Kernel.Protocol.Design.ActivityTiming(84, 3, 3)),
            ],
            CollectionSpecs =
            [
                new Cadence.Kernel.Protocol.Design.CollectionSpec(
                    SpecId,
                    "Vital signs",
                    [
                        new Cadence.Kernel.Protocol.Design.CollectionItem(Systolic, systolic, "mm[Hg]", Required: true),
                        new Cadence.Kernel.Protocol.Design.CollectionItem(Diastolic, diastolic, "mm[Hg]", Required: true),
                    ]),
                new Cadence.Kernel.Protocol.Design.CollectionSpec(
                    "cs.ae",
                    "Adverse Events",
                    [
                        new Cadence.Kernel.Protocol.Design.CollectionItem("item.ae_term", aeTerm, ValueKind: ObservationValueKind.Text),
                    ]),
                new Cadence.Kernel.Protocol.Design.CollectionSpec(
                    "cs.dispense",
                    "Investigational Drug Dispense",
                    [
                        new Cadence.Kernel.Protocol.Design.CollectionItem("item.arm", blindedArm, ValueKind: ObservationValueKind.Text, Required: true),
                    ]),
                new Cadence.Kernel.Protocol.Design.CollectionSpec(
                    "cs.large_unreferenced",
                    "Large Unreferenced Genomics Panel",
                    largePanelItems),
            ],
        };

        var protocolJson = Cadence.Kernel.Protocol.Design.ProtocolDesignDocument.Write(design);
        protocolJson.Length.Should().BeGreaterThan(90_000, "serialized protocol JSON must exceed the 85 KB Large Object Heap threshold");

        var versionId = ProtocolVersionId.New();
        (await _scenario.CreateDraftAsync(tenant, study, versionId, ct, protocolJson)).IsSuccess.Should().BeTrue();
        var inReview = await _scenario.OkAsync(new SubmitProtocolVersionForReview(tenant, versionId, FolioEcrfScenario.Key(), "Submit for review"), ct);
        var signature = await _scenario.OkAsync(_scenario.AttestCommand(tenant, AttestationMeaning.Approved, FolioEcrfScenario.Target(inReview)), ct);
        await _scenario.OkAsync(new ApproveProtocolVersion(tenant, versionId, signature, FolioEcrfScenario.Key(), "Approve protocol"), ct);

        var ethicsBytes = System.Text.Encoding.UTF8.GetBytes($"ethics-{Guid.NewGuid():N}");
        var ethicsVersion = ArtifactVersionId.New();
        await _scenario.OkAsync(
            new RegisterArtifact(
                tenant,
                ArtifactId.New(),
                ethicsVersion,
                ArtifactKind.EthicsApproval,
                study,
                "Ethics approval",
                new ArtifactContent(ContentHash.OfBytes(ethicsBytes), ethicsBytes.Length, "application/pdf", "blob://evidence/ethics-pv.pdf"),
                FolioEcrfScenario.Key(),
                "Filed ethics"),
            ct);
        var effectivity = EffectivityId.New();
        await _scenario.OkAsync(
            new DeclareEffectivity(tenant, effectivity, versionId, Cadence.Kernel.Execution.EffectivityScope.Study(), _scenario.Tick(), FolioEcrfScenario.Key(), "Study-wide"), ct);
        await _scenario.OkAsync(
            new ChangeEffectivityStatus(tenant, effectivity, Cadence.Kernel.Execution.EffectivityStatus.Effective, _scenario.Tick(), [ethicsVersion], FolioEcrfScenario.Key(), "Made effective"), ct);

        var siteA = await _scenario.AddStudySiteAsync(tenant, study, ct);
        var siteB = await _scenario.AddStudySiteAsync(tenant, study, ct);
        var enrollment = await _scenario.ScreenAsync(tenant, siteA, ct);

        // Require an active "unblind_training" qualification for enrollment.unblind on this study (K-AUTH-5).
        await _scenario.OkAsync(
            new DefineQualificationRequirement(
                tenant,
                QualificationRequirementId.New(),
                "enrollment.unblind",
                "unblind_training",
                null,
                AuthorityScope.Study(study),
                _scenario.Tick(),
                null,
                FolioEcrfScenario.Key(),
                "Unblinding requires valid training"),
            ct);

        var trainingBytes = System.Text.Encoding.UTF8.GetBytes($"training-{Guid.NewGuid():N}");
        var trainingVersion = ArtifactVersionId.New();
        await _scenario.OkAsync(
            new RegisterArtifact(
                tenant,
                ArtifactId.New(),
                trainingVersion,
                ArtifactKind.TrainingRecord,
                study,
                "Unblinding training certificate",
                new ArtifactContent(ContentHash.OfBytes(trainingBytes), trainingBytes.Length, "application/pdf", "blob://evidence/training-pv.pdf"),
                FolioEcrfScenario.Key(),
                "Filed training certificate"),
            ct);

        var trainingRegisteredAt = _scenario.Tick();
        await _scenario.OkAsync(
            new RecordQualification(
                tenant,
                QualificationId.New(),
                Actor.Person(QualifiedPharmacist),
                QualificationKind.Training,
                "unblind_training",
                null,
                trainingVersion,
                trainingRegisteredAt,
                baseNow.AddDays(30),
                FolioEcrfScenario.Key(),
                "Active pharmacist unblinding training"),
            ct);
        await _scenario.OkAsync(
            new RecordQualification(
                tenant,
                QualificationId.New(),
                Actor.Person(ExpiredPharmacist),
                QualificationKind.Training,
                "unblind_training",
                null,
                trainingVersion,
                trainingRegisteredAt,
                baseNow.AddDays(-2),
                FolioEcrfScenario.Key(),
                "Expired pharmacist unblinding training"),
            ct);

        fixture.Clock.Set(baseNow.AddHours(-1));

        foreach (var (actor, capabilities, scope) in new (Actor, string[], AuthorityScope)[]
        {
            (Actor.Person(Crc), ["collection.open", "collection.record"], AuthorityScope.StudySite(siteA)),
            (Actor.Person(OutsiderCrc), ["collection.open", "collection.record"], AuthorityScope.StudySite(siteB)),
            (Actor.Person(QualifiedPharmacist), ["collection.open", "collection.record", "enrollment.unblind"], AuthorityScope.StudySite(siteA)),
            (Actor.Person(ExpiredPharmacist), ["collection.open", "collection.record", "enrollment.unblind"], AuthorityScope.StudySite(siteA)),
            (Actor.ServiceAccount("execution-forms"), ["execution.form.open"], AuthorityScope.Tenant()),
            (Actor.ServiceAccount("execution-queries"), ["observation.query", "observation.query.answer", "assertion.retract"], AuthorityScope.Tenant()),
            (Actor.ServiceAccount(AlertMonitorOnVerifiedObservationCorrected.Name), ["execution.query.manage"], AuthorityScope.Tenant()),
            (Actor.ServiceAccount(EvaluateEditChecksOnCollectionChanged.Name), ["validation_run.record", "collection.record_unasked", "execution.query.raise", "execution.query.manage"], AuthorityScope.Tenant()),
        })
        {
            foreach (var capability in capabilities)
            {
                await _scenario.OkAsync(
                    new IssueGrant(tenant, GrantId.New(), actor, capability, null, scope, _scenario.Tick(), null, false, FolioEcrfScenario.Key(), "Granted for preview test"),
                    ct);
            }
        }

        // Pin a RulePack containing single-form, unblinded cross-form, and blinded cross-form edit checks.
        var sbpVar = new VariableExpression(Systolic);
        var aeVar = new VariableExpression("cs.ae.item.ae_term");
        var armVar = new VariableExpression("cs.dispense.item.arm");
        var pack = new RulePack(
            RuleAuthority.Study,
            "Warm Preview Burst Pack",
            [
                new Rule(
                    "VS_SBP_HIGH",
                    1,
                    RuleAuthority.Study,
                    new SourceCitation("Test Validation Plan", "§1", null),
                    new RuleApplicability(ValidationStage.Collection, null, null, null, SpecId),
                    ValidationSeverity.Warning,
                    new ComparisonExpression(ComparisonOperator.Greater, sbpVar, new LiteralExpression(RuleValue.FromNumber(200m))),
                    "Systolic BP exceeds 200 mm[Hg].",
                    "Confirm cuff reading.",
                    EffectivePeriod.Always),
                new Rule(
                    "VS_CROSS_AE",
                    1,
                    RuleAuthority.Study,
                    new SourceCitation("Test Validation Plan", "§2", null),
                    new RuleApplicability(ValidationStage.Collection, null, null, null, SpecId),
                    ValidationSeverity.Warning,
                    new LogicalExpression(
                        LogicalOperator.And,
                        [
                            new ComparisonExpression(ComparisonOperator.Greater, sbpVar, new LiteralExpression(RuleValue.FromNumber(200m))),
                            new ComparisonExpression(ComparisonOperator.Equal, aeVar, new LiteralExpression(RuleValue.FromText("HEADACHE"))),
                        ]),
                    "Elevated SBP accompanies reported headache AE.",
                    "Review AE correlation.",
                    EffectivePeriod.Always),
                new Rule(
                    "VS_CROSS_BLINDED_ARM",
                    1,
                    RuleAuthority.Study,
                    new SourceCitation("Test Validation Plan", "§3", null),
                    new RuleApplicability(ValidationStage.Collection, null, null, null, SpecId),
                    ValidationSeverity.Warning,
                    new LogicalExpression(
                        LogicalOperator.And,
                        [
                            new ComparisonExpression(ComparisonOperator.Greater, sbpVar, new LiteralExpression(RuleValue.FromNumber(200m))),
                            new ComparisonExpression(ComparisonOperator.Equal, armVar, new LiteralExpression(RuleValue.FromText("ACTIVE_DRUG"))),
                        ]),
                    "Active treatment arm hypertension check.",
                    "Unblinded pharmacist review.",
                    EffectivePeriod.Always),
            ]);
        var packItemId = LibraryItemId.New();
        var draftedPack = await _scenario.OkAsync(
            new DraftLibraryItem(tenant, packItemId, LibraryItemKind.RulePack, "warm-preview-checks", pack.Title, RulePackJson.ToJson(pack), [], FolioEcrfScenario.Key(), "Drafted pack"),
            ct);
        var packAttestation = await _scenario.OkAsync(
            _scenario.AttestCommand(tenant, AttestationMeaning.Approved, new AttestationTarget(NodeKinds.LibraryItem, packItemId.Value, draftedPack.ContentHash)),
            ct);
        await _scenario.OkAsync(
            new ApproveLibraryItem(tenant, packItemId, packAttestation, FolioEcrfScenario.Key(), "Approved pack"),
            ct);
        var standardId = await RegisterApprovedCdashStandardAsync(tenant, ct);
        await _scenario.OkAsync(
            new DeclareStudyStandards(tenant, study, StudyStandardsProfileId.New(), [standardId], [], [packItemId], FolioEcrfScenario.Key(), "Pinned pack"),
            ct);

        var subject = new FolioEcrfScenario.Subject(tenant, study, siteA, enrollment);
        var vitalsId = (await _scenario.OkAsync(Open(subject, CollectionInstanceId.New(), _scenario.Tick(), SpecId), ct)).CollectionInstanceId;
        var aeId = (await _scenario.OkAsync(Open(subject, CollectionInstanceId.New(), _scenario.Tick(), "cs.ae"), ct)).CollectionInstanceId;
        var dispenseId = (await _scenario.OkAsync(Open(subject, CollectionInstanceId.New(), _scenario.Tick(), "cs.dispense"), ct)).CollectionInstanceId;

        await _scenario.OkAsync(
            Save(new Form(subject, versionId, aeId), new CollectedValue("item.ae_term", new TextValue("HEADACHE"), 0)), ct);
        await _scenario.OkAsync(
            Save(new Form(subject, versionId, dispenseId), new CollectedValue("item.arm", new TextValue("ACTIVE_DRUG"), 0)), ct);
        await RelayAsync(ct);

        using var crc = Client(code, Crc);
        using var outsider = Client(code, OutsiderCrc);
        using var qualifiedPharmacist = Client(code, QualifiedPharmacist);
        using var expiredPharmacist = Client(code, ExpiredPharmacist);

        var previewUrl = $"{FormEndpoints.RoutePrefix}/{vitalsId.Value:D}/preview";

        // 1. HTTP contract status codes: 400 invalid payload, 404 unknown form, 403 unauthorized enrollment.
        using (var badPayload = await crc.SendAsync(Request(HttpMethod.Post, previewUrl, null, new { values = (object?)null }), ct))
        {
            badPayload.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }

        using (var missingForm = await crc.SendAsync(
            Request(HttpMethod.Post, $"{FormEndpoints.RoutePrefix}/{Guid.CreateVersion7():D}/preview", null, new { values = Array.Empty<object>() }), ct))
        {
            missingForm.StatusCode.Should().Be(HttpStatusCode.NotFound);
        }

        using (var forbidden = await outsider.SendAsync(
            Request(HttpMethod.Post, previewUrl, null, new { values = Array.Empty<object>() }), ct))
        {
            forbidden.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }

        // 2. Blinding & qualification parity (K-AUTH-4, K-AUTH-5) against full CollectionInstanceRecord baseline.
        object OverlayBody(decimal sbpValue) => new
        {
            values = new object[]
            {
                new { item_id = Systolic, value = new { type = "quantity", value = sbpValue, unit = "mm[Hg]" } },
                new { item_id = Diastolic, value = new { type = "quantity", value = 85m, unit = "mm[Hg]" } },
            },
        };

        var crcPreview = await SendAsync<FormPreviewResponse>(crc, HttpMethod.Post, previewUrl, null, OverlayBody(225m), HttpStatusCode.OK, ct);
        crcPreview.Warnings.Select(w => w.RuleId).Should().Equal("VS_SBP_HIGH", "VS_CROSS_AE");

        var expiredPreview = await SendAsync<FormPreviewResponse>(expiredPharmacist, HttpMethod.Post, previewUrl, null, OverlayBody(225m), HttpStatusCode.OK, ct);
        expiredPreview.Warnings.Should().BeEquivalentTo(crcPreview.Warnings, "expired qualification denies enrollment.unblind (K-AUTH-5)");

        var unblindedPreview = await SendAsync<FormPreviewResponse>(qualifiedPharmacist, HttpMethod.Post, previewUrl, null, OverlayBody(225m), HttpStatusCode.OK, ct);
        unblindedPreview.Warnings.Select(w => w.RuleId).Should().Equal("VS_SBP_HIGH", "VS_CROSS_AE", "VS_CROSS_BLINDED_ARM");

        // Compare against full CollectionInstanceRecord PreviewFormAsync baseline from host DI.
        using (var scope = _host!.Services.CreateScope())
        {
            var validation = scope.ServiceProvider.GetRequiredService<ICollectionValidationService>();
            var fullRecord = (await fixture.CollectionInstanceRecords.FindAsync(tenant, vitalsId, ct))!;
            var overlayMap = new System.Collections.Generic.Dictionary<string, ObservationValue?>(StringComparer.Ordinal)
            {
                [Systolic] = new QuantityValue(225m, "mm[Hg]"),
                [Diastolic] = new QuantityValue(85m, "mm[Hg]"),
            };
            var asOf = DateOnly.FromDateTime(SystemClock.Instance.UtcNow.UtcDateTime);
            var baselineBlinded = await validation.PreviewFormAsync(tenant, fullRecord, overlayMap, asOf, unblinded: false, ct);
            var baselineUnblinded = await validation.PreviewFormAsync(tenant, fullRecord, overlayMap, asOf, unblinded: true, ct);

            crcPreview.Warnings.Select(w => (w.RuleId, w.ItemId, w.Message))
                .Should().Equal(baselineBlinded.Select(w => (w.RuleId, w.ItemId, w.Message)));
            unblindedPreview.Warnings.Select(w => (w.RuleId, w.ItemId, w.Message))
                .Should().Equal(baselineUnblinded.Select(w => (w.RuleId, w.ItemId, w.Message)));
        }

        // 3. Warm 10-pause typing burst for both unblinded and blinded callers:
        //    zero ProtocolDesignDocument.Read, zero RulePackJson.Read, zero FindAsync, zero validation_findings SQL,
        //    zero RulePack recompilations, zero LOH protocol/rule-pack string projections, and bounded burst allocations
        //    (process-wide Gen2 GC counts are not asserted because concurrent runner activity can trigger them).
        var evaluator = (Cadence.Rules.Evaluation.DotNetRuleEvaluator)_host.Services.GetRequiredService<Cadence.Rules.Evaluation.IRuleEvaluator>();
        var hostProtocolReader = _host.Services.GetRequiredService<Cadence.Kernel.Protocol.IProtocolVersionReader>();
        using var sql = ExecutionFormProjectionPerfPostgresTests.EfSqlCounter.Start();

        // Confirm that hydrating raw >90 KB ProtocolVersion.Content places the UTF-16 string directly in Gen2 (LOH).
        var rawContent = await hostProtocolReader.GetContentAsync(tenant, versionId, ct);
        rawContent.Should().NotBeNull();
        rawContent!.Length.Should().BeGreaterThan(90_000);
        GC.GetGeneration(rawContent).Should().Be(GC.MaxGeneration,
            "hydrating >90 KB UTF-16 ProtocolVersion.Content (>180 KB) allocates directly on the Large Object Heap");

        foreach (var (client, isBlinded, maxSelectsPerPause) in new (HttpClient Client, bool IsBlinded, int MaxSelectsPerPause)[]
        {
            (qualifiedPharmacist, false, 8),
            (crc, true, 10),
        })
        {
            // Warm up caches and connection pool once before measuring the 10-pause typing burst.
            await SendAsync<FormPreviewResponse>(client, HttpMethod.Post, previewUrl, null, OverlayBody(221m), HttpStatusCode.OK, ct);

            var beforeBurstBytes = GC.GetTotalAllocatedBytes(precise: true);
            var compiledBefore = evaluator.CompiledPackCount;
            _recordsSpy!.Reset();
            sql.Reset();

            using (var designReads = Cadence.Kernel.Protocol.Design.ProtocolDesignDocument.MeasureReads())
            using (var rulePackReads = RulePackJson.MeasureReads())
            {
                for (var pause = 0; pause < 10; pause++)
                {
                    var resp = await SendAsync<FormPreviewResponse>(
                        client,
                        HttpMethod.Post,
                        previewUrl,
                        null,
                        OverlayBody(222m + pause),
                        HttpStatusCode.OK,
                        ct);
                    resp.Warnings.Should().HaveCount(isBlinded ? 2 : 3);
                }

                designReads.Count.Should().Be(0, "warm preview must execute zero ProtocolDesignDocument.Read calls");
                rulePackReads.Count.Should().Be(0, "warm preview must execute zero RulePackJson.Read calls");
            }

            var burstAllocatedBytes = GC.GetTotalAllocatedBytes(precise: true) - beforeBurstBytes;
            var compiledDelta = evaluator.CompiledPackCount - compiledBefore;

            _recordsSpy.FindCalls.Should().Be(0, "warm preview must execute zero FindAsync calls");
            _recordsSpy.FindHeaderCalls.Should().Be(10);
            compiledDelta.Should().Be(0, "warm preview must hit DotNetRuleEvaluator's ConditionalWeakTable delegate cache");
            sql.Commands.Should().NotContain(cmd => cmd.Contains("validation_findings", StringComparison.OrdinalIgnoreCase),
                "preview must execute zero LoadActiveErrorFindingTargetsAsync finding-ledger queries");
            sql.Commands.Should().NotContain(cmd => cmd.Contains("concept_mappings", StringComparison.OrdinalIgnoreCase),
                "blinded concept text lookup must skip concept_mappings");
            sql.Commands.Where(cmd => cmd.Contains("protocol_versions", StringComparison.OrdinalIgnoreCase))
                .Should().NotContain(cmd => cmd.Contains("content,", StringComparison.OrdinalIgnoreCase) || cmd.Contains(".content", StringComparison.OrdinalIgnoreCase),
                    "warm frozen protocol version lookups must read scalar ContentHash only, never >85 KB LOH Content strings");
            sql.Commands.Where(cmd => cmd.Contains("library_items", StringComparison.OrdinalIgnoreCase))
                .Should().NotContain(cmd => cmd.Contains("spec_json", StringComparison.OrdinalIgnoreCase),
                    "warm pinned rule pack lookups must read scalar ContentHash only, never SpecJson strings");
            sql.SelectCount.Should().BeLessThanOrEqualTo(10 * maxSelectsPerPause);
            burstAllocatedBytes.Should().BeLessThan(16 * 1024 * 1024,
                "warm 10-pause typing burst (~12.6 MB baseline) must stay tightly bounded without per-keystroke protocol or rule-pack projections");
        }

        // 4. Mutable Draft protocol version (ContentHash is null) caches unchanged reads via SHA-256 digest and invalidates on edit.
        var (_, draftStudy) = await _scenario.NewStudyAsync(tenant, ct);
        var draftId = ProtocolVersionId.New();
        var draftDesignV1 = ProtocolDesignSamples.MinimalDesign();
        (await _scenario.CreateDraftAsync(tenant, draftStudy, draftId, ct, Cadence.Kernel.Protocol.Design.ProtocolDesignDocument.Write(draftDesignV1)))
            .IsSuccess.Should().BeTrue();
        using (var reads = Cadence.Kernel.Protocol.Design.ProtocolDesignDocument.MeasureReads())
        {
            (await hostProtocolReader.GetDesignAsync(tenant, draftId, ct)).Should().NotBeNull();
            reads.Count.Should().Be(1);
        }

        using (var reads = Cadence.Kernel.Protocol.Design.ProtocolDesignDocument.MeasureReads())
        {
            (await hostProtocolReader.GetDesignAsync(tenant, draftId, ct)).Should().NotBeNull();
            reads.Count.Should().Be(0, "unchanged mutable Draft version reuses chunked SHA-256 digest cache");
        }

        var draftDesignV2 = draftDesignV1 with
        {
            CollectionSpecs =
            [
                new Cadence.Kernel.Protocol.Design.CollectionSpec(
                    "cs.revised_draft",
                    "Revised Draft Form",
                    [new Cadence.Kernel.Protocol.Design.CollectionItem("item.revised", systolic)]),
            ],
        };
        await _scenario.OkAsync(
            new ReviseProtocolDraft(
                tenant,
                draftId,
                Cadence.Kernel.Protocol.Design.ProtocolDesignDocument.Write(draftDesignV2),
                null,
                FolioEcrfScenario.Key(),
                "Revised mutable draft"),
            ct);

        using (var reads = Cadence.Kernel.Protocol.Design.ProtocolDesignDocument.MeasureReads())
        {
            var refreshed = await hostProtocolReader.GetDesignAsync(tenant, draftId, ct);
            reads.Count.Should().Be(1, "revised mutable Draft version invalidates digest cache and re-parses");
            refreshed!.CollectionSpecs.Select(s => s.Id).Should().Contain("cs.revised_draft");
        }
    }
}
