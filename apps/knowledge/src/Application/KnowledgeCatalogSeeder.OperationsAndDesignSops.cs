using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Data.Common;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Apps.Knowledge.Domain;
using Cadence.Apps.Knowledge.Infrastructure.Persistence;
using Cadence.Database;
using Cadence.Database.Audit;
using Cadence.Database.Tenancy;
using Cadence.Kernel.Time;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace Cadence.Apps.Knowledge.Application;

public static partial class KnowledgeCatalogSeeder
{
    private static IEnumerable<SopSeed> BuildOperationsAndDesignSopSeeds(DateTimeOffset baseTime) =>
    [
            // 8. /overview (Clinical Operations Command Center)
            CreateSop(
                articleId: "art-overview-sop",
                versionId: "ver-ops-100-v2",
                slug: "sop-ops-100-clinical-command-center",
                title: "SOP-OPS-100: Clinical Operations Command Center & Action Queue Triage",
                categoryId: "cat-clinical-ops",
                versionLabel: "1.1",
                versionIndex: 1,
                tags: ["overview", "command-center", "triage", "portfolio"],
                primaryAnchor: "#clinical-command-center-triage",
                headingAnchors: new Dictionary<string, string>
                {
                    ["Operational Steps"] = "overview-operational-steps",
                },
                markdown: """
                    ## Purpose & Scope
                    Governs daily review of clinical portfolio KPIs, pending operational tasks, safety escalations, and query backlogs across `/overview`.

                    ## Operational Steps
                    1. Review high-priority safety, SDV, and query alerts at workspace login.
                    2. Navigate directly to study, site, or support queues requiring immediate GxP follow-up.

                    ### Pharmacovigilance Signal Overview
                    Safety officers prioritize expedited serious adverse event alerts and medical review escalations upon sign-in.

                    ### Investigator Oversight Summary
                    Principal Investigators review pending visit signatures, safety notifications, and site delegation alerts.
                    """,
                createdAt: baseTime.AddMinutes(-9),
                mappings: BuildRouteMappings(
                    prefix: "m-ovw",
                    exactRoute: "/overview",
                    wildcardRoute: "/overview/*",
                    articleId: "art-overview-sop",
                    defaultAnchor: "#clinical-command-center-triage",
                    personaAnchors: new Dictionary<string, string>
                    {
                        ["safety_officer"] = "#pharmacovigilance-signal-overview",
                        ["site_investigator"] = "#investigator-oversight-summary",
                    },
                    priority: 25,
                    createdAt: baseTime.AddMinutes(-9))),

            // 9. /plans (Study Execution Plans & Operational Milestones)
            CreateSop(
                articleId: "art-plans-sop",
                versionId: "ver-pln-105-v2",
                slug: "sop-pln-105-study-execution-plans",
                title: "SOP-PLN-105: Study Execution Plans, Milestones & Operational Readiness",
                categoryId: "cat-site-monitoring",
                versionLabel: "1.1",
                versionIndex: 1,
                tags: ["plans", "milestones", "ctms", "readiness"],
                primaryAnchor: "#study-execution-plan-milestones",
                headingAnchors: new Dictionary<string, string>
                {
                    ["Key Controls"] = "plans-key-controls",
                },
                markdown: """
                    ## Study Execution Plan Governance
                    Defines milestone tracking, enrollment forecasting, and cross-functional study execution plans on `/plans`.

                    ## Key Controls
                    1. Reconcile country and site activation dates with approved protocol amendments.
                    2. Escalate milestone slippage with documented root-cause context.
                    """,
                createdAt: baseTime.AddMinutes(-8),
                mappings: BuildRouteMappings(
                    prefix: "m-pln",
                    exactRoute: "/plans",
                    wildcardRoute: "/plans/*",
                    articleId: "art-plans-sop",
                    defaultAnchor: "#study-execution-plan-milestones",
                    personaAnchors: new Dictionary<string, string>(),
                    priority: 25,
                    createdAt: baseTime.AddMinutes(-8))),

            // 10. /onboarding/trial (Clinical Trial Onboarding & Protocol Intake)
            CreateSop(
                articleId: "art-onboarding-trial-sop",
                versionId: "ver-onb-110-v2",
                slug: "sop-onb-110-clinical-trial-onboarding",
                title: "SOP-ONB-110: Clinical Trial Onboarding, Protocol Intake & Site Provisioning",
                categoryId: "cat-site-startup",
                versionLabel: "1.2",
                versionIndex: 1,
                tags: ["onboarding", "trial-setup", "provisioning", "protocol"],
                primaryAnchor: "#clinical-trial-onboarding",
                headingAnchors: new Dictionary<string, string>
                {
                    ["Mandatory Checks"] = "onboarding-mandatory-checks",
                },
                markdown: """
                    ## Clinical Trial Onboarding Procedure
                    Establishes controlled onboarding steps for new study protocols, organization tenancy bindings, and initial site rosters on `/onboarding/trial`.

                    ## Mandatory Checks
                    1. Validate sponsor protocol identifier, therapeutic area, and regulatory phase before workspace creation.
                    2. Verify initial study team RBAC assignments and training curriculum bindings prior to activation.
                    """,
                createdAt: baseTime.AddMinutes(-7),
                mappings: BuildOnboardingMappings(
                    articleId: "art-onboarding-trial-sop",
                    createdAt: baseTime.AddMinutes(-7))),

            // 11. /etmf (Electronic Trial Master File Artifact Filing & QC)
            CreateSop(
                articleId: "art-etmf-sop",
                versionId: "ver-tmf-301-v2",
                slug: "sop-tmf-301-etmf-artifact-filing",
                title: "SOP-TMF-301: Electronic Trial Master File (eTMF) Artifact Filing & QC",
                categoryId: "cat-regulatory-compliance",
                versionLabel: "1.4",
                versionIndex: 1,
                tags: ["etmf", "dia-reference-model", "essential-documents", "qc"],
                primaryAnchor: "#etmf-artifact-filing-and-qc",
                headingAnchors: new Dictionary<string, string>
                {
                    ["Operational Controls"] = "etmf-operational-controls",
                },
                markdown: """
                    ## eTMF Contemporaneous Filing & Inspection Readiness
                    Governs DIA Reference Model classification, artifact completeness review, and regulatory inspection readiness across `/etmf`.

                    ## Operational Controls
                    1. File essential regulatory and ethics artifacts under the matching zone, section, and study/site scope.
                    2. Verify document legibility, metadata completeness, and immutable hash integrity during QC review.

                    ### eTMF Inspection Readiness Verification
                    Auditors inspect DIA Reference Model completeness, certified copy attestations, and immutable filing timestamps.

                    ### Investigator Site File Attestation
                    Principal Investigators verify site-level regulatory binder synchronization and essential document currency.
                    """,
                createdAt: baseTime.AddMinutes(-6),
                mappings: BuildRouteMappings(
                    prefix: "m-tmf",
                    exactRoute: "/etmf",
                    wildcardRoute: "/etmf/*",
                    articleId: "art-etmf-sop",
                    defaultAnchor: "#etmf-artifact-filing-and-qc",
                    personaAnchors: new Dictionary<string, string>
                    {
                        ["auditor"] = "#etmf-inspection-readiness-verification",
                        ["site_investigator"] = "#investigator-site-file-attestation",
                    },
                    priority: 25,
                    createdAt: baseTime.AddMinutes(-6))),

            // 12. /training (GxP Training Curriculum & Delegation Readiness)
            CreateSop(
                articleId: "art-training-sop",
                versionId: "ver-trn-202-v2",
                slug: "sop-trn-202-gxp-training-attestation",
                title: "SOP-TRN-202: GxP Training Curriculum Completion & Delegation Sign-Off",
                categoryId: "cat-regulatory-compliance",
                versionLabel: "1.3",
                versionIndex: 1,
                tags: ["training", "delegation", "ich-e6", "qualification"],
                primaryAnchor: "#gxp-training-and-delegation",
                headingAnchors: new Dictionary<string, string>
                {
                    ["Qualification Rules"] = "training-qualification-rules",
                    ["PI Delegation Log Sign-Off"] = "pi-delegation-log-signoff",
                },
                markdown: """
                    ## GxP Role Qualification & Training Attestation
                    Defines mandatory SOP read-and-understand training completion and Principal Investigator Delegation of Authority prerequisites on `/training`.

                    ## Qualification Rules
                    1. Complete assigned protocol and GxP SOP modules prior to performing delegated clinical duties.
                    2. Maintain current training records across protocol amendments to preserve active write access.

                    ### PI Delegation Log Sign-Off
                    Principal Investigators verify completed staff training attestations before countersigning Delegation of Authority entries.

                    ### Site Staff Training Attestation
                    Site coordinators complete read-and-understand attestations for protocol amendments prior to executing clinical visits.
                    """,
                createdAt: baseTime.AddMinutes(-5),
                mappings: BuildRouteMappings(
                    prefix: "m-trn",
                    exactRoute: "/training",
                    wildcardRoute: "/training/*",
                    articleId: "art-training-sop",
                    defaultAnchor: "#gxp-training-and-delegation",
                    personaAnchors: new Dictionary<string, string>
                    {
                        ["site_investigator"] = "#pi-delegation-log-signoff",
                        ["site_crc"] = "#site-staff-training-attestation",
                    },
                    priority: 25,
                    createdAt: baseTime.AddMinutes(-5))),

            // 13. /observations/:observationRef (Clinical Observation Provenance & Query Review + ?observation=* zoom)
            CreateSop(
                articleId: "art-observations-sop",
                versionId: "ver-obs-210-v2",
                slug: "sop-obs-210-clinical-observation-inspection",
                title: "SOP-OBS-210: Clinical Observation Inspection, Query History & Provenance Review",
                categoryId: "cat-data-management",
                versionLabel: "1.1",
                versionIndex: 1,
                tags: ["observations", "provenance", "sdv", "queries", "safety"],
                primaryAnchor: "#clinical-observation-provenance-review",
                headingAnchors: new Dictionary<string, string>
                {
                    ["Key Controls"] = "observation-key-controls",
                    ["Investigator Clinical Significance Sign-Off"] = "investigator-clinical-significance-signoff",
                },
                markdown: """
                    ## Clinical Observation Provenance & Discrepancy Review
                    Standardizes item-level observation inspection, audit provenance verification, medical safety review, and query resolution on `/observations/:observationRef`.

                    ## Key Controls
                    1. Inspect source provenance, prior amendments, and open queries before updating or verifying an observation.
                    2. Escalate clinically significant safety abnormalities or MedDRA coding questions with pseudonymous subject codes only.

                    ### Safety Observation Medical Review
                    Safety officers evaluate abnormal laboratory values and adverse event observations for expedited reporting criteria.

                    ### Investigator Clinical Significance Sign-Off
                    Investigators record clinical significance determinations and contemporaneous medical rationale on flagged observations.

                    ### Source Observation Amendment
                    Site coordinators submit source-verified corrections with mandatory 21 CFR Part 11 reasons for change.

                    ### Observation SDV Verification
                    Monitors compare recorded kernel observations against clinic source charts and record SDV status.

                    ### Observation Discrepancy Query Resolution
                    Data managers review edit-check lineage and verify query responses before closing item-level discrepancies.

                    ### Observation Provenance Audit Trail
                    Auditors inspect the append-only revision chain, actor identity, and UTC timestamps for every observation mutation.
                    """,
                createdAt: baseTime.AddMinutes(-4),
                mappings:
                [
                    .. BuildParameterizedObservationMappings(
                        articleId: "art-observations-sop",
                        createdAt: baseTime.AddMinutes(-4)),
                    NewMapping(
                        "m-stc-q-observation",
                        "/studies/:studyCode?observation=*",
                        null,
                        "art-observations-sop",
                        "#clinical-observation-provenance-review",
                        70,
                        createdAt: baseTime.AddMinutes(-4)),
                ]),

            // 14. /tickets (GxP Support Ticket Triage & Part 11 Closure)
            CreateSop(
                articleId: "art-tickets-sop",
                versionId: "ver-tck-501-v2",
                slug: "sop-tck-501-gxp-support-ticket-lifecycle",
                title: "SOP-TCK-501: GxP Support Ticket Triage, Root-Cause CAPA & Part 11 Closure",
                categoryId: "cat-regulatory-compliance",
                versionLabel: "1.1",
                versionIndex: 1,
                tags: ["tickets", "support", "capa", "sla", "part11"],
                primaryAnchor: "#gxp-support-ticket-lifecycle",
                headingAnchors: new Dictionary<string, string>
                {
                    ["Mandatory Rules"] = "tickets-mandatory-rules",
                },
                markdown: """
                    ## GxP Support Ticket Triage & Closure Governance
                    Defines severity classification, SLA pause/resume tracking, participant de-identification rules, root-cause documentation, and 21 CFR Part 11 electronic signatures on `/tickets`.

                    ## Mandatory Rules
                    1. Never enter direct participant PII in ticket descriptions, comments, or root-cause summaries; use pseudonymous subject codes (for example `SUBJ-1001`).
                    2. Record structured resolution codes and root-cause summaries prior to resolving tickets and applying Part 11 closure signatures.
                    """,
                createdAt: baseTime.AddMinutes(-3),
                mappings: BuildRouteMappings(
                    prefix: "m-tck",
                    exactRoute: "/tickets",
                    wildcardRoute: "/tickets/*",
                    articleId: "art-tickets-sop",
                    defaultAnchor: "#gxp-support-ticket-lifecycle",
                    personaAnchors: new Dictionary<string, string>(),
                    priority: 25,
                    createdAt: baseTime.AddMinutes(-3))),

            // 15. /knowledge (Controlled SOP Knowledge Hub Governance)
            CreateSop(
                articleId: "art-knowledge-sop",
                versionId: "ver-knb-502-v2",
                slug: "sop-knb-502-controlled-knowledge-hub",
                title: "SOP-KNB-502: Controlled SOP Knowledge Hub & Regulatory Version Governance",
                categoryId: "cat-regulatory-compliance",
                versionLabel: "1.1",
                versionIndex: 1,
                tags: ["knowledge", "sop", "versioning", "part11"],
                primaryAnchor: "#controlled-sop-repository-governance",
                headingAnchors: new Dictionary<string, string>
                {
                    ["Operational Steps"] = "knowledge-operational-steps",
                },
                markdown: """
                    ## Controlled SOP Repository Usage
                    Governs role-scoped SOP lookup, locked snapshot inspection, and 21 CFR Part 11 Merkle audit verification on `/knowledge`.

                    ## Operational Steps
                    1. Verify that referenced SOP guidance carries `PUBLISHED` status and a locked version snapshot before executing regulated procedures.
                    2. Inspect the 21 CFR Part 11 audit trail tab to verify cryptographic SHA-256 block hashes during quality or regulatory reviews.
                    """,
                createdAt: baseTime.AddMinutes(-2),
                mappings: BuildRouteMappings(
                    prefix: "m-knb",
                    exactRoute: "/knowledge",
                    wildcardRoute: "/knowledge/*",
                    articleId: "art-knowledge-sop",
                    defaultAnchor: "#controlled-sop-repository-governance",
                    personaAnchors: new Dictionary<string, string>(),
                    priority: 25,
                    createdAt: baseTime.AddMinutes(-2))),

            // 16. Clinical Canvas: Design -> Protocol versions & Schedule of activities (?stage=design&section=protocol-versions and ?stage=design&section=schedule-of-activities)
            CreateSop(
                articleId: "art-can-prot-sop",
                versionId: "ver-can-110-v2",
                slug: "sop-can-110-canvas-protocol-versions",
                title: "SOP-CAN-110: Clinical Canvas Protocol Versions, USDM Import & Amendment Impact",
                categoryId: "cat-study-authoring",
                versionLabel: "1.1",
                versionIndex: 2,
                tags: ["clinical-canvas", "protocol-versions", "schedule-of-activities", "usdm", "design", "amendments"],
                primaryAnchor: "#canvas-protocol-versions",
                markdown: """
                    ## Protocol Versions & USDM Draft Governance
                    Governs protocol version inspection, USDM JSON draft import, Schedule of Activities review, and amendment impact evaluation in Clinical Canvas (`stage=design&section=protocol-versions` and `stage=design&section=schedule-of-activities`).

                    ### Key Controls
                    1. Validate USDM schedule structure, visit windows, and form bindings before publishing a new protocol version.
                    2. Record a 21 CFR Part 11 justification whenever importing or superseding protocol versions.

                    ### Schedule of Activities Matrix & Visit Windows
                    Inspect epochs, visit windows, collection rows, CDISC concepts, and protocol footnotes across approved and draft protocol versions before locking or amending the schedule.
                    """,
                createdAt: baseTime.AddMinutes(-1).AddSeconds(-55),
                mappings:
                [
                    .. BuildCanvasSectionMappings(
                        code: "pv",
                        stage: "design",
                        section: "protocol-versions",
                        includeStageFallback: true,
                        articleId: "art-can-prot-sop",
                        defaultAnchor: "#canvas-protocol-versions",
                        createdAt: baseTime.AddMinutes(-1).AddSeconds(-55)),
                    .. BuildCanvasSectionMappings(
                        code: "soa",
                        stage: "design",
                        section: "schedule-of-activities",
                        includeStageFallback: false,
                        articleId: "art-can-prot-sop",
                        defaultAnchor: "#canvas-schedule-of-activities",
                        createdAt: baseTime.AddMinutes(-1).AddSeconds(-55)),
                ],
                headingAnchors: new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["Schedule of Activities Matrix & Visit Windows"] = "canvas-schedule-of-activities",
                }),

            // 17. Clinical Canvas: Start & Conduct -> Sites (?stage=start&section=sites and ?stage=conduct&section=sites)
            CreateSop(
                articleId: "art-can-sites-sop",
                versionId: "ver-can-111-v2",
                slug: "sop-can-111-canvas-study-sites",
                title: "SOP-CAN-111: Clinical Canvas Study Site Roster & Investigator Assignment",
                categoryId: "cat-site-startup",
                versionLabel: "1.1",
                versionIndex: 2,
                tags: ["clinical-canvas", "sites", "investigator", "site-roster", "start", "conduct"],
                primaryAnchor: "#canvas-study-sites",
                markdown: """
                    ## Study Site Roster & Investigator Binding
                    Standardizes clinical site linking, Principal Investigator assignment, and country-level site scope verification in Clinical Canvas (`stage=start&section=sites` and `stage=conduct&section=sites`).

                    ### Operational Steps
                    1. Confirm organization and facility identifiers prior to linking a clinical site to the study.
                    2. Verify site code uniqueness and RBAC scope visibility for assigned site coordinators and monitors.
                    """,
                createdAt: baseTime.AddMinutes(-1).AddSeconds(-52),
                mappings:
                [
                    .. BuildCanvasSectionMappings(
                        code: "st",
                        stage: "start",
                        section: "sites",
                        includeStageFallback: true,
                        articleId: "art-can-sites-sop",
                        defaultAnchor: "#canvas-study-sites",
                        createdAt: baseTime.AddMinutes(-1).AddSeconds(-52)),
                    .. BuildCanvasFullStageSectionMappings(
                        code: "sc",
                        stage: "conduct",
                        section: "sites",
                        articleId: "art-can-sites-sop",
                        defaultAnchor: "#canvas-study-sites",
                        createdAt: baseTime.AddMinutes(-1).AddSeconds(-52)),
                ]),

            // 18. Clinical Canvas: Start -> Site activation (?stage=start&section=site-activation)
            CreateSop(
                articleId: "art-can-actv-sop",
                versionId: "ver-can-112-v2",
                slug: "sop-can-112-canvas-site-activation",
                title: "SOP-CAN-112: Clinical Canvas Site Activation Lifecycle & Country Regulatory Gates",
                categoryId: "cat-site-startup",
                versionLabel: "1.1",
                versionIndex: 2,
                tags: ["clinical-canvas", "site-activation", "irb-iec", "regulatory", "start"],
                primaryAnchor: "#canvas-site-activation",
                markdown: """
                    ## Site Activation Lifecycle Controls
                    Defines site status progression from feasibility and IRB/IEC submission through activation readiness in Clinical Canvas (`stage=start&section=site-activation`).

                    ### Mandatory Checks
                    1. Confirm ethics approval and executed clinical trial agreement dates before advancing site activation state.
                    2. Document regulatory submission blockers via support escalation with study and site scope attached.
                    """,
                createdAt: baseTime.AddMinutes(-1).AddSeconds(-49),
                mappings: BuildCanvasSectionMappings(
                    code: "sa",
                    stage: "start",
                    section: "site-activation",
                    includeStageFallback: true,
                    articleId: "art-can-actv-sop",
                    defaultAnchor: "#canvas-site-activation",
                    createdAt: baseTime.AddMinutes(-1).AddSeconds(-49))),

    ];
}
