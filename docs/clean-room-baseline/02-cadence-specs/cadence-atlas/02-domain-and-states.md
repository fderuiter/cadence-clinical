# Domain and states

| Concept | Type, relationship and invariant | Steward |
| --- | --- | --- |
| Tenant | Isolation boundary for all Cadence Atlas entities. Each study has one tenant and one owning organization at a time. Local authority is evaluated in context. | Study administration |
| Site and study group | Distinct scoped references. A study can have zero or more sites and groups. A group is local to its study. Site boundary policy is open. | Study administration |
| Principal, membership and grant | A principal is a human or service. A study role membership is unique by principal, study and role. A grant has subject, operation and target scope. Inheritance, role overlap and group membership affect evaluation. | Security |
| Duty and appointment | Each has a start and an exclusive end. A duty has at most one current assignee. An appointment refers to one participation and one study-local visit definition. An anchor is a policy-selected date or instant. | Operations |
| Candidate and participation | A candidate may have participation in multiple studies. Each participation ties one candidate to one study and owns an ordered recruitment decision chain. Screening answers refer to applicable items. | Recruitment |
| Document, folder and collection | A document has one stable identity, a primary placement and optional collection relationships. Each placement is scoped. Copies acquire independent identity. | Custody |
| Received content, version and rendition | A document can have zero or more received files and versions and at most one current version. A retained version names immutable original content. A rendition is derived from one version in one format. | Custody |
| Classification and expectation | Classification assigns type and applicable trial-file category. An expectation identifies one obligation at a defined scope under a policy. Historical policy applicability is evaluated at the requested cutoff. | Trial records |
| Review and disposition | A review selects one exact version and rule set. Decisions identify actor, outcome and time. Signature evidence is separately bound to an exact record version. | Quality |
| Retention policy and hold | Retention governs eligibility for disposition. A record may have multiple holds. Any applicable active hold defeats eligibility. | Records management |
| Logical operation and attempt | A logical action can have multiple attempts. Status, recorded effects and authorization belong to the scoped operation. | Operations |
| Custody event and inspection copy | Evidence records actor, transition, time and affected versions. A controlled copy has a recipient, selection, manifest and release evidence. | Records management |

```mermaid
stateDiagram-v2
    state "Study participation" as Participation {
        [*] --> Linked
        Linked --> Decided: permitted decision
        Decided --> Decided: permitted successor or correction
    }
    state "Document version" as Version {
        [*] --> Prepared
        Prepared --> Pending: policy requires review
        Prepared --> Eligible: policy allows direct publication
        Pending --> Eligible: approving disposition
        Pending --> Returned: return or reject
        Eligible --> Current: committed publication
        Current --> Superseded: successor published
    }
    state "Document custody" as Custody {
        [*] --> Active
        Active --> Withdrawn: recoverable withdrawal
        Withdrawn --> Active: authorized recovery
        Withdrawn --> Disposed: retention completed and holds cleared
        Disposed --> [*]
    }
```

| Transition | Guard and result |
| --- | --- |
| Study initialization and state change | Effective study policy supplies initial state, allowed successor edges and terminal states. Invalid transitions preserve the current state. |
| Recruitment decision and correction | Expected prior decision, valid edge and any required reason. Append the new decision with the previous decision retained. Deployment policy defines terminal decisions and permitted correction authority. |
| Version review and publication | A returned version leaves its review instance with a recorded disposition. A new submission follows the effective policy. A superseded version remains historically retrievable while retained. Restoring it creates a successor with its own identity. |
| Custody disposition | At commit, the withdrawn record satisfies retention and has no effective hold. Disposed is terminal for content recovery. Protected evidence follows its own retention policy. |
| Deferred operation | Acceptance precedes processing. Retryable failure may lead to another attempt. Completion, terminal rejection, cancellation and exhausted failure are terminal for that logical operation. |
