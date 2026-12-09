# Workflows and contracts

| ID | Trigger and flow | Consistency and compensation | Completion evidence |
| --- | --- | --- | --- |
| LENS-WF-701 | Imaging receipt, grouping, routing, optional de-identification, review, commit. LENS-FEAT-701 through LENS-FEAT-709. | A staged receipt stays outside ordinary archive reads. Isolate failed transformations and correlate authorized recovery. Archive commitment checks the current candidate version and destination. | Receipt disposition per object, commit reference per candidate and reconciliation for unresolved outcomes. |
| LENS-WF-702 | Select source and study, retrieve initial frame, review asynchronous series, measure, produce and optionally store an output. LENS-FEAT-710 through LENS-FEAT-717. | A delayed response can only apply to its original authorized review selection. Persisted report references bind to source images and measurements. | Series readiness and store outcomes are separate. A timeout leaves store outcome unknown until reconciled. |
| LENS-WF-703 | Select instances, prepare a transfer, authorize the destination, dispatch, reconcile. LENS-FEAT-719 through LENS-FEAT-721. | Recheck selection at delivery. Preserve per-item progress after interruption. Cancel undispatched eligible work and preserve any prior delivery evidence. | Compare authorized manifest to delivered identities and checksums. Record exact partial or uncertain disposition. |
| LENS-WF-704 | Register order, accept specimen, assign work, capture typed result, review, sign where required, issue and deliver. LENS-FEAT-722 through LENS-FEAT-737. | A current version and effective policy determine eligibility. Concurrent releases compete against the same version guard. A correction supersedes only after publication. | Current and prior version history, verification and signature evidence, artifact status and dispatch evidence. |
| LENS-WF-705 | Receive or read clinical resources, map results, send, evaluate acknowledgements, replay selected versions. LENS-FEAT-723 and LENS-FEAT-738 through LENS-FEAT-741. | Enforce the profile's atomic or partial boundary. Retain a stable exchange identity under the accepted profile. Reconcile possible remote commits before resending. | Match request and response entries, identify loss, and record explicit rejection versus uncertain completion. |
| LENS-WF-706 | Bind enrollment, capture, wait for eligible connectivity, submit, retrieve, normalize and select, publish dataset. LENS-FEAT-742 through LENS-FEAT-749. | Preserve pending state and attribution across interruptions within the approved policy. Exclude incomplete inputs from complete results. Reconcile capture, sender and receiver independently. | Report sender status, verified intake where available, and dataset manifest with completeness disposition. |

```mermaid
sequenceDiagram
  actor Sender
  participant Lens
  participant Peer as Authorized receiver
  Sender->>Lens: Submit version and scoped operation identity
  Lens->>Lens: Check authority, version and prior outcome
  Lens-->>Sender: Accepted or prior disposition
  Lens->>Peer: Dispatch the selected version
  alt Profile acknowledgement available
    Peer-->>Lens: Transaction and item evidence
    Lens-->>Sender: Reconciled disposition
  else Deadline exceeded
    Lens-->>Sender: Completion uncertain
    Lens->>Peer: Scoped reconciliation
  end
```

| Interaction | Contract and verification |
| --- | --- |
| Read and search | Authorize before materializing records, counts, inclusions or previews. Supported filters are allowlisted by profile. Pin order and deterministic tie-break rules per surface. A page must honor the effective maximum. Define whether change intervening between pages invalidates the page token or follows documented traversal semantics under LENS-AMB-710. Verify ties, change, empty matches and denied scope. |
| Mutations and jobs | Scope the operation identity to actor or admitted service, tenant, interaction and target. Retries with equivalent intent reuse the known outcome. Reject different intent with the same key. Retain per-item authorized outcomes for partial operations. Verify lost responses, concurrent submissions and restart at commitment boundaries. |
| Events and notices | Use stable event identity and record version to detect duplicates and stale effects. Consumers evaluate current scope at action and disclosure. An event can be delivered more than once under the proposed contract. Delivery order, replay window and cutoff remain open under LENS-AMB-718. |
| DICOM | Declare enabled Storage, Query/Retrieve and Structured Report profile coverage, objects, transfer representations and confidentiality policy. Native retrieval routes remain distinct. DICOMweb query, retrieve and store require deployment conformance evidence before enablement. |
| Clinical exchange | FHIR R4 and R5 have distinct evidence and profile candidates. HL7 v2.5.1 result messaging is a separate candidate. Pin versions, terminology, units, status mapping, transaction semantics and scopes independently. Compare clinically meaningful values, relationships and units across a round trip. |
| Telemetry datasets | Declare schema and export versions, types, required values, unit bindings, source association, timestamp basis, endpoint rules and permitted conversions. Verify with an independent reader, missing inputs, schema changes and repeated retrieval. |
| Timeouts and service objectives | Label deadline expiry separately from definitive remote rejection. Owners still need to select limits, polling and retry windows for deferred work and bulk exchange under LENS-AMB-711. Interactive metadata and recovery defaults are in LENS-NFR-705 through LENS-NFR-707. |

For a fixed authorized transfer manifest $M$ and verified delivery $D$, completeness requires $D=M$ by identity and digest. Interpret the equality only after evaluating current scope and reporting any allowed selection change. Verify no complete disposition when any selected item is missing or its digest differs.
