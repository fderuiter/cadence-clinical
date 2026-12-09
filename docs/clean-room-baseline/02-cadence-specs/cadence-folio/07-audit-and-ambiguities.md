# Evidence coverage and decisions

The observations describe static evidence and sampled surfaces. Acceptance criteria and baseline targets describe qualification to perform. Human release is pending.

| Area | Evidence and confidence | Canonical coverage |
| --- | --- | --- |
| Study setup and scoped authority | High for site and individual role decisions. Low for equivalent behavior across derived surfaces. | FOLI-FEAT-701 through FOLI-FEAT-709 |
| Study and instrument definitions | High for configuration. Medium for rule evaluation and live definition changes. | FOLI-FEAT-710 through FOLI-FEAT-718 |
| Enrollment and visit lifecycle | High for screening, consent and sampled schedule rules. Medium for amendments and reversals. | FOLI-FEAT-719 through FOLI-FEAT-729 |
| Entry and completeness | High for draft, item and occurrence assertions. Medium for evidence of second entry and dynamic requirements. | FOLI-FEAT-730 through FOLI-FEAT-738 |
| Review, correction and attestation | High for observed query and review steps. Low for concurrency, signed exports and attempt audit. | FOLI-FEAT-739 through FOLI-FEAT-748 |
| Synchronization | High for observable local, polling and retry surfaces. Low for competing-write convergence. | FOLI-FEAT-749 through FOLI-FEAT-753 |
| Clinical history and exchange | Medium for history views and exchange modes. Low for verified version binding, profile fidelity and interrupted processing. | FOLI-FEAT-754 through FOLI-FEAT-759 |

## Open decisions

| ID and confidence | Conflict, gap and impact | Owner and evidence required |
| --- | --- | --- |
| FOLI-AMB-701 Medium | Scheduled chronology, lower and upper boundaries, next-window overlap, baseline missed eligibility, unscheduled missed policy and cessation vary by protocol. Amendment of an active schedule could reinterpret prior data. | Protocol owner. Select policy per version. Test endpoint inclusion, calendar unit, missed reversal, cessation, unaffected occurrence references and existing forms. FOLI-ADR-701. |
| FOLI-AMB-702 Low | Multi-site oversight guidance exceeds direct site denial evidence. Study-wide delegation, unassigned identities, site visibility and revocation across search, artifact delivery, removal and deferred work need parity. | Access owner. Compare grants and measure zero restricted exposure across paired tenants, studies and sites. FOLI-ADR-702 and FOLI-ADR-709. |
| FOLI-AMB-703 Low | Capture completeness, missing-form justification, independent reviewer validation and service acceptance are distinct. Empty mandatory sets, justified completion, requiredness transitions and eligibility for incomplete-review exceptions need policy. | Capture and quality owners. Compare blocked, optional, justified-missing and incomplete forms across entry, reporting and validation with required and zero-required visits. FOLI-ADR-708. |
| FOLI-AMB-704 Medium | Source evidence distinguishes repeated visits and rows. Same-form repetitions, stale drafts on definition withdrawal or retyping, second-entry eligibility and disagreement reconciliation are unresolved. | Study design and migration owners. Test two versions, repeated instances, pending edits and conflicting second entries. |
| FOLI-AMB-705 Medium | Range checks and exception reasons are visible. Boundary inclusion, permitted units and rounding, locale, partial dates, calculation dependencies and atomic exception behavior across import and entry are incompletely established. | Capture validation owner. Exercise both endpoints and precision, test interrupted submission and compare capture and import results. |
| FOLI-AMB-706 Low | Same-thread reopening and linked successor both preserve closure history with different worklist semantics. Clinical correction may make closure evidence stale. | Monitoring owner. Verify repeat challenge, attribution and whether an amendment triggers fresh review. FOLI-ADR-703. |
| FOLI-AMB-707 Low | Definition protection and record protection differ. Authorized unlock, version-wide versus field-level conflicts, competing copy resolution, and recording identifiable rejected attempts remain open. | Data integrity owner. Race competing edits and locks in both orders and determine authority, protected retention, and conflict visibility. FOLI-ADR-704. |
| FOLI-AMB-708 Low | Subject audit omits some design changes. Review manifestation and attributable history exist. Full clinical/design lineage, ordering, retention, tamper evidence and copy parity remain unverified. | Assurance and exchange owners. Reconstruct repeated occurrences after correction, signing, export and restore. Compare bundled and associated regulated copies. FOLI-ADR-705. |
| FOLI-AMB-709 Low | Interactive, scheduled and reconnect operations expose different outcome surfaces. Atomicity, mixed inputs, interrupted runs, snapshot traversal, retention, replay horizon, notification timing, retry policy and bulk limits and service objectives are open. | Operations owner. Reconcile lost acknowledgements, changed replay, partial commits, revocation mid-run, repeated schedules and delayed receipts. FOLI-ADR-706. |
| FOLI-AMB-710 Low | ODM edition evidence differs across supported surfaces. Conformance, repeat and partial-date fidelity, interoperability with receiver profiles, reviewed normalization, CDASH and relevant submission mappings remain open. | Clinical interoperability owner. Select editions and terminology for each intended use and test independent valid, denied, lossy and unsupported exchanges. FOLI-ADR-707. |
| FOLI-AMB-711 Low | Clinical collection is evidenced. Participant self-entry, withdrawal, transfer, study closure, lock-for-analysis, archive, reactivation and disposition authority are unsupported within the reviewed coverage. | Clinical lifecycle and records owners. Establish policy and verification for completion, exceptional reversal, retention and legal hold before extending scope. |
| FOLI-AMB-712 Low | Connected protection and localized time views are visible. Key lifecycle, metadata exposure, privacy decisions and source-time semantics need qualification. | Security and data owners. Test key change, recovery, restricted metadata, UTC, local ambiguity and export fidelity. |

## Additional coverage

| Area | Confidence | Abstract evidence | Feature IDs |
| --- | --- | --- | --- |
| Study administration and individual scheduling | High for actions, medium for downstream effects | Setup, status selection and occurrence creation | FOLI-FEAT-760, FOLI-FEAT-761, FOLI-FEAT-764 |
| Form version lifecycle | High for registration and selection | Version registration and capture presentation | FOLI-FEAT-762, FOLI-FEAT-763 |
| Proposed resolution | Medium | Query decisions and visible state | FOLI-FEAT-765 |
| Metadata and deferred exchange | High for tracking and cancellation controls, medium for delivery and reconciliation | Metadata reads, job views and completed artifact access | FOLI-FEAT-766 through FOLI-FEAT-769 |

## Refresh decisions pending

| ID and confidence | Evidence and impact | Owner and disposition |
| --- | --- | --- |
| FOLI-AMB-718 Medium | Study registration and status actions are evidenced. Status defaults, transition effects and the relationship between individual scheduling and protocol schedule activation remain open. | Study lifecycle and protocol owners. Compare new, active and restricted studies on enrollment, manual scheduling, capture and exchange. Preserve the unresolved closure and archival scope in FOLI-AMB-711. |
| FOLI-AMB-719 Medium | Explicit eligible form version selection and assignment defaults coexist. Precedence at site and study, same-form repeats, second-entry operator independence and comparison rules remain open. | Capture design owner. Compare existing and new instances across a default change, reorder repeat rows and vary operator identity and mismatch outcomes. |
| FOLI-AMB-720 Medium | Queued cancellation is evidenced. A start race, already committed intake units and publication after a cancellation request have unresolved outcomes. | Exchange operations owner. Race trigger and cancellation in both orders, then reconcile job state, committed units and authorized output. FOLI-ADR-710. |

## Pending shared-contract deltas

Folio retains clinical applicability, occurrence binding and workflow decisions. Shared contract IDs require an ownership and compatibility decision against an approved platform snapshot.

| ID | Owner and proposed shared responsibility | Compatibility impact and verification |
| --- | --- | --- |
| FOLI-AMB-713 | Identity owner. Common identity, assurance, privileged lifecycle, delegation and revocation. Folio binds the resulting operation rights to site staff and investigator actions. | Qualify current account, stale session, step-up, recovery and revoked queued write. Map existing study grants without widening authority. |
| FOLI-AMB-714 | Tenancy and security owners. Tenant, study, site and masking decisions for synchronous and deferred surfaces. Folio supplies affiliation, active context and clinical form visibility. | Different scope defaults affect oversight and artifact delivery. Qualify denied counts, worklists, copies and notification payloads. |
| FOLI-AMB-715 | Audit and signing owners. Shared integrity, actor identity, retention and signing manifestation. Folio supplies clinical version, eligibility, meaning and post-amendment status. | Verify prior and current histories and signatures after correction, export and restore. Include a one-byte change and a mismatched association. |
| FOLI-AMB-716 | Study data and interoperability owners. Shared USDM/FHIR spine ownership, release, terminology, identifiers and approved mapping. Folio binds capture definitions and ODM projections to qualified versions. | Study amendments and reused IDs can alter interpretation without a stable mapping. Verify independently qualified definition and clinical round trips, scoped exchange and explicit loss reporting. |
| FOLI-AMB-717 | Notifications owner. Shared recipient authorization, minimum content, delivery, retry and deduplication. Folio supplies discrepancy assignment or operational outcome and the authoritative worklist. | Qualify revocation before delivery, delay, outage and replay. Check zero protected disclosure and one logical assignment despite repeated delivery. |
