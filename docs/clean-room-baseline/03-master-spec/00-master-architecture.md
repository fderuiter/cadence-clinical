# Cadence suite architecture

Stage B2 synthesis for human review. Cadence supports study design, execution, oversight and controlled evidence retrieval. The suite boundary contains the responsibilities below. Each deployment selects its intended use, study policies, exchange profiles and applicable controls before making operational or compliance claims.

## C4 level 1 system context

```mermaid
flowchart LR
  Participant["Participant"]
  StudyTeam["Sponsor, investigator and site staff"]
  Oversight["Monitor, quality reviewer and inspector"]
  Safety["Safety operations"]
  Cadence["Cadence suite"]
  Identity["External identity authority, when configured"]
  Clinical["Clinical, laboratory, imaging and device systems"]
  Exchange["Authorized design, clinical and reporting counterparts"]
  Delivery["Notification provider, when configured"]
  Participant -->|"Consent, assigned activities and responses"| Cadence
  StudyTeam -->|"Design, admission, capture and trial operations"| Cadence
  Oversight -->|"Scoped review and inspection copies"| Cadence
  Safety -->|"Case maintenance and local reporting artifacts"| Cadence
  Identity <-->|"Identity and delegated authority"| Cadence
  Clinical <-->|"Profile-scoped orders, results, images and observations"| Cadence
  Exchange <-->|"Versioned artifacts and acknowledgement where enabled"| Cadence
  Cadence -->|"Authorized minimized notice"| Delivery
```

## Responsibilities inside the suite boundary

| Boundary | Responsibility and exchanged information | Canonical contracts |
| --- | --- | --- |
| Platform | Shared principal, delegation, tenancy, regulated audit, version-linked signature, disclosure policy controls, exchange profiles, event delivery, telemetry and accessible shared interaction. Modules bind these services to their own operations and data. | PLAT-FEAT-701 through PLAT-FEAT-708 |
| Cadence Core | Register and revise accepted study definitions, manage clinical resource interactions and scope, qualify exchange, and resolve and distribute release-qualified semantic references. | CORE-WF-701 through CORE-WF-710 |
| Cadence Workspace | Manage clinical user context, form definition and release, care identity, encounters, observations and deferred clinical messaging. | WORK-WF-701, WORK-WF-704 through WORK-WF-711 |
| Cadence Blueprint | Author and release study designs, manage schedule and definition dependencies, and project version-linked capture and tabulation metadata. Observational design has its own downstream workflow. | BLUE-WF-701 through BLUE-WF-707 |
| Cadence Folio | Operate study capture, enrollment-linked visits, discrepancies, verification, attestation, imports and scoped copies. | FOLI-WF-701 through FOLI-WF-706 |
| Cadence Atlas | Manage trial operations and planned appointments, and retain trial-file originals, review, completeness and inspection-copy evidence. | ATLA-WF-701 through ATLA-WF-710 |
| Cadence Beacon | Serve participant entry, consent, assignment and response workflows, with separate receipt, delivery and withdrawal outcomes. | BEAC-WF-701 through BEAC-WF-707 |
| Cadence Assure | Evaluate monitoring policies and results, govern controlled quality records and actions, and retain intended-use assurance evidence and dispositions. | ASSU-WF-701 through ASSU-WF-710 |
| Cadence Allocate | Validate and activate study allocation designs, admit and assign, reconcile uncertain outcomes, and govern treatment projections and emergency access. | ALLO-WF-701 through ALLO-WF-705 |
| Cadence Vigil | Maintain safety reports, resolve terminology, prepare local report artifacts and review supplied synthetic comparison candidates. Receiver automation and regulatory clock handling remain open. | VIGI-WF-701 through VIGI-WF-704, VIGI-AMB-716 |
| Cadence Lens | Stage and commit imaging, issue laboratory results, exchange selected versions and reconcile telemetry capture, intake and datasets. | LENS-WF-701 through LENS-WF-706 |

## Trust crossings

| Crossing | Control and verification boundary | Canonical contracts |
| --- | --- | --- |
| Human or service to protected operation | Check current identity and operation plus tenant and applicable sponsor, study, site and target scope. Verify denied direct reads, search, counts, exports and deferred results. An external login or selected workspace context supplies no implicit access to clinical records. | PLAT-FEAT-701, PLAT-FEAT-702, PLAT-NFR-701 |
| Blinded to restricted treatment information | Apply study-specific projection across messages, errors, reports and exports. Emergency disclosure follows approved study authority, reason and audit controls. | PLAT-FEAT-704, PLAT-WF-702, ALLO-WF-704, PLAT-AMB-704 |
| Record authority to consumer or inspector | Pass the authorized version or projection with provenance. Preserve signature linkage and withhold restricted originals, lineage and unrelated data. | PLAT-FEAT-703, PLAT-FEAT-705, ATLA-WF-708 |
| Interactive to deferred or external delivery | Recheck effective authority at protected work and retrieval. A committed event, delivery attempt and acknowledgement have distinct meanings. Ordering, retry and replay depend on the admitted binding. | PLAT-WF-701, PLAT-WF-703, PLAT-AMB-702, PLAT-AMB-706 |
| Diagnostics to telemetry destination | Correlate permitted observations with opaque identifiers. Test the exported data and metadata for restricted values. | PLAT-FEAT-707, PLAT-AMB-707 |
| Exchange peer to clinical context | Verify profile, namespace, version, associations and authorization. Hold enablement pending profile and loss-policy decisions. | PLAT-FEAT-705, PLAT-AMB-705, CORE-WF-707 |

The context diagram represents permitted roles and candidate crossings. The linked workflow and ambiguity IDs determine which exchanges have enough evidence to qualify a deployment. Suite orchestration, global identity reconciliation and a single transaction across module boundaries remain unconfirmed.

## Public participant trust boundary

Beacon participant entry and self-service shall run in a physically isolated deployment boundary with separate execution hosts, network segments, credentials, session issuance and rate-limit budgets from staff and administration. The participant edge has no direct route or credential to staff services, regulated stores, allocation detail or keys. The public perimeter admits only public study materials, participant authentication, scoped membership and assignments, participant consent and response submission, own receipt reconciliation and withdrawal. A dedicated mediated crossing validates current authority, synthetic-safe contract shape, exact revision, rate and subject scope on each request. It returns narrowly scoped participant outcomes. Staff activity, oversight, diagnostics, telemetry and emergency disclosure use separate trust boundaries. The Beacon workflows and PLAT-FEAT-704 specify denied paths.

## Study design and analytical boundary

Blueprint owns authored cohort, comparative and observational definitions and reproducible design projections against pinned mappings and authorized fixtures. It does not operate live observational cohorts, execute comparative analyses on live records or assert study results. Enable clinical exchange only for expressly qualified exact USDM 3.x or 4.x editions. Cross-major compatibility requires a named validated mapping. Hold automated adoption when clinically meaningful content is lost or an amendment lacks an approved impact projection. Apply BLUE-FEAT-716, BLUE-FEAT-717 and BLUE-FEAT-719 before downstream activation.
