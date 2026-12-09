# Domain and states

| Concept | Shape and cardinality | Custody and invariant |
| --- | --- | --- |
| Tenant, study and site | A tenant has many studies. A study has zero or more sites | Study operations own definitions and site assignments. Child references retain tenant and study context |
| Study release and entry version | A study has many immutable released versions. Each binds its applicable entry, instrument and scheduling definitions | Publication controls effectiveness. Draft changes cannot change existing released material |
| Account and membership | An account may have many memberships. Each links one account to one scoped study with optional site | Identity controls account verification. Enrollment controls participation. At most one active membership per account and study |
| Invitation | One scoped entry credential with validity and redemption state | Enrollment owns redemption. One invitation may have multiple separately identified delivery attempts |
| Consent decision | A person may have many decisions, each bound to one study, one material version and recording instant | Consent owns history. A choice can be accepted, declined or unanswered. Later versions preserve prior decisions |
| Questionnaire revision and assignment | A questionnaire has many revisions. Each assignment belongs to one membership and resolves to one revision | Scheduling owns availability and protocol reference. Distinct occurrences have distinct progress even when they share a revision |
| Submission and receipt | A submission carries a scoped identity, typed answers and event times for one instrument revision. Scheduled submissions bind one assignment | The custodian owns durable receipt. Identical authorized replay preserves the original receipt. Correction cardinality remains open |
| Study participant reference | Study-scoped identity used in response custody | Recruitment linkage requires a separate grant |
| Delivery attempt and connection | A notification has one or more attempts. A membership can have zero or more delegated connections | Delivery owns attempt outcome. Provider grant controls connection visibility |
| Time | Instant, named civil zone, source offset, wall-clock time and date-only value | Maintain event and receipt times independently. Calendar projections do not alter assignment identity |

```mermaid
stateDiagram-v2
  state Enrollment {
    [*] --> Entry
    Entry --> Pending: entry submitted
    Pending --> Active: authoritative confirmation
    Pending --> EntryFailed: definitive failure
    EntryFailed --> Pending: permitted retry
    Active --> Withdrawn: effective decision
    Withdrawn --> [*]
  }
  state ConsentCurrency {
    [*] --> DecisionPending
    DecisionPending --> Current: recorded acceptance
    Current --> AmendmentPending: different effective version
    AmendmentPending --> Current: renewed acceptance
  }
  state Occurrence {
    [*] --> Planned
    Planned --> Available: window opens
    Available --> Started: draft begun
    Available --> Missed: closes without recognized work
    Started --> Missed: closes without recognized work
    Started --> RecordedComplete: authoritative completion
    RecordedComplete --> [*]
    Missed --> [*]
  }
  state Submission {
    [*] --> Draft
    Draft --> Queued: finish locally
    Queued --> TransportAccepted: transport confirms
    Queued --> DurableReceipt: receiver confirms commit
    TransportAccepted --> DurableReceipt: receiver confirms commit
    Queued --> Held: retry blocked by policy
    Held --> Queued: authorized retry
    DurableReceipt --> [*]
  }
```

| Transition or state | Guard and observable result | Terminal scope |
| --- | --- | --- |
| Entry to pending to active | Configured entry rules apply. Account creation alone leaves study activation unresolved | Active membership starts at authoritative confirmation |
| Active to withdrawn | Authorized decision supplies the study and effective time | Ends new work for that membership under the approved policy. Prior records and propagation have independent disposition |
| Current to amendment pending | Compare recorded acceptance with effective material | Policy determines which actions are gated |
| Planned to available | Opening time reached and applicable authority and consent checks pass | Future or separate occurrences retain their own state |
| Started to recorded complete | The progress authority recognizes completion under the receipt reconciliation contract | Ordinary completion is terminal. Correction and reopening need policy |
| Available or started to missed | Closing policy finds no recognized completion or unresolved eligible attempt | Late intake and adjustment require an explicit disposition |
| Queued or transport accepted to durable receipt | Scoped receipt confirms a committed response | Terminal for delivery of that submission. Corrections use a linked identity subject to policy |

For authorized occurrence set $O$, progress totals are $C=|\{o\in O: o\text{ is recorded complete}\}|$ and $M=|\{o\in O: o\text{ is missed}\}|$. Each occurrence contributes at most once and $C+M\leq|O|$. Locally completed and indeterminate submissions have separate status.
