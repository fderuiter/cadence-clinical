# Workflows and contracts

## WORK-WF-701 Switch clinical context

WORK-FEAT-707 through WORK-FEAT-710. Local dirty guards are observed. Coordinated service handoff is a Cadence safety target.

```mermaid
sequenceDiagram
    actor User
    participant Workspace
    participant Tasks
    participant Clinical
    User->>Workspace: Select patient B
    Workspace->>Tasks: Identify affected work
    Tasks-->>Workspace: Return dirty task state
    Workspace-->>User: Ask whether to discard
    alt Cancel
        User->>Workspace: Cancel
        Workspace-->>User: Preserve patient A and affected work
    else Confirm
        User->>Workspace: Confirm once
        Workspace->>Tasks: Close confirmed affected work
        Workspace->>Clinical: Request authorized patient B
        Clinical-->>Workspace: Delayed response for A
        Workspace-->>User: Show only B loading, unavailable or authorized data
    end
```

Verify browser back, direct navigation, unavailable destination and a late response across two contributions. The context also governs action targets. An in-flight write remains attributable to its original authorized clinical target. Repeating confirmation causes zero additional closes or submissions. If dirty state changes before confirmation is accepted, reevaluate the affected set.

## WORK-WF-702 Resolve an admitted contribution

WORK-FEAT-701 through WORK-FEAT-706. Resolve declarations in supplied precedence order and share one pending attempt per effective binding. On failure every waiter receives the failed outcome. A later request may try again. Evaluate eligibility before mounting. Recheck placement identity and authority on completion. Repeated detach has no additional effect. No automatic backoff, delivery guarantee or terminal timeout has been established. Production admission and compatibility are open in WORK-AMB-706.

## WORK-WF-703 Renew authority and reconcile status

WORK-FEAT-711 through WORK-FEAT-715. Distinguish denied authority from unavailable verification. Apply revocation to protected views and caches, including open windows under the shared policy. Unknown authority blocks protected commands until verified. On connection loss, preserve an unresolved operation as unconfirmed. The clinical service alone determines commitment. Scope, lookup and retry policy for clinical operations remain open. Test timeout, lock, explicit logout and role withdrawal across tabs.

## WORK-WF-704 Apply, validate and preview

WORK-FEAT-718 through WORK-FEAT-733. Identify the candidate and applied revisions independently. Validate syntax and structure before dependency checks. A failed apply preserves the previous definition. Diagnostics carry category, severity, affected item or location where available, and a privacy-safe correlation reference. A late result cannot certify another revision. Closing preview ends all synthetic answer state with zero clinical writes. Exercise invalid input and keyboard correction. A proposed rule-profile test adds two repeat rows with amounts 2 and 3 in the same declared unit and expects $2+3=5$. Removing the second row yields 2. Test repeated identity, missing values, cycles and stale responses under the profile selected in WORK-AMB-707.

## WORK-WF-705 List versions and resolve terms

WORK-FEAT-731, WORK-FEAT-732 and WORK-FEAT-734. Scope results before filtering, counts or paging. The proposed catalog order uses form label, version label and stable identity as successive keys. Bind continuation to the filters and authorization context. Invalid continuations restart at the first page. Term lookup distinguishes empty, ambiguous and unavailable results and resolves the selected vocabulary, code and release when available. Five seconds is a proposed lookup timeout pending owner confirmation. Retry an unavailable dependency only against the intended revision.

## WORK-WF-706 Commit or create a successor

WORK-FEAT-735. The candidate service contract makes each acknowledged revision visible as a complete unit.

```mermaid
sequenceDiagram
    actor Author
    participant Workspace
    participant Versions
    Author->>Workspace: Save revision with expected state and operation identity
    Workspace->>Versions: Commit definition and metadata
    alt Committed
        Versions-->>Workspace: Stable revision receipt
        Workspace-->>Author: Report committed revision
    else Conflict or failure
        Versions-->>Workspace: Conflict or unresolved status
        Workspace-->>Author: Retain working edits and report outcome
    end
```

For identical intent and operation identity, return the recorded outcome. Reject reuse of the identity with different intent. Resolve a missing receipt by operation identity before retry. Keep staged content inaccessible until reconciliation. A race between two edits against one comparison identity yields at most one successful update.

## WORK-WF-707 Control release and distribution

WORK-FEAT-736 through WORK-FEAT-738. Validate authority, expected state, exact approval and blocking checks before changing eligibility. Bind the frozen definition, dependencies, transition and attribution to one authoritative outcome. A stale approval leaves eligibility unchanged. Withdrawal preserves exact historical retrieval. Under an approved distribution contract, emit transitions after commit with stable event identity, at-least-once delivery and monotonic sequence per version. A consumer deduplicates, reconciles sequence gaps from authoritative state and rechecks scope on replay. Replay cannot reactivate withdrawn content. Delivery channels and service objectives remain open under WORK-AMB-712.

## WORK-WF-708 Exchange a definition

WORK-FEAT-722 and WORK-FEAT-723. Exchange a single authorized definition per operation. Reject unsupported, unauthorized and invalid incoming candidates as a unit. Return item-level diagnostics for unsupported constructs and report loss before acceptance. Export the exact authorized snapshot and identify its version and profile. No bulk limits, webhook guarantees or scheduled transfer policy have been established.

| Proposed overlay | Meaning to preserve | Independent round-trip exercise |
| --- | --- | --- |
| CDISC CDASH and ODM | Collection intent, units, form versions, repeating groups and controlled choices | Compare nested structure, order, identifiers, references, units and terminology versions. |
| FHIR R4 Questionnaire and QuestionnaireResponse | Typed items, linkage, distinctions between repeated groups and answers, version-bound response interpretation | Exercise missing inputs, dependencies, conditional rules, calculations and supported extensions. |
| USDM | Study design identifiers and authorized workflow handoff | Pin an agreed mapping before claiming support. Verify linked study and activity identity across revisions. |

Pin the profile, vocabulary release and allowed extensions before enabling production exchange. Test version mismatch, missing required values, invalid codes and denied scope. Require zero silent clinically meaningful differences. Bulk and rendering objectives depend on workload decisions in WORK-AMB-714.

## WORK-WF-709 Resolve identity and record care

This workflow applies to admitted clinical interactions. Use the current effective scope and selected patient throughout. Reconcile the clinical result under WORK-FEAT-715 before retry when a response is lost. The handoff to an encounter category declared under WORK-FEAT-733 requires the current eligible clinical category.

[OBSERVED] Identity lookup, encounter validation, and typed result assertions support the individual steps in WORK-FEAT-741, WORK-FEAT-743, WORK-FEAT-746, WORK-FEAT-747 and WORK-FEAT-753 through WORK-FEAT-756.

An authorized recorder searches by a configured identifier or name. If multiple candidates share the identifier, the recorder resolves the identity before submitting an encounter. The encounter carries the selected patient, declared type and occurrence time, and optionally a visit. If explicit linkage fails the subject or period check, the recorder corrects the input before attempting the encounter write again. When recording results separately, use the confirmed encounter reference and validate the datatype and applicable bounds. A result failure leaves the encounter available for reconciliation. The evidence establishes individual service outcomes. Atomic submission of the entire sequence and automatic compensation across calls remain unverified.

## WORK-WF-710 Consolidate and correct with restricted visibility

[OBSERVED] Consolidation, reassociation, correction and history assertions support WORK-FEAT-745 and WORK-FEAT-756 through WORK-FEAT-760. [RECOMMENDED STANDARD] Run the combined sequence as an integrity and access verification scenario.

```mermaid
sequenceDiagram
  actor Steward
  participant Identity as Identity service
  participant Clinical as Clinical record service
  actor Restricted as Restricted caller
  Steward->>Identity: Search for synthetic duplicate identifiers
  Identity-->>Steward: Candidate identities under matching policy
  Steward->>Identity: Confirm survivor and duplicate
  Identity-->>Steward: Consolidation outcome
  Steward->>Clinical: Verify encounters and amend a final structured result
  Clinical-->>Steward: Amended result referencing the predecessor
  Steward->>Clinical: Retrieve current result and history
  Clinical-->>Steward: Current result and predecessor chain
  Restricted->>Clinical: Request protected records, counts and history
  Clinical-->>Restricted: Outcome under each interaction's access policy
```

Seed two identities with an identifier shared under a policy allowing reuse, visits with multiple encounters, and a grouped observation containing a final structured result. Repeat identity creation under a uniqueness policy that rejects reuse within the same scope. After consolidation, verify the survivor is the subject of reassociated encounters and linked observations. After correction, verify the encounter reference, subgroup membership, original value, successor value and correction reason. Under the proposed access verification target, test the same requests as a restricted caller and require zero restricted records and counts. Denial versus filtering remains interaction-specific under WORK-AMB-716. On an ambiguous write outcome, reconcile the survivor, encounter references and version chain before deciding whether to retry. Merge reversal, concurrent amendments and repeat submission guarantees require separate evidence.

## WORK-WF-711 Process a message and recover deferred delivery

[OBSERVED] Queue, archive, error, delivery status and retry assertions support WORK-FEAT-773, WORK-FEAT-774, WORK-FEAT-776 and WORK-FEAT-777.

Queue receipt gives a reference for reconciliation. Processing may reach archive or error. A competing attempt on an entry marked as processing is rejected. Event delivery is a separate interaction with recipient-specific state and retry behavior. Pending events can be claimed for processing. Failed events can return to pending on a permitted retry. Verify committed change and event behavior separately from recipient completion, including rollback and failure after a recipient acts but before delivery status is recorded. Recovery after partial writes, retention, acknowledgement, replay deduplication and ordering remain open under WORK-AMB-719. Scheduled visit closure is a separate policy-driven operation under WORK-FEAT-775. Test a repeat execution against a previously closed visit and verify its existing stop time.

## Clinical service interaction contracts and limits

| Interaction | Inputs and outcomes | Consistency and operating limits |
| --- | --- | --- |
| Patient and clinical queries | Accept supported identifiers, name criteria, clinical relationship filters, and explicit withdrawal inclusion where exposed. Observation lists and counts use equivalent data filters under WORK-FEAT-760. | Sorting and pagination apply to the list. Verify count parity with the same authority and immutable test data. Stable ordering during concurrent writes, cursor semantics, page limits and endpoint defaults remain open. |
| Clinical changes | Refer to selected patient, encounter or version and supply required values and reasons. Return the resulting record or a validation or access failure at the relevant boundary. | Review authoritative state after timeout. Treat client retry, bulk commit scope, compensation and version conflicts as open until verified. Structured correction creates a version reference. Transport contract versioning is separate. |
| Terminology queries | Supply language context, retirement option where supported, or source and code. Single mapping lookup reports ambiguity when eligible matches conflict. | Record vocabulary and release before exchange. No profile conversion or round-trip contract was established. |
| Inbound exchange | Submit a supported clinical message to the configured intake. Queue identity, parsing outcome and transport acknowledgement represent separate concerns. | Pin the legacy messaging edition, message types, mapping, item errors, acknowledgement conditions and retry policy before offering a deployed contract. Verify valid, invalid, duplicate and unsupported-version cases. FHIR exchange and general clinical bulk export remain deployment gaps under WORK-AMB-711. |
| Deferred delivery | Deliver qualifying events to configured recipients with independent outcome tracking. | Verify transaction coupling, recipient authority, attempt limits, replay and ordering per event and recipient. Verify privacy on retained failures and cleanup. |

[RECOMMENDED STANDARD] Use WORK-NFR-706 and WORK-NFR-704 for proposed recovery, availability and synchronous latency objectives. For synchronous timeouts and deferred completion, pin limits per deployed boundary after workload and dependency review. No deferred SLA or measured throughput was established.
