using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Application.WorkQueues;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Execution;
using Cadence.Kernel.Knowledge;
using Cadence.Kernel.Protocol;
using Cadence.Kernel.Protocol.Design;
using Cadence.Kernel.References;
using Cadence.Kernel.Simulation;
using Cadence.Kernel.Standards;
using Cadence.Kernel.Time;
using Cadence.Kernel.Trust;
using Cadence.Kernel.Validation;
using Cadence.Rules.Expressions;
using Cadence.Rules.Packs;

using Microsoft.Extensions.DependencyInjection;

namespace Cadence.Kernel.Host;

internal static partial class DevelopmentDemoData
{
    private static async Task SeedEffectiveProtocolAsync(
        TenantId tenant,
        StudyId study,
        IEnumerable<StudySiteId> studySites,
        DemoIds ids,
        Sender seeder,
        IServiceScopeFactory scopes,
        CancellationToken cancellationToken)
    {
        var systolic = await DefineConceptAsync(tenant, ids, seeder, "sbp", "Systolic blood pressure", cancellationToken).ConfigureAwait(false);
        var diastolic = await DefineConceptAsync(tenant, ids, seeder, "dbp", "Diastolic blood pressure", cancellationToken).ConfigureAwait(false);
        var heartRate = await DefineConceptAsync(tenant, ids, seeder, "hr", "Resting heart rate", cancellationToken).ConfigureAwait(false);
        var examFinding = await DefineConceptAsync(tenant, ids, seeder, "pe-finding", "Physical examination summary", cancellationToken).ConfigureAwait(false);
        var adverseEventTerm = await DefineConceptAsync(tenant, ids, seeder, "ae-term", "Adverse event reported term", cancellationToken).ConfigureAwait(false);
        var adverseEventSeverity = await DefineConceptAsync(tenant, ids, seeder, "ae-severity", "Adverse event severity grade", cancellationToken).ConfigureAwait(false);
        var medicationName = await DefineConceptAsync(tenant, ids, seeder, "cm-name", "Concomitant medication name", cancellationToken).ConfigureAwait(false);
        var medicationIndication = await DefineConceptAsync(tenant, ids, seeder, "cm-indication", "Concomitant medication indication", cancellationToken).ConfigureAwait(false);

        var design = BuildDemoProtocolDesign(
            systolic,
            diastolic,
            heartRate,
            examFinding,
            adverseEventTerm,
            adverseEventSeverity,
            medicationName,
            medicationIndication);

        var versionId = ids.ProtocolVersion("v1");
        await seeder.SendAsync(
            new CreateProtocolDraft(tenant, study, versionId, ProtocolDesignDocument.Write(design), Key("protocol:v1:draft"), Reason),
            cancellationToken).ConfigureAwait(false);
        var inReview = await seeder.SendAsync(
            new SubmitProtocolVersionForReview(tenant, versionId, Key("protocol:v1:submit"), Reason),
            cancellationToken).ConfigureAwait(false);

        if (!await IsProtocolApprovedAsync(tenant, versionId, scopes, cancellationToken).ConfigureAwait(false))
        {
            var signer = DesignerLeadActor();
            DateTimeOffset authenticatedAt;
            await using (var clockScope = scopes.CreateAsyncScope())
            {
                authenticatedAt = clockScope.ServiceProvider.GetRequiredService<IClock>().UtcNow.AddMinutes(-1);
            }

            var target = new AttestationTarget(AttestationTarget.ProtocolVersionKind, versionId.Value, inReview.ContentHash!);
            var signature = await seeder.SendAsAsync(
                signer,
                new Attest(tenant, ids.Attestation("protocol:v1"), AttestationMeaning.Approved, target, authenticatedAt, "pwd+otp", Key("protocol:v1:attest"), Reason),
                cancellationToken).ConfigureAwait(false);
            await seeder.SendAsAsync(
                signer,
                new ApproveProtocolVersion(tenant, versionId, signature, Key("protocol:v1:approve"), Reason),
                cancellationToken).ConfigureAwait(false);
        }

        const string ethicsPayload = "cadence-demo-ethics-approval-v1";
        var ethicsBytes = Encoding.UTF8.GetBytes(ethicsPayload);
        var ethicsVersionId = ids.ArtifactVersion("ethics:v1");
        var ethicsContent = new ArtifactContent(
            ContentHash.OfBytes(ethicsBytes),
            ethicsBytes.Length,
            "application/pdf",
            "blob://demo/ethics-approval-v1.pdf");
        await seeder.SendAsync(
            new RegisterArtifact(
                tenant,
                ids.Artifact("ethics"),
                ethicsVersionId,
                ArtifactKind.EthicsApproval,
                study,
                "Institutional Review Board approval letter",
                ethicsContent,
                Key("artifact:ethics:v1"),
                Reason),
            cancellationToken).ConfigureAwait(false);

        var effectivityId = ids.Effectivity("protocol:v1:study");
        await seeder.SendAsync(
            new DeclareEffectivity(tenant, effectivityId, versionId, EffectivityScope.Study(), Epoch, Key("effectivity:v1:declare"), Reason),
            cancellationToken).ConfigureAwait(false);
        await seeder.SendAsync(
            new ChangeEffectivityStatus(tenant, effectivityId, EffectivityStatus.Effective, Epoch.AddDays(1), [ethicsVersionId], Key("effectivity:v1:effective"), Reason),
            cancellationToken).ConfigureAwait(false);

        foreach (var studySite in studySites)
        {
            await seeder.SendAsync(
                new ActivateStudySite(tenant, studySite, Key($"study-site-activate:{studySite.Value:D}"), Reason),
                cancellationToken).ConfigureAwait(false);
        }
    }

    private static Task<ConceptRef> DefineConceptAsync(
        TenantId tenant, DemoIds ids, Sender seeder, string slug, string label, CancellationToken cancellationToken) =>
        seeder.SendAsync(
            new DefineConcept(
                tenant,
                ids.Concept(slug),
                ConceptOrigin.Sponsor,
                null,
                ConceptKind.BiomedicalConcept,
                label,
                $"{label} recorded in the demo cardiovascular study.",
                Key($"concept:{slug}"),
                Reason),
            cancellationToken);

    private static async Task SeedPinnedEditCheckRulePackAsync(
        TenantId tenant,
        StudyId study,
        DemoIds ids,
        Sender seeder,
        IServiceScopeFactory scopes,
        CancellationToken cancellationToken)
    {
        var rulePackId = ids.LibraryItem("cadence-101-edit-checks:v1");
        var rulePackJson = RulePackJson.ToJson(BuildDemoRulePack());
        var drafted = await seeder.SendAsync(
            new DraftLibraryItem(
                tenant,
                rulePackId,
                LibraryItemKind.RulePack,
                "cadence-101-edit-checks",
                "CADENCE-101 Cardiovascular Edit Checks",
                rulePackJson,
                [],
                Key("library-item:cadence-101-edit-checks:v1:draft"),
                Reason),
            cancellationToken).ConfigureAwait(false);

        if (!await IsLibraryItemApprovedAsync(tenant, rulePackId, scopes, cancellationToken).ConfigureAwait(false))
        {
            var signer = DesignerLeadActor();
            DateTimeOffset authenticatedAt;
            await using (var clockScope = scopes.CreateAsyncScope())
            {
                authenticatedAt = clockScope.ServiceProvider.GetRequiredService<IClock>().UtcNow.AddMinutes(-1);
            }

            var target = new AttestationTarget(NodeKinds.LibraryItem, rulePackId.Value, drafted.ContentHash);
            var signature = await seeder.SendAsAsync(
                signer,
                new Attest(tenant, ids.Attestation("library-item:cadence-101-edit-checks:v1"), AttestationMeaning.Approved, target, authenticatedAt, "pwd+otp", Key("library-item:cadence-101-edit-checks:v1:attest"), Reason),
                cancellationToken).ConfigureAwait(false);
            await seeder.SendAsAsync(
                signer,
                new ApproveLibraryItem(tenant, rulePackId, signature, Key("library-item:cadence-101-edit-checks:v1:approve"), Reason),
                cancellationToken).ConfigureAwait(false);
        }

        var standardId = await EnsureBaselineStandardApprovedAsync(tenant, ids, seeder, scopes, cancellationToken).ConfigureAwait(false);

        await seeder.SendAsync(
            new DeclareStudyStandards(
                tenant,
                study,
                ids.StudyStandardsProfile(StudyCode),
                [standardId],
                [],
                [rulePackId],
                Key($"study-standards:{StudyCode}:v1"),
                Reason),
            cancellationToken).ConfigureAwait(false);
    }

    private static async Task<StandardVersionId> EnsureBaselineStandardApprovedAsync(
        TenantId tenant,
        DemoIds ids,
        Sender seeder,
        IServiceScopeFactory scopes,
        CancellationToken cancellationToken)
    {
        const string code = "CDASHIG";
        const string version = "2.3";
        var standardId = ids.StandardVersion($"{code}:{version}");

        StandardVersionSummary? summary;
        await using (var scope = scopes.CreateAsyncScope())
        {
            summary = await scope.ServiceProvider.GetRequiredService<IStandardsRegistry>()
                .FindStandardVersionAsync(tenant, code, version, cancellationToken)
                .ConfigureAwait(false);
        }

        if (summary is null)
        {
            var package = new StandardPackage(
                code,
                version,
                "CDISC Clinical Data Acquisition Standards Harmonization Implementation Guide v2.3",
                "CDISC",
                "/mdr/cdashig/2-3",
                new DateOnly(2023, 9, 29),
                [
                    new DatasetDefinitionData(
                        "VS",
                        "Vital Signs",
                        "Findings",
                        "One record per vital sign measurement per visit per subject",
                        1,
                        [
                            new VariableDefinitionData(
                                "VSORRES",
                                "Result or Finding in Original Units",
                                1,
                                StandardDataType.Num,
                                "Result Qualifier",
                                VariableCore.Expected,
                                [],
                                [],
                                null,
                                "Recorded vital sign value in collected units."),
                        ]),
                ],
                [],
                []);

            standardId = await seeder.SendAsync(
                new RegisterStandardVersion(tenant, standardId, package, null, Key($"standard:{code}:{version}:register"), Reason),
                cancellationToken).ConfigureAwait(false);

            await using var scope = scopes.CreateAsyncScope();
            summary = await scope.ServiceProvider.GetRequiredService<IStandardsRegistry>()
                .FindStandardVersionAsync(tenant, standardId, cancellationToken)
                .ConfigureAwait(false);
        }

        if (summary is not null && summary.Status != GovernanceStatus.Approved)
        {
            var signer = DesignerLeadActor();
            DateTimeOffset authenticatedAt;
            await using (var clockScope = scopes.CreateAsyncScope())
            {
                authenticatedAt = clockScope.ServiceProvider.GetRequiredService<IClock>().UtcNow.AddMinutes(-1);
            }

            var target = new AttestationTarget(NodeKinds.StandardVersion, summary.Id.Value, summary.ContentHash);
            var signature = await seeder.SendAsAsync(
                signer,
                new Attest(tenant, ids.Attestation($"standard:{code}:{version}"), AttestationMeaning.Approved, target, authenticatedAt, "pwd+otp", Key($"standard:{code}:{version}:attest"), Reason),
                cancellationToken).ConfigureAwait(false);
            await seeder.SendAsAsync(
                signer,
                new ApproveStandardVersion(tenant, summary.Id, signature, Key($"standard:{code}:{version}:approve"), Reason),
                cancellationToken).ConfigureAwait(false);
        }

        return summary?.Id ?? standardId;
    }

    private static async Task<bool> IsLibraryItemApprovedAsync(
        TenantId tenant, LibraryItemId itemId, IServiceScopeFactory scopes, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var item = await scope.ServiceProvider.GetRequiredService<IStandardsRegistry>()
            .FindLibraryItemAsync(tenant, itemId, cancellationToken)
            .ConfigureAwait(false);
        return item?.Status == GovernanceStatus.Approved;
    }

    private static RulePack BuildDemoRulePack()
    {
        var citation = new SourceCitation("CADENCE-101 Data Validation Plan", "Section 4.1", null);
        var vitalsScope = new RuleApplicability(ValidationStage.Collection, null, null, null, "cs.vitals");
        var peScope = new RuleApplicability(ValidationStage.Collection, null, null, null, "cs.physical_exam");
        var sbp = new VariableExpression("item.sbp");
        var dbp = new VariableExpression("item.dbp");
        var hr = new VariableExpression("item.hr");
        var peSig = new VariableExpression("item.pe_clinically_significant");
        var aeTerm = new VariableExpression("cs.adverse_event.item.ae_term");

        return new RulePack(
            RuleAuthority.Study,
            "CADENCE-101 Cardiovascular Edit Checks",
            [
                new Rule(
                    "VS-SBP-RANGE",
                    1,
                    RuleAuthority.Study,
                    citation,
                    vitalsScope,
                    ValidationSeverity.Error,
                    new LogicalExpression(
                        LogicalOperator.And,
                        [
                            new FunctionExpression(RuleFunction.IsNotEmpty, [sbp]),
                            new LogicalExpression(
                                LogicalOperator.Or,
                                [
                                    new ComparisonExpression(ComparisonOperator.Less, sbp, new LiteralExpression(RuleValue.FromNumber(70m))),
                                    new ComparisonExpression(ComparisonOperator.Greater, sbp, new LiteralExpression(RuleValue.FromNumber(240m))),
                                ]),
                        ]),
                    "Systolic blood pressure is outside [70, 240] mm[Hg].",
                    "Verify seated cuff measurement against source vital signs sheet or explain out-of-range value.",
                    EffectivePeriod.Always),
                new Rule(
                    "VS-DBP-LT-SBP",
                    1,
                    RuleAuthority.Study,
                    citation,
                    vitalsScope,
                    ValidationSeverity.Error,
                    new LogicalExpression(
                        LogicalOperator.And,
                        [
                            new FunctionExpression(RuleFunction.IsNotEmpty, [dbp]),
                            new FunctionExpression(RuleFunction.IsNotEmpty, [sbp]),
                            new ComparisonExpression(ComparisonOperator.GreaterOrEqual, dbp, sbp),
                        ]),
                    "Diastolic blood pressure must be strictly less than systolic blood pressure.",
                    "Confirm systolic and diastolic blood pressure values were not transposed.",
                    EffectivePeriod.Always),
                new Rule(
                    "VS-HR-RANGE",
                    1,
                    RuleAuthority.Study,
                    citation,
                    vitalsScope,
                    ValidationSeverity.Warning,
                    new LogicalExpression(
                        LogicalOperator.And,
                        [
                            new FunctionExpression(RuleFunction.IsNotEmpty, [hr]),
                            new LogicalExpression(
                                LogicalOperator.Or,
                                [
                                    new ComparisonExpression(ComparisonOperator.Less, hr, new LiteralExpression(RuleValue.FromNumber(40m))),
                                    new ComparisonExpression(ComparisonOperator.Greater, hr, new LiteralExpression(RuleValue.FromNumber(150m))),
                                ]),
                        ]),
                    "Resting heart rate is outside expected physiological window [40, 150] /min.",
                    "Confirm resting pulse duration and document bradycardia or tachycardia if clinically accurate.",
                    EffectivePeriod.Always),
                new Rule(
                    "PE-CLIN-SIG-AE",
                    1,
                    RuleAuthority.Study,
                    citation,
                    peScope,
                    ValidationSeverity.Warning,
                    new LogicalExpression(
                        LogicalOperator.And,
                        [
                            new FunctionExpression(RuleFunction.IsNotEmpty, [peSig]),
                            new ComparisonExpression(ComparisonOperator.Equal, peSig, new LiteralExpression(RuleValue.True)),
                            new FunctionExpression(RuleFunction.IsEmpty, [aeTerm]),
                        ]),
                    "Clinically significant physical examination finding recorded without an Adverse Event log entry.",
                    "Open an Adverse Event Log form for the enrollment or confirm the finding represents baseline medical history.",
                    EffectivePeriod.Always),
            ]);
    }

    private static async Task<bool> IsProtocolApprovedAsync(
        TenantId tenant, ProtocolVersionId versionId, IServiceScopeFactory scopes, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var version = await scope.ServiceProvider.GetRequiredService<IProtocolVersionReader>()
            .GetAsync(tenant, versionId, cancellationToken)
            .ConfigureAwait(false);
        return version?.Status == ProtocolVersionStatus.Approved;
    }

    private static ProtocolDesign BuildDemoProtocolDesign(
        ConceptRef systolic,
        ConceptRef diastolic,
        ConceptRef heartRate,
        ConceptRef examFinding,
        ConceptRef adverseEventTerm,
        ConceptRef adverseEventSeverity,
        ConceptRef medicationName,
        ConceptRef medicationIndication) =>
        new()
        {
            Title = "Cardiovascular outcomes clinical protocol",
            Objectives =
            [
                new Objective("obj.primary", ObjectiveLevel.Primary, "Evaluate blood pressure control over 4 weeks of treatment."),
            ],
            Endpoints =
            [
                new Cadence.Kernel.Protocol.Design.Endpoint("ep.sbp_change", "obj.primary", ObjectiveLevel.Primary, "Change from baseline in systolic blood pressure at Week 4.", systolic),
            ],
            Estimands =
            [
                new Estimand(
                    "est.primary",
                    "ep.sbp_change",
                    "pop.itt",
                    ["arm.active", "arm.placebo"],
                    "Change in seated systolic blood pressure from Day 1 to Week 4",
                    [new IntercurrentEvent("Treatment discontinuation", IntercurrentEventStrategy.TreatmentPolicy)],
                    "Difference in mean change between arms"),
            ],
            Populations =
            [
                new Population("pop.itt", "Intent-to-treat", ["crit.htn"]),
            ],
            EligibilityCriteria =
            [
                new EligibilityCriterion("crit.htn", CriterionCategory.Inclusion, "Seated systolic blood pressure >= 140 mm[Hg] at screening.", [systolic]),
            ],
            Interventions =
            [
                new Intervention("int.investigational", "Investigational antihypertensive", Dose: new Dose(10m, "mg"), Route: "Oral", Regimen: "Once daily"),
                new Intervention("int.placebo", "Matching placebo", Route: "Oral", Regimen: "Once daily"),
            ],
            Arms =
            [
                new Arm("arm.active", "Active treatment", ArmType.Experimental, ["int.investigational"]),
                new Arm("arm.placebo", "Placebo", ArmType.PlaceboComparator, ["int.placebo"]),
            ],
            SafetyRules =
            [
                new ProtocolRule("rule.safety_monitoring", "Monitor treatment-emergent adverse events and concomitant medications.", [adverseEventTerm, medicationName]),
            ],
            Epochs =
            [
                new Epoch("ep.screening", "Screening", 1),
                new Epoch("ep.treatment", "Treatment", 2),
                new Epoch("ep.followup", "Follow-up", 3),
            ],
            PlannedActivities =
            [
                new PlannedActivity("act.screening", "Screening Visit", "ep.screening", [ActivityLocation.Site], ["cs.vitals", "cs.physical_exam"], new ActivityTiming(-7, 7, 0)),
                new PlannedActivity("act.day1", "Day 1 Baseline", "ep.treatment", [ActivityLocation.Site], ["cs.vitals", "cs.physical_exam"], new ActivityTiming(1, 0, 1)),
                new PlannedActivity("act.week2", "Week 2 Visit", "ep.treatment", [ActivityLocation.Site], ["cs.vitals"], new ActivityTiming(14, 2, 2)),
                new PlannedActivity("act.week4", "Week 4 Primary Endpoint", "ep.treatment", [ActivityLocation.Site], ["cs.vitals", "cs.physical_exam"], new ActivityTiming(28, 3, 3)),
                new PlannedActivity("act.eos", "End of Study", "ep.followup", [ActivityLocation.Site], ["cs.vitals", "cs.physical_exam"], new ActivityTiming(42, 3, 5)),
            ],
            CollectionSpecs =
            [
                new CollectionSpec(
                    "cs.vitals",
                    "Vital Signs",
                    [
                        new CollectionItem("item.sbp", systolic, "mm[Hg]", Required: true),
                        new CollectionItem("item.dbp", diastolic, "mm[Hg]", Required: true),
                        new CollectionItem("item.hr", heartRate, "/min", Required: true),
                        new CollectionItem("item.vs_notes", systolic, ValueKind: ObservationValueKind.Text),
                    ],
                    new DataPurpose { EndpointIds = ["ep.sbp_change"], EstimandIds = ["est.primary"] }),
                new CollectionSpec(
                    "cs.physical_exam",
                    "Physical Examination",
                    [
                        new CollectionItem("item.pe_summary", examFinding, Required: true, ValueKind: ObservationValueKind.Text),
                        new CollectionItem("item.pe_clinically_significant", examFinding, Required: true, ValueKind: ObservationValueKind.Boolean),
                    ],
                    new DataPurpose { OperationalNeed = "Baseline and follow-up clinical assessment" }),
                new CollectionSpec(
                    "cs.adverse_event",
                    "Adverse Event Log",
                    [
                        new CollectionItem("item.ae_term", adverseEventTerm, Required: true, ValueKind: ObservationValueKind.Text),
                        new CollectionItem("item.ae_severity", adverseEventSeverity, Required: true, ValueKind: ObservationValueKind.Text),
                    ],
                    new DataPurpose { SafetyRuleIds = ["rule.safety_monitoring"] }),
                new CollectionSpec(
                    "cs.concomitant_meds",
                    "Concomitant Medications",
                    [
                        new CollectionItem("item.cm_name", medicationName, Required: true, ValueKind: ObservationValueKind.Text),
                        new CollectionItem("item.cm_indication", medicationIndication, ValueKind: ObservationValueKind.Text),
                    ],
                    new DataPurpose { SafetyRuleIds = ["rule.safety_monitoring"] }),
            ],
        };

    private static string Key(string record) => $"development-demo:{record}";
}
