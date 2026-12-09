# Domain and states

| Concept | Relationships and invariants | Owner and authority |
| --- | --- | --- |
| Tenant, study, site and unit | Tenant owns studies. A site assignment binds a study site within its tenant. A laboratory unit adds an operational scope and may supply a policy override. | Platform scope decision pending. Lens binds each protected record to its governing scope. |
| Participant, clinical subject, requester | A participant is a study enrollment identity. A clinical subject is the person associated with a clinical order. A requester orders care or research services. Any association between clinical and study identities needs explicit authority. | Identity steward controls linkage. Participants and subjects are separate identifiers with different scopes. |
| Imaging session and DICOM study | A session is a Lens custody record for an acquisition. A DICOM study identifies the standard imaging hierarchy. A scoped study contains series. Each series contains instances. An instance may contain multiple frames. | Imaging steward owns custody and resolves identifiers within the approved namespace. |
| Candidate and committed version | A candidate has receipt and routing evidence and may be unresolved. A committed version binds approved identity and inventory. A share grants access to a version within approved policy while ownership stays with the original scope. | Imaging intake reviewer and steward. |
| Measurement and report | A measurement refers to a frame or applicable image geometry with a calibration context. An issued output identifies its measurement versions and references. | Reviewer and authorized publisher. |
| Order, accession, specimen and test | An order groups requested tests and specimens. An accession distinguishes a registration within a namespace. A specimen can have derivative children. Each test execution references its specimen and the applicable test definition. | Laboratory unit and intake authority. |
| Result, review and issuance | Each result version belongs to one execution. Decisions refer to specific versions under a policy. One publication has one or more result versions. A correction has a predecessor and a reason. | Laboratory bench, reviewers and publisher with distinct authority as specified. |
| Observation and stream | One capture source under one active participant binding produces typed observations. Event time, device source identity, receiver time and upload milestones retain distinct meanings. | Participant and authorized source for capture. Steward for processing and access. |
| Job, attempt and acknowledgement | A job has one or more scoped attempts. An attempt can contain item dispositions. Acceptance, commit, publication and receiver confirmation each require their own evidence. | Integration operator and admitted counterpart. |
| Hold, grant and audit evidence | Holds protect designated record versions. Grants bind principals, operations and scope. Audit evidence identifies actor, action, version and observed outcome. | Data integrity, privacy and access owners. |

```mermaid
stateDiagram-v2
  state "Imaging candidate" as Imaging {
    [*] --> Receiving
    Receiving --> Staged
    Staged --> Unresolved
    Unresolved --> Staged
    Staged --> Committed
    Staged --> Discarded
    Committed --> [*]
    Discarded --> [*]
  }
  state "Laboratory version" as Lab {
    [*] --> Captured
    Captured --> PendingReview
    PendingReview --> PendingReview: eligible intermediate approval
    PendingReview --> Verified
    PendingReview --> Returned
    Captured --> Verified: authorized automatic policy
    Verified --> Issued
    Issued --> Superseded: successor issue committed
    Returned --> [*]
    Superseded --> [*]
  }
  state "Delivery attempt" as Delivery {
    [*] --> Pending
    Pending --> InProgress
    InProgress --> Confirmed
    InProgress --> Rejected
    InProgress --> Uncertain
    Uncertain --> Confirmed
    Uncertain --> Rejected
    Confirmed --> [*]
    Rejected --> [*]
  }
```

| Transition | Guard and effect | Terminal meaning |
| --- | --- | --- |
| Receiving to Staged to Committed | Receipt complete, authority and placement resolved, current inventory policy satisfied. Conflicts retain recoverable evidence. LENS-FEAT-703 through LENS-FEAT-706. | Committed candidate becomes versioned inventory. Discarded candidate exits active staging. |
| Captured to PendingReview or Verified | Effective policy determines steps. Check completeness, current version, hold, attribution and authority. LENS-FEAT-731 through LENS-FEAT-734. | Returned version preserves history and permits separately attributable work. |
| Verified to Issued to Superseded | Issue only an eligible version. Draft correction leaves current issue available. Supersession follows authorized publication. LENS-FEAT-735 and LENS-FEAT-736. | Superseded version remains controlled historical evidence. |
| Pending to InProgress to a delivery outcome | Start with current authority. Confirmation requires acknowledgement at the documented boundary. Unknown completion remains reconcilable. LENS-FEAT-740, LENS-FEAT-745 and LENS-FEAT-755. | Confirmed and rejected describe this attempt and boundary. Partial batches retain per-item states. |

For a measured boundary with a declared half-open time selection, membership is $t_{start} \leq t < t_{end}$ on the approved time basis. LENS-AMB-709 keeps adoption open. For a laboratory derivative with compatible quantity units, the remaining amount after partition is $q_{remaining}=q_{available}-q_{derived}$ and a negative remainder is invalid. Owner approval of conversion and precision rules is pending under LENS-AMB-706.
