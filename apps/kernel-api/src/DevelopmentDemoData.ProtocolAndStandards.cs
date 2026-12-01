using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Execution;
using Cadence.Kernel.Knowledge;
using Cadence.Kernel.Protocol;
using Cadence.Kernel.Protocol.Design;
using Cadence.Kernel.References;
using Cadence.Kernel.Time;
using Cadence.Kernel.Trust;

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

        foreach (string gatedCapability in CaptureGatedCapabilities)
        {
            await seeder.SendAsync(
                new DefineQualificationRequirement(
                    tenant,
                    ids.QualificationRequirement($"protocol:v1:{gatedCapability}"),
                    gatedCapability,
                    CaptureQualificationCode,
                    versionId,
                    AuthorityScope.Study(study),
                    Epoch,
                    null,
                    Key($"qual-req:v1:{gatedCapability}"),
                    Reason),
                cancellationToken).ConfigureAwait(false);
        }

        const string trainingPayload = "cadence-demo-protocol-v1-training-record";
        var trainingBytes = Encoding.UTF8.GetBytes(trainingPayload);
        var trainingVersionId = ids.ArtifactVersion("training:protocol:v1:v1");
        var trainingContent = new ArtifactContent(
            ContentHash.OfBytes(trainingBytes),
            trainingBytes.Length,
            "application/pdf",
            "blob://demo/training-protocol-v1.pdf");
        await seeder.SendAsync(
            new RegisterArtifact(
                tenant,
                ids.Artifact("training:protocol:v1"),
                trainingVersionId,
                ArtifactKind.TrainingRecord,
                study,
                "CADENCE-101 Protocol v1 GCP and eCRF Capture Training Record",
                trainingContent,
                Key("artifact:training:protocol:v1"),
                Reason),
            cancellationToken).ConfigureAwait(false);

        await seeder.SendAsync(
            new RecordQualification(
                tenant,
                ids.Qualification("seeder:protocol:v1"),
                DevelopmentTenantBootstrap.Operator,
                QualificationKind.ProtocolTraining,
                CaptureQualificationCode,
                versionId,
                trainingVersionId,
                Epoch,
                null,
                Key("qualification:seeder:protocol:v1"),
                Reason),
            cancellationToken).ConfigureAwait(false);

        foreach (var qualifiedUser in Seed.Users.Where(u =>
                     string.Equals(u.Role, "DEMO_INVESTIGATOR", StringComparison.Ordinal)
                     || string.Equals(u.Role, "DEMO_CRC", StringComparison.Ordinal)))
        {
            await seeder.SendAsync(
                new RecordQualification(
                    tenant,
                    ids.Qualification($"{qualifiedUser.Username}:protocol:v1"),
                    Actor.Person(qualifiedUser.Subject),
                    QualificationKind.ProtocolTraining,
                    CaptureQualificationCode,
                    versionId,
                    trainingVersionId,
                    Epoch,
                    null,
                    Key($"qualification:{qualifiedUser.Username}:protocol:v1"),
                    Reason),
                cancellationToken).ConfigureAwait(false);
        }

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
                        new CollectionItem("item.vs_notes", systolic, ValueKind: ObservationValueKind.Text, SdvRequired: false),
                    ],
                    new DataPurpose { EndpointIds = ["ep.sbp_change"], EstimandIds = ["est.primary"] }),
                new CollectionSpec(
                    "cs.physical_exam",
                    "Physical Examination",
                    [
                        new CollectionItem("item.pe_summary", examFinding, Required: true, ValueKind: ObservationValueKind.Text),
                        new CollectionItem("item.pe_clinically_significant", examFinding, Required: true, ValueKind: ObservationValueKind.Boolean, MedicalReviewRequired: true),
                    ],
                    new DataPurpose { OperationalNeed = "Baseline and follow-up clinical assessment" }),
                new CollectionSpec(
                    "cs.adverse_event",
                    "Adverse Event Log",
                    [
                        new CollectionItem("item.ae_term", adverseEventTerm, Required: true, ValueKind: ObservationValueKind.Text, MedicalReviewRequired: true),
                        new CollectionItem("item.ae_severity", adverseEventSeverity, Required: true, ValueKind: ObservationValueKind.Text, MedicalReviewRequired: true),
                    ],
                    new DataPurpose { SafetyRuleIds = ["rule.safety_monitoring"] }),
                new CollectionSpec(
                    "cs.concomitant_meds",
                    "Concomitant Medications",
                    [
                        new CollectionItem("item.cm_name", medicationName, Required: true, ValueKind: ObservationValueKind.Text),
                        new CollectionItem("item.cm_indication", medicationIndication, ValueKind: ObservationValueKind.Text, SdvRequired: false),
                    ],
                    new DataPurpose { SafetyRuleIds = ["rule.safety_monitoring"] }),
            ],
        };

    private static string Key(string record) => $"development-demo:{record}";
}
