# Workflows and interaction contracts

Cadence Atlas shall evaluate current authority at intake and each protected disclosure boundary. Apply tenant, study, applicable site and blinding constraints to rows, totals, facets, excerpts, error details, duplicate matches, notifications, content, attachments, outputs and status. Scope denial reveals zero restricted data or existence signals. The protected audit path records attributable outcomes according to the effective policy.

Cadence Atlas shall use an expected state or revision for competing mutations. One winning transition commits its domain result and required evidence together or makes neither visible. Record actor or service, operation, target, affected version, event and receipt times, outcome and any required reason. A retried accepted mutation with the same logical identity and equivalent intent returns the existing permitted outcome. Reuse with different intent produces a conflict. A timeout with unknown disposition is reconciled through scoped status before resubmission. Record deadlines, retry ceiling, maximum index lag, artifact expiry and escalation in approved operational policy. Interactive service targets are in ATLA-NFR-707 and ATLA-NFR-708.

Read requests select scope, filters, fields and stable sort. Use an immutable identity tie-breaker. Bind a page cursor to the query and eligible view, reevaluate authority per page, and require restart when a coherent page is unavailable. Bulk requests declare selection, scope and atomicity. Release and version-history import use all-or-nothing publication. Per-item jobs with independent effects expose eligible per-item status. Version external interactions explicitly. Preserve operation identity and causal order per changed subject. Deferred consumers may receive duplicates and must reconcile logical effects before retry. A post-commit dispatch failure leaves the committed record intact and the delivery status recoverable.

## ATLA-WF-701 Staff assignment and notice

Cadence Atlas is the sole write authority for study-site identity and activation. Greenlight shall bind the tenant, sponsor, study, site and exact approved effective Blueprint release to a versioned approval and the site delegation records. A delegate shall exercise only current operation-specific site duties. Suspension or revocation blocks new downstream effects. Publish a scoped reference to consumers, which cannot change the authoritative site or greenlight.

Validate the role, duty scope and interval before allocating or accepting a claim. When two eligible staff claim one slot, one update wins. Once allocation commits, submit a notice keyed to assignment and relevant revision. A revoked recipient receives no protected payload on retry. An undelivered notice remains visible to the authorized coordinator. Test an interrupted send, reassignment and changed grant under ATLA-FEAT-707 through ATLA-FEAT-710.

## ATLA-WF-702 Participation, decision and report

Resolve an eligible candidate and study-local references, record allowed screening answers, then apply the requested decision against the expected predecessor. A correction adds an attributable decision. Use a common authorized cutoff for aggregates and exported projections. Compare before and after an amended enrollment and verify that denied rows and disabled fields never enter the export. Counting unit and correction semantics remain open under ATLA-AMB-702.

## ATLA-WF-703 Visit scheduling and publication

Resolve a study-local visit definition, a fixed or relative window, and applicable conflict subjects. For half-open intervals, overlap exists if \(\max(s_1,s_2)<\min(e_1,e_2)\). Adjacent intervals therefore do not overlap. Validate an edit against the current schedule revision and preserve the earlier committed appointment in its history. Commit before queuing distribution. Missing anchors and concurrent edits produce a scoped failure with the previous appointment available. Recalculate versus reissue after an anchor change remains open under ATLA-AMB-704.

## ATLA-WF-704 Intake and filing

Accept a permitted interactive upload or configured inbound submission under a logical identity. Validate placement, category, required attributes and content. Acknowledge processing separately from filing. A permanent rejection has an accessible terminal diagnostic. A transient error follows bounded replay and exposes final exhaustion. Compare a disconnected caller's retry before and after commit and verify one filed document and one authoritative outcome. Processing does not disclose another caller's duplicate match.

## ATLA-WF-705 Version review and publication

```mermaid
sequenceDiagram
    actor Contributor
    participant Operations as Cadence Atlas
    actor Reviewer
    participant Evidence
    Contributor->>Operations: Submit selected version
    Operations->>Reviewer: Present scoped review request
    Reviewer->>Operations: Decide version at expected review state
    Operations->>Evidence: Commit decision and version linkage
    Operations-->>Reviewer: Return accepted disposition
    Contributor->>Operations: Request eligible publication
    Operations->>Evidence: Commit current pointer and supersession
    Operations-->>Contributor: Return published version identity
```

A timed review and a human decision compete on the same expected state. The loser emits no action. Resubmission and replacement preserve the earlier review and its version. A failed commit leaves the predecessor current. For a signed deployment, verify linkage in original, superseded, exported and restored copies.

## ATLA-WF-706 Discovery after authorized change

After a placement, attribute or access change, refresh the affected discovery scope. A failed refresh leaves authoritative records intact. Current authorization applies even before refresh converges. Immediately after access revocation, probe browse, search, excerpt, count, facet, duplicate matches and direct reads. After successful refresh, verify old text or metadata values no longer match the corrected document.

## ATLA-WF-707 Completeness at a cutoff

Candidate policy pending ATLA-AMB-712. For cutoff \(t\), use \(E_t\) for applicable visible expectations and \(F_t\subseteq E_t\) for expectations fulfilled by an eligible version current and approved by \(t\). Missing count is \(|E_t|-|F_t|\). Calculate \(100|F_t|/|E_t|\) and show one decimal with half-up rounding. Show N/A for an empty denominator. A fulfilled expectation is late only if the eligible version's filing instant exceeds the due instant. A missing expectation is overdue only after its due instant. Equal instants are on time and absence of a due instant omits timeliness. Study and site scopes have separate totals.

With two study obligations and one qualifying file, show 50.0%. For a site with zero applicable visible obligations, show N/A. At a cutoff equal to the due instant, verify that a still-missing obligation is not overdue. Repeat after supersession and confirm both historical cutoffs remain reproducible. Snapshot failure yields no partial totals.

## ATLA-WF-708 Derived content and inspection release

Resolve versions at request time. Track authorized generation, supported byte ranges, cancellation, failure and completion. Revalidate requester and recipient scope at pickup or transfer. Release one coherent selection with recipient, version identities, integrity checks and custody evidence. Record delivery or unresolved receipt. An interrupted transfer has a detectable reconciliation outcome. Test cancellation versus completion, revocation of one member, and byte modification against the manifest.

## ATLA-WF-709 Recovery, hold and disposition

Withdraw from active discovery while maintaining recoverable custody, then restore to an authorized valid placement or assess eligibility for irreversible disposition. Evaluate the current hold and retention policy with the disposition commit. A hold that takes effect before that commit prevents removal. Keep evidence required for reconstruction. Verify a denied restore, the cutoff boundary and a race between a new hold and disposition.

## ATLA-WF-710 Inbound and outbound exchange

For an enabled profile, pin edition, supported operations, vocabulary and mapping, identifier scope and compatibility window. Validate structure, version, references, destination and actor before publication. Retain version order and current selection where supported and report lossy mappings explicitly. Complete one independent round trip and reject unsupported profiles, missing mandatory elements, forbidden values and cross-tenant references without partial publication. Replay an accepted import after a lost acknowledgement. USDM and FHIR bindings require the decision under ATLA-AMB-720.
