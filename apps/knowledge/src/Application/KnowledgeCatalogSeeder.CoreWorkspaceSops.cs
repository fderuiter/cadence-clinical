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
    private static IEnumerable<SopSeed> BuildCoreWorkspaceSopSeeds(DateTimeOffset baseTime) =>
    [
            // 1. /studies (Portfolio directory) — 3 procedural steps
            CreateSop(
                articleId: "art-studies-portfolio-sop",
                versionId: "ver-studies-port-101-v2",
                slug: "sop-std-101-study-portfolio-governance",
                title: "SOP-STD-101: Study Portfolio Governance & Workspace Selection",
                categoryId: "cat-study-authoring",
                versionLabel: "2.1",
                versionIndex: 2,
                tags: ["studies", "portfolio", "governance", "usdm"],
                primaryAnchor: "#study-portfolio-governance",
                headingAnchors: new Dictionary<string, string>
                {
                    ["Operational Steps"] = "portfolio-operational-steps",
                },
                markdown: """
                    ## Purpose & Scope
                    Governs study selection, protocol status verification, and role-scoped workspace entry across `/studies`.

                    ## Operational Steps
                    1. Verify protocol code and lifecycle status (`ACTIVE`, `IN_DESIGN`, or `LOCKED`) prior to opening clinical data workspaces.
                    2. Confirm assigned study and site scope before initiating enrollment, monitoring, or data management actions.
                    3. Escalate missing study assignments to Platform Access Governance via contextual support ticketing.

                    ### Enterprise Portfolio Oversight
                    Sponsor administrators verify tenant-wide study lifecycle readiness, environment locks, and portfolio governance controls.

                    ### Protocol Version Selection
                    Study designers confirm active USDM protocol versions before entering Schedule of Activities or amendment workspaces.

                    ### Assigned Site Study Selection
                    Site coordinators select authorized protocols and verify site activation status before enrolling or updating participants.

                    ### Study Monitoring Entry
                    Clinical Research Associates verify site monitoring assignments, SDV backlogs, and pending visit action items.

                    ### Study Data Review Entry
                    Data managers review open discrepancy query counts and database lock readiness across active protocols.

                    ### Inspection Scope Selection
                    Auditors confirm read-only inspection scope across published study artifacts and immutable audit trails.
                    """,
                createdAt: baseTime.AddMinutes(-60),
                mappings: BuildRouteMappings(
                    prefix: "m-std",
                    exactRoute: "/studies",
                    wildcardRoute: "/studies/*",
                    articleId: "art-studies-portfolio-sop",
                    defaultAnchor: "#study-portfolio-governance",
                    personaAnchors: new Dictionary<string, string>
                    {
                        ["super_admin"] = "#enterprise-portfolio-oversight",
                        ["sponsor_designer"] = "#protocol-version-selection",
                        ["site_crc"] = "#assigned-site-study-selection",
                        ["cra_monitor"] = "#study-monitoring-entry",
                        ["data_manager"] = "#study-data-review-entry",
                        ["auditor"] = "#inspection-scope-selection",
                    },
                    priority: 20,
                    createdAt: baseTime.AddMinutes(-60))),

            // 2. /studies/:studyCode (Parameterized Study Clinical Canvas & participant zoom) — 3 procedural steps
            CreateSop(
                articleId: "art-study-canvas-sop",
                versionId: "ver-study-canvas-102-v2",
                slug: "sop-std-102-active-study-clinical-canvas",
                title: "SOP-STD-102: Active Study Clinical Canvas & Visit Matrix Operations",
                categoryId: "cat-clinical-ops",
                versionLabel: "2.3",
                versionIndex: 2,
                tags: ["studies", "clinical-canvas", "enrollment", "visits", "queries"],
                primaryAnchor: "#active-study-clinical-canvas",
                headingAnchors: new Dictionary<string, string>
                {
                    ["Key Controls"] = "study-canvas-key-controls",
                    ["Investigator Oversight & Sign-Off"] = "investigator-oversight-and-signoff",
                },
                markdown: """
                    ## Purpose & Scope
                    Defines standard operating procedures for executing study-specific enrollment, visit schedule navigation, and form query resolution inside `/studies/:studyCode`.

                    ## Key Controls
                    1. Use pseudonymous subject codes (for example `SUBJ-1001`) exclusively; never enter direct participant PII.
                    2. Supply a clear 21 CFR Part 11 reason for change whenever recording or amending clinical observations.
                    3. Review open form queries and SDV indicators prior to visit sign-off.

                    ### Participant Timeline & Visit Record
                    Inspect longitudinal visit completion, scheduled windows, and open form queries within the individual participant record view.

                    ### Study Governance & Locks
                    Sponsor administrators oversee study-level access boundaries, freeze milestones, and lock authorization.

                    ### Visit Schedule & Form Definitions
                    Sponsor designers maintain USDM visit schedules, collection specifications, and controlled terminology bindings.

                    ### Subject Enrollment & Visit Capture
                    Site coordinators verify eligibility criteria and enter contemporaneous visit assessments under pseudonymous subject IDs.

                    ### Investigator Oversight & Sign-Off
                    Site investigators review clinical significance assessments, protocol deviations, and 21 CFR Part 11 visit attestations.

                    ### Study SDV & Query Oversight
                    Monitors track source data verification progress and issue targeted discrepancy queries across assigned sites.

                    ### Study Query Triage & Cleanliness
                    Data managers reconcile aged queries, coding flags, and cross-form consistency checks prior to milestone locks.

                    ### Study Safety Signal Review
                    Medical monitors and safety officers evaluate serious adverse event trends and laboratory alert thresholds.

                    ### Study Audit Trail Inspection
                    Auditors perform read-only verification of study lineage, electronic signatures, and contemporaneous change reasons.
                    """,
                createdAt: baseTime.AddMinutes(-50),
                mappings: BuildParameterizedStudyMappings(
                    articleId: "art-study-canvas-sop",
                    createdAt: baseTime.AddMinutes(-50))),

            // 3. /ecrf (Subject Enrollment & eCRF Data Capture + ?form=* zoom) — 3 procedural steps
            CreateSop(
                articleId: "art-ecrf-sop",
                versionId: "ver-ecrf-201-v2",
                slug: "sop-ecrf-201-subject-enrollment",
                title: "SOP-ECRF-201: Subject Enrollment & eCRF Data Capture",
                categoryId: "cat-clinical-ops",
                versionLabel: "2.2",
                versionIndex: 2,
                tags: ["ecrf", "enrollment", "gxp-edc", "site-sop"],
                primaryAnchor: "#subject-enrollment-and-visit-entry",
                headingAnchors: new Dictionary<string, string>
                {
                    ["Mandatory GxP Controls"] = "ecrf-mandatory-gxp-controls",
                },
                markdown: """
                    ## Purpose & Scope
                    This Standard Operating Procedure (SOP) governs all clinical trial personnel executing electronic Case Report Form (eCRF) data capture, subject registration, source verification, and discrepancy query management within the Cadence Clinical Research Platform.

                    ## Mandatory GxP Controls
                    1. Confirm informed consent verification prior to recording baseline assessments.
                    2. Record contemporaneous source-verified measurements and document mandatory change justifications for every amendment.
                    3. Escalate protocol deviations or locked-form blockers via Contextual Help using pseudonymous subject identifiers only.

                    ### eCRF Form Capture & Change Reason
                    Verify unit conversions, controlled terminology selections, and non-PII 21 CFR Part 11 change reasons when saving form instances.

                    ### Discrepancy Management & Coding
                    Triage open validation queries, document source-backed responses, and reconcile MedDRA/WHODrug coding terms before form lock.

                    ### EDC Governance & Locks
                    Sponsor administrators govern eCRF environment locks, freeze rules, and role-level data entry permissions.

                    ### CRF Layout Validation
                    Study designers verify form item bindings, CDASH/SDTM annotations, and edit-check firing conditions prior to live capture.

                    ### eCRF SDV & Query Verification
                    Clinical Research Associates verify eCRF entries against clinic source records and close answered discrepancy queries.

                    ### eCRF Audit Trail Review
                    Auditors inspect item-level revision histories, actor attributions, and SHA-256 Merkle chain integrity.
                    """,
                createdAt: baseTime.AddMinutes(-40),
                mappings:
                [
                    .. BuildRouteMappings(
                        prefix: "m-crf",
                        exactRoute: "/ecrf",
                        wildcardRoute: "/ecrf/*",
                        articleId: "art-ecrf-sop",
                        defaultAnchor: "#subject-enrollment-and-visit-entry",
                        personaAnchors: new Dictionary<string, string>
                        {
                            ["super_admin"] = "#edc-governance-and-locks",
                            ["sponsor_designer"] = "#crf-layout-validation",
                            ["site_crc"] = "#subject-enrollment-and-visit-entry",
                            ["cra_monitor"] = "#ecrf-sdv-and-query-verification",
                            ["data_manager"] = "#discrepancy-management-and-coding",
                            ["auditor"] = "#ecrf-audit-trail-review",
                        },
                        priority: 25,
                        createdAt: baseTime.AddMinutes(-40)),
                    NewMapping(
                        "m-stc-q-form",
                        "/studies/:studyCode?form=*",
                        null,
                        "art-ecrf-sop",
                        "#ecrf-form-capture-and-change-reason",
                        65,
                        createdAt: baseTime.AddMinutes(-40)),
                ]),

            // 4. /ctms (Site Monitoring Visits & CTMS) — 2 procedural steps
            CreateSop(
                articleId: "art-ctms-sop",
                versionId: "ver-ctms-302-v2",
                slug: "sop-ctms-302-site-monitoring",
                title: "SOP-CTMS-302: Site Monitoring Visits & Source Data Verification",
                categoryId: "cat-site-monitoring",
                versionLabel: "1.5",
                versionIndex: 1,
                tags: ["ctms", "monitoring", "sdv", "cra", "trip-reports"],
                primaryAnchor: "#site-monitoring-and-sdv",
                headingAnchors: new Dictionary<string, string>
                {
                    ["Operational Checklist"] = "ctms-operational-checklist",
                    ["Site Visit Readiness & Delegation"] = "site-visit-readiness",
                },
                markdown: """
                    ## Site Monitoring & SDV Procedures
                    Governs Clinical Trial Management System (CTMS) monitoring visit scheduling, follow-up letters, CRA workload balancing, and site milestone tracking across `/ctms`.

                    ## Operational Checklist
                    1. Reconcile site enrollment metrics and pending monitoring action items prior to on-site or remote visits.
                    2. Document monitoring findings with ICH E6(R3) severity classification and link follow-up CAPA or support tickets.

                    ### CTMS Portfolio Oversight
                    Sponsor operations track site milestone attainment, monitoring cadence compliance, and regional enrollment velocity.

                    ### Monitoring Plan Alignment
                    Study designers align risk-based monitoring (RBQM) critical data indicators with Schedule of Activities assessments.

                    ### Site Visit Readiness & Delegation
                    Site coordinators maintain current delegation logs, source chart availability, and action-item remediation prior to CRA visits.

                    ### Monitoring Query Reconciliation
                    Data managers reconcile unresolved monitoring findings with open eCRF discrepancy queries before interim locks.

                    ### Monitoring Visit Report Inspection
                    Auditors verify signed monitoring visit reports, follow-up communications, and CAPA closure evidence.
                    """,
                createdAt: baseTime.AddMinutes(-30),
                mappings: BuildRouteMappings(
                    prefix: "m-ctm",
                    exactRoute: "/ctms",
                    wildcardRoute: "/ctms/*",
                    articleId: "art-ctms-sop",
                    defaultAnchor: "#site-monitoring-and-sdv",
                    personaAnchors: new Dictionary<string, string>
                    {
                        ["super_admin"] = "#ctms-portfolio-oversight",
                        ["sponsor_designer"] = "#monitoring-plan-alignment",
                        ["site_crc"] = "#site-visit-readiness",
                        ["cra_monitor"] = "#site-monitoring-and-sdv",
                        ["data_manager"] = "#monitoring-query-reconciliation",
                        ["auditor"] = "#monitoring-visit-report-inspection",
                    },
                    priority: 25,
                    createdAt: baseTime.AddMinutes(-30))),

            // 5. /ssu (Site Startup & Greenlight Activation) — 2 procedural steps
            CreateSop(
                articleId: "art-ssu-sop",
                versionId: "ver-ssu-205-v2",
                slug: "sop-ssu-205-site-startup-greenlight",
                title: "SOP-SSU-205: Site Startup, Regulatory Greenlight & Country Activation",
                categoryId: "cat-site-startup",
                versionLabel: "1.3",
                versionIndex: 1,
                tags: ["ssu", "site-startup", "greenlight", "regulatory", "activation"],
                primaryAnchor: "#site-greenlight-activation-matrix",
                headingAnchors: new Dictionary<string, string>
                {
                    ["Greenlight Verification"] = "ssu-greenlight-verification",
                    ["Site Initiation Visit & Greenlight"] = "site-initiation-visit-greenlight",
                },
                markdown: """
                    ## Site Startup & Greenlight Activation Gate
                    Establishes mandatory regulatory, ethics (IRB/IEC), contract, essential document, and training prerequisites required before certifying site activation on `/ssu`.

                    ## Greenlight Verification
                    1. Confirm Essential Document List (EDL) artifacts and Delegation of Authority sign-offs are complete.
                    2. Verify country regulatory approval and IP pharmacy readiness before issuing greenlight certification.

                    ### Global Country Activation Gates
                    Sponsor operations verify competent authority approvals, clinical trial agreements, and site roster readiness across participating countries.

                    ### Protocol Country-Pack Alignment
                    Study designers align country-specific ICF templates and local assessment rules with the master USDM protocol.

                    ### Site Essential Documents Checklist
                    Site coordinators upload current IRB/IEC approvals, investigator CVs, medical licenses, and laboratory certifications.

                    ### Site Initiation Visit & Greenlight
                    Monitors confirm Site Initiation Visit (SIV) completion and facility readiness prior to greenlight release.

                    ### EDC Environment Release Gate
                    Data managers confirm production eCRF edit checks and randomization tables are validated before unlocking site enrollment.

                    ### Greenlight Certification Audit
                    Auditors inspect timestamped greenlight tokens and prerequisite document completeness prior to first-patient-in.
                    """,
                createdAt: baseTime.AddMinutes(-20),
                mappings: BuildRouteMappings(
                    prefix: "m-ssu",
                    exactRoute: "/ssu",
                    wildcardRoute: "/ssu/*",
                    articleId: "art-ssu-sop",
                    defaultAnchor: "#site-greenlight-activation-matrix",
                    personaAnchors: new Dictionary<string, string>
                    {
                        ["super_admin"] = "#global-country-activation-gates",
                        ["sponsor_designer"] = "#protocol-country-pack-alignment",
                        ["site_crc"] = "#site-essential-documents-checklist",
                        ["cra_monitor"] = "#site-initiation-visit-greenlight",
                        ["data_manager"] = "#edc-environment-release-gate",
                        ["auditor"] = "#greenlight-certification-audit",
                    },
                    priority: 25,
                    createdAt: baseTime.AddMinutes(-20))),

            // 6. /mdr (Study Authoring & MDR + ?proposal=* zoom)
            CreateSop(
                articleId: "art-mdr-sop",
                versionId: "ver-mdr-104-v2",
                slug: "sop-mdr-104-soa-matrix-authoring",
                title: "SOP-MDR-104: Schedule of Activities Matrix & Protocol Authoring",
                categoryId: "cat-study-authoring",
                versionLabel: "3.1",
                versionIndex: 3,
                tags: ["mdr", "usdm", "soa-matrix", "study-design"],
                primaryAnchor: "#schedule-of-activities-matrix-authoring",
                headingAnchors: new Dictionary<string, string>
                {
                    ["Authoring Steps"] = "mdr-authoring-steps",
                },
                markdown: """
                    ## Protocol Metadata Management & SoA Design
                    Standardizes CDISC USDM Schedule of Activities authoring and controlled terminology binding.

                    ## Authoring Steps
                    1. Bind every clinical activity and eCRF item to an approved CDISC Biomedical Concept and NCI Codelist version.
                    2. Document protocol amendment rationale and assess downstream participant visit impact before publishing a new version.

                    ### Amendment Proposal Review
                    Review structural Schedule of Activities diffs, version lineage, and governance sign-off prerequisites before approving protocol proposals.
                    """,
                createdAt: baseTime.AddMinutes(-15),
                mappings:
                [
                    .. BuildRouteMappings(
                        prefix: "m-mdr",
                        exactRoute: "/mdr",
                        wildcardRoute: "/mdr/*",
                        articleId: "art-mdr-sop",
                        defaultAnchor: "#schedule-of-activities-matrix-authoring",
                        personaAnchors: new Dictionary<string, string>(),
                        priority: 20,
                        createdAt: baseTime.AddMinutes(-15)),
                    NewMapping(
                        "m-stc-q-proposal",
                        "/studies/:studyCode?proposal=*",
                        null,
                        "art-mdr-sop",
                        "#amendment-proposal-review",
                        72,
                        createdAt: baseTime.AddMinutes(-15)),
                ]),

            // 7. /audit (21 CFR Part 11 Audit Trail Inspection)
            CreateSop(
                articleId: "art-audit-sop",
                versionId: "ver-aud-401-v2",
                slug: "sop-aud-401-audit-trail-inspection",
                title: "SOP-AUD-401: 21 CFR Part 11 Audit Trail & Qualification Inspection",
                categoryId: "cat-regulatory-compliance",
                versionLabel: "1.1",
                versionIndex: 1,
                tags: ["audit", "part11", "gxp", "compliance"],
                primaryAnchor: "#gxp-audit-trail-inspection",
                headingAnchors: new Dictionary<string, string>
                {
                    ["Inspection Steps"] = "audit-inspection-steps",
                },
                markdown: """
                    ## Audit Trail Inspection Guidelines
                    Defines SHA-256 Merkle audit chain verification and regulatory inspection procedures.

                    ## Inspection Steps
                    1. Filter immutable audit records by study, actor, entity, and UTC date window while preserving read-only inspection posture.
                    2. Verify predecessor and block SHA-256 hashes prior to exporting signed regulatory inspection bundles.
                    """,
                createdAt: baseTime.AddMinutes(-10),
                mappings: BuildRouteMappings(
                    prefix: "m-aud",
                    exactRoute: "/audit",
                    wildcardRoute: "/audit/*",
                    articleId: "art-audit-sop",
                    defaultAnchor: "#gxp-audit-trail-inspection",
                    personaAnchors: new Dictionary<string, string>(),
                    priority: 20,
                    createdAt: baseTime.AddMinutes(-10))),

    ];
}
