# Domain and states

| Term | Conceptual type and cardinality | Ownership and invariant |
| --- | --- | --- |
| Effective scope | One current authority context per protected operation, with tenant and applicable study, site and clinical identifiers | Shared policy owns grant, expiry and withdrawal. Location and route are display or operational context. |
| Workspace group, window and task | At most one active group and one active window within that group. A window owns one root task and nested tasks. | Workspace owns activity and closure. Each child stays in its parent's window. Dirty status describes pending work. |
| Placement | One contribution occurrence in a named region. Region has zero or more placements. | Deployment owns policy. Each instance has distinct context and effective options. |
| Form and version | A stable form identity has one or more saved versions within its owning scope. Each has a version label unique within the form. | Form service owns metadata and eligibility. Catalog display is subject to scope. |
| Revision | One complete committed definition with a comparison identity | Version service owns commit. Applied definition is the current editor input. Pending text and recovered work are unsaved candidates. |
| Form item | Typed question or group with one parent and stable identity within a definition | Definition owns ordered pages, sections and items. Repeat designation distinguishes group occurrence from repeated answers. Repeat-instance identity policy is open. |
| Rule, binding and translation | A question may have multiple declared constraints, an optional concept binding, ordered coded choices and at most one label per locale | Form owns declarations. Vocabulary authority owns term meaning. Rule evaluation semantics remain open. |
| Approval and release snapshot | Approval addresses one exact revision. Each successful release resolves one definition and its interpretation dependencies. | Release authority owns dispositions. Snapshot content is immutable under the proposed release policy. |
| Temporal value | Date with declared precision, local wall-clock time or instant | Formatting preserves the value's declared precision and type. |

For the affected task set $A$, a discard prompt is required if $\exists t\in A:\ \mathrm{dirty}(t)$. Unaffected branches retain their state.

```mermaid
stateDiagram-v2
    [*] --> Open
    Open --> PendingDecision: affected work is dirty
    Open --> Closed: affected work is clean
    PendingDecision --> Open: cancel
    PendingDecision --> Closed: confirm discard
    Closed --> [*]
```

```mermaid
stateDiagram-v2
    [*] --> Checking
    Checking --> Unavailable: service unavailable
    Unavailable --> Checking: retry
    Checking --> Initializing: service preparing
    Initializing --> Checking: retry
    Checking --> SignedOut: no valid session
    SignedOut --> Challenge: more proof required
    Challenge --> Challenge: proof rejected
    Challenge --> Authorized: proof accepted
    SignedOut --> Authorized: sign-in accepted
    Checking --> Authorized: existing session confirmed
    Authorized --> Checking: verification required
    Authorized --> SignedOut: sign-out completes
```

```mermaid
stateDiagram-v2
    [*] --> Working
    Working --> Draft: commit valid definition
    Draft --> Draft: save against current revision
    Draft --> Published: approve and release exact revision
    Published --> Withdrawn: disable new selection
    Withdrawn --> Published: authorize republication
    Draft --> Retired: retire inactive version
    Withdrawn --> Retired: retire inactive version
    Inactive --> Retired: retire
    Retired --> Inactive: restore
    Inactive --> Published: authorize publication
```

| Transition | Guard | Outcome |
| --- | --- | --- |
| Close or replace tasks | Affected tasks clean or explicit discard confirmation for the current affected set | Closed task instances are terminal. Cancel retains context and draft state. WORK-FEAT-709. |
| Activate protected context | Confirm current session, required location and action authority | Bind presentation to the resulting scope. Rejected proof and unavailable service remain distinguishable. WORK-FEAT-710 through WORK-FEAT-714. |
| Commit draft | Current edit authority and valid comparison identity or unused successor label | One visible revision. A successor preserves the predecessor. WORK-FEAT-735. |
| Publish or republish | Current release authority, exact approval and successful blocking validation | New selection resolves a frozen snapshot. Historical references continue to resolve their original snapshot. WORK-FEAT-736. |
| Withdraw | Release authority and currently published version | Exclude from new selection while retaining history. |
| Retire or restore | Management authority and inactive or retired state respectively | Retirement blocks normal selection until restoration. Restoration leaves the version inactive. WORK-FEAT-737. |

Release guards are candidate integrity targets under WORK-AMB-709. Abandoning a working candidate creates no committed lifecycle state.

## Clinical service concepts

| Term | Conceptual type and cardinality | Ownership and invariant |
| --- | --- | --- |
| Patient identity | One clinical subject with at least one identifier at registration | Identity stewardship owns registration and consolidation. A survivor represents the reassociated records. |
| Patient identifier | One typed text value with optional location and a preference indicator | Type policy governs format and uniqueness. Location can qualify uniqueness under that policy. |
| Visit | One patient, one start instant, optional stop instant, zero or more encounters | Clinical service owns the period. A stop is at or after the start. The period contains every linked encounter. |
| Encounter | One patient, category and occurrence instant, optional visit, zero or more provider and role assignments | Clinical service owns linkage. A linked visit and encounter share the patient. |
| Observation | One subject, concept and occurrence time, optional encounter and optional containing group | A linked encounter establishes the subject. The concept defines scalar type. Groups have members and no scalar value. Group membership is acyclic. |
| Observation version | Zero or one immediate predecessor per version | Clinical record service owns correction. Structured prior values remain retrievable under historical authority. |
| Terminology concept | One semantic identity with zero or more localized names, allowed answers and reference mappings | Terminology authority owns semantics, preference and retirement. Form binding preserves the selected reference. |
| Account security state | One state per account with a configured lockout window when applicable | Identity service owns transitions. Effective grants bound delegated actions. |
| Inbound message and recipient delivery | One intake identity per queued item. An event can have multiple recipient outcomes. | Exchange service owns processing state. Delivery authority owns recipient outcomes independently. |

```mermaid
stateDiagram-v2
    state "Visit" as Visit {
        [*] --> OpenVisit
        OpenVisit --> ClosedVisit: eligible stop recorded
    }
    state "Observation version" as Observation {
        [*] --> CurrentValue
        CurrentValue --> WithdrawnValue: reasoned withdrawal
        CurrentValue --> SupersededValue: valid correction
    }
    state "Inbound processing" as Intake {
        [*] --> Queued
        Queued --> Processing: claim
        Processing --> Archived: successful processing
        Processing --> ErrorRecorded: parse failure
    }
    state "Deferred event" as Delivery {
        [*] --> Pending
        Pending --> Claimed: worker claim
        Claimed --> Failed: recorded failure
        Failed --> Pending: authorized retry
    }
```

| Transition | Guard | Outcome and terminal interpretation |
| --- | --- | --- |
| Close visit by scheduled policy | Active, nonwithdrawn visit qualifies at execution | Closed visits leave active selection. Repeat execution preserves the existing stop. WORK-FEAT-775. |
| Withdraw encounter and restore it | Steward has current authority and supplies a withdrawal reason | Eligible descendants follow the encounter transition. Independently withdrawn participation stays withdrawn. WORK-FEAT-752. |
| Correct a final structured result | Current authority and different valid value with correction context | Amended successor becomes current. Superseded predecessor remains historical. WORK-FEAT-757 and WORK-FEAT-758. |
| Conclude inbound processing | Authorized worker holds processing claim | Archived and recorded parse failure are outcomes of the attempt. Replay policy remains open. WORK-FEAT-774 and WORK-AMB-719. |
| Retry failed delivery | Authorized request and eligible failed event | Pending state admits a further claim. Recipient completion and deduplication remain subject to deployment policy. WORK-FEAT-777 and WORK-AMB-719. |
