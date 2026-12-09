# Workflows and contracts

## BLUE-WF-701 Publish and amend a design

[OBSERVED] Minor snapshots, locked major snapshots, bundle release and reopening are described by lifecycle guidance and supported by historical reads. Final publication eligibility, independent approval and stale-write handling remain open.

```mermaid
sequenceDiagram
    participant D as Designer
    participant B as Study design boundary
    participant R as Reviewer or publisher
    participant C as Design consumer
    D->>B: Save draft with activities, visits and terminology
    R->>B: Request minor snapshot of parent design
    B-->>R: Return minor version identity
    R->>B: Inspect version and request major lock
    B-->>R: Return locked version identity
    C->>B: Request named major version
    B-->>C: Return version-specific design
    D->>B: Reopen and amend a visit window
    C->>B: Repeat read of named major version
    B-->>C: Return earlier published window
```

**Synthetic verification.** Use baseline day 0, follow-ups on days 14 and 28 and a repeating series. Assign one reused definition to two visits. Pin a dated catalogue release and capture both snapshot identities. Amend one visit window after reopening, create the next publication, and compare four views by version. Submit two writes from the same starting draft, including a possible release between writes. Record whether any edit was rejected, reconciled or overwritten and whether the snapshot represents one coherent design. Exercise a failed lock by presenting an invalid selection and inspect lifecycle, pins, version availability and parts. Timed-out lock requests require reconciliation by explicit version lookup before retry. The effect of retry and rollback is unverified. See BLUE-AMB-701 through BLUE-AMB-703.

## BLUE-WF-702 Adopt terminology and revised definitions

[OBSERVED] The steward ingests dated packages. A designer selects at most one package per catalogue, reviews missing terms and may accept selected definition revisions. A snapshot without an explicit pin can record an automatically selected package.

| Step | Black-box evidence or verification condition |
| --- | --- |
| Stage catalogue release | Record catalogue, date and base release if extended. Check that a rejected or interrupted ingest has an identifiable result. |
| Review applicability | Compare an included term with a term absent in the candidate and a definition retiring after selection. Record warning, blocking error or acceptance separately at edit, pre-validation, lock and export. |
| Release and reopen | Repeat with no explicit pin. Compare effective packages on the snapshot and reopened draft. Re-read the first snapshot after a catalogue and definition update. |
| Recover | On retry compare package identity, historic pins and imported term counts. Replay, rollback and termination bounds are unresolved under BLUE-AMB-707. |

## BLUE-WF-703 Edit and preview the schedule

[OBSERVED] Single and all-valid bulk edits change assignment counts. A batch contract includes item-level errors. Use two valid pairs and one nonexistent activity in a mixed batch, then read the stored assignments and counts by visit, group and part. Record committed pairs and item outcomes separately. Compare a grouped preview, a repeating series and a version-specific protocol preview. Reapply the batch after an ambiguous response and compare identities and counts. Compensation by inverse edits depends on a confirmed result and current edit authority. Partial commit and atomicity remain open under BLUE-AMB-705.

## BLUE-WF-704 Transfer and validate a design artifact

[OBSERVED] Structured design retrieval, form metadata exchange, template pre-validation and operator study transfer are separate interactions. Bind the consumer request to study, version and applicable exchange profile. Compare exported values, references and timing units against the named version. Exercise missing mandatory elements, unsupported editions, missing references, denied access and truncated transfer. A failed exchange requires an inspectable error and reconciliation against the current receiver state before retry as a Cadence verification target. Independent round trips and reportable losses remain acceptance work.

| Interaction | Version or profile evidence | Open contract |
| --- | --- | --- |
| Structured design download | Payload declares the USDM model edition. Exact model edition is unresolved. | Check the declared edition, schema, relationships, version mismatch and mappings under BLUE-AMB-704. |
| Controlled Terminology | Dated CDASH CT 2020-11-06 and 2021-03-26 and SDTM CT 2021-06-25 evidenced in release metadata. | Installed range, required catalogue selection and invalid or outdated pin policy are open. |
| ODM metadata | ODM 1.3.2 declaration evidenced in XML. | Confirm active import/export profile, extension handling and missing/unsupported element outcomes. Use metadata only. |
| CDASH | CDASH 1.2 and CDASHIG 2.0, 2.1 and 2.2 appear in release metadata. | Confirm installed editions and any binding to exported metadata. |
| CORE and template validation | Template pre-validation is advertised. A CORE integration, version, rule identifiers and results are unconfirmed. | For a claimed integration, test a pinned ruleset, input fingerprint and positive/negative rule result. |

## Cross-workflow interaction guarantees

| Area | Treatment |
| --- | --- |
| Read and browse | A read can select a study and named version where supported. Study search and catalogue browsing are documented. Supported filters, null ordering, stable sort keys, pagination limits and consistency under edits remain open under BLUE-AMB-717. Verify no duplicates or omissions when traversing an unchanged authorized result, including tied sort keys. |
| Version and errors | Distinguish missing study, unavailable named version, invalid reference, denied access and validation failure in test evidence without exposing protected existence. Structured error shapes and error redaction are open. |
| Bulk and event delivery | Operator-triggered imports and exports and time-bounded notice visibility are evidenced. Delivery events, acknowledgement, deduplication, ordering, idempotency keys, resume and replay windows are unverified. Notice visibility does not establish message delivery. |
| Consistency and recovery | Snapshot history supports explicit re-read. Transaction scope for mixed batches, transfer, and release is unresolved. Predefine and test timeout, retry and compensation behavior for each operation before claiming assurance. No observed SLA or service timeout is established. Cadence interactive and recovery targets are specified in BLUE-NFR-707 and BLUE-NFR-710. |

## BLUE-WF-705 Project design metadata into capture and tabulation

The standards steward selects an authorized design snapshot and exact form, vocabulary, mapping and profile versions. Retrieval follows BLUE-FEAT-717 and BLUE-FEAT-756. Bind scheduled occurrences under BLUE-FEAT-750 and resolve shared concepts under BLUE-FEAT-765. Each requested collection binding receives a result, including separate outcomes for an unknown concept and a known concept with no mapping. One capture revision supplies both form representations. One tabulation revision supplies variable metadata and the dataset shell. See BLUE-FEAT-766 through BLUE-FEAT-774.

```mermaid
sequenceDiagram
  actor Steward
  participant Design
  participant Projection
  participant Review
  Steward->>Design: Select authorized design revision
  Design->>Projection: Send occurrences and concept references
  Steward->>Projection: Select form, terminology, mapping and target profiles
  Projection->>Review: Stage artifacts and per-reference outcomes
  Review-->>Steward: Return lineage, coverage and check outcomes
```

| Concern | Candidate contract and verification |
| --- | --- |
| Selection and read | Bind the whole request to one exact input set. Unsupported profiles or unavailable revisions produce explicit outcomes. Never substitute a current draft. Proposed enumeration filters by study, artifact type, revision and validation status. Traverse an authorized fixed selection ordered by identity and revision with zero omissions and duplicates. Final cursor semantics remain under BLUE-AMB-717. |
| Bulk, consistency and compensation | Reconcile each requested occurrence and reference, including unmapped references. An interruption, failed check or late result leaves the previous current selection intact. Repeat with the same selection and verify semantically equivalent outputs, then explicitly select a new revision and verify independent attribution. |
| Events, ordering and replay | Order review transitions within each artifact revision. Correlate actor, request and outcome under BLUE-NFR-704. Replay against the same selection and reconcile by artifact and revision. Subscriber ordering, retention, deadlines and deferred latency objectives remain open under BLUE-AMB-707 and BLUE-AMB-715. |
| Profile and loss | Record the exact USDM, ODM, CDASH, SDTM, Define-XML, Controlled Terminology and rule editions applicable to each output. Examples cover ODM 1.3.2 and 2.0 separately, SDTMIG 3.4 and a narrow findings mapping. Example model and validation declarations require reconciliation. Test each adopted profile independently for round trip, missing or forbidden input, mismatched editions and semantic loss. See BLUE-AMB-720 and BLUE-AMB-721. |

## BLUE-WF-706 Assess an amendment and reissue its affected artifacts

When one reusable response code changes, identify every dependent occurrence and artifact under BLUE-FEAT-775. Verify a synthetic case with three occurrences across two activities sharing one concept. Compare form, annotation, variable, code list, shell and rule results. Distinguish unchanged, stale, regenerated and unresolved artifacts. Publish a new bundle only after the authorized selection and applicable checks reconcile. Verify an older attempt completing late cannot displace the newer current selection. Retain the prior revision under BLUE-NFR-704. Automatic regeneration and the approval policy remain open under BLUE-AMB-721 and BLUE-AMB-722.

## BLUE-WF-707 Prepare observational design for downstream use

An authorized researcher edits a concept-set expression, previews resolved membership for the selected vocabulary release and saves or exchanges the expression. The designer defines index events, observation requirements and rule groups, previews the selected saved cohort version, then assigns cohort roles in a comparative design. An unsaved change prevents handoff from the edited view. Selection of a saved design preserves target, comparator and outcome roles. A failed import leaves the saved version unchanged. Verify independent exchange compatibility and authorization for both design and source before downstream submission. See BLUE-FEAT-776 through BLUE-FEAT-799 and BLUE-AMB-723 through BLUE-AMB-727.
