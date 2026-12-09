# Domain and states

## Conceptual model and glossary

| Concept | Ownership and cardinality | Invariant or evidence limit |
| --- | --- | --- |
| Study | Study owner maintains one identity and zero or more persistent minor and major versions. An editable study has one working draft. | Version identity distinguishes a stable snapshot from the moving current view. |
| Study part | Parent design groups zero or more attached parts. | A part releases with its parent. Deeper nesting and reassignment constraints are unverified. |
| Arm, branch, cohort | Study owns planned treatment groups, alternatives and participant groupings. | A planned cohort size requires an associated arm in the documented case. |
| Epoch and design element | Study owns ordered phases and planned elements placed by arm and epoch. | A selected epoch subtype must be compatible with the epoch type. Multiplicity within an intersection is open. |
| Population, intervention, objective, endpoint, eligibility criterion | Study owns population and intervention specifications and zero or more design criteria or measures during drafting. | Endpoint-to-objective associations are within the design. Minimum counts at lock are open under BLUE-AMB-702. |
| Catalogue and package | Steward owns releases of a catalogue. A local extension identifies its base release. A draft has zero or one explicit package per catalogue. | A released snapshot exposes an effective selected package where applicable, including an automatic selection when omitted in the documented case. |
| Reusable definition | Library owns versions of templates, activities and grouping definitions. A study selection may refer to a shared definition. | A study selection and the library’s current revision have distinct identities. Historical dereferencing and retroactive changes are open. |
| Activity instance and request | A released activity may have collection-specific instances. A study may own provisional requests for missing activities. | A request and an approved definition have distinct lifecycle statuses. |
| Visit and schedule assignment | Study owns visits and links activities to visits. One activity can be assigned to several visits. | Timing uses the study unit. Unscheduled visits and non-visits omit scheduled timing. Assignment uniqueness across groups, repetitions and parts remains open. |
| Design artifact | An exchange projection of a selected study version or collection metadata set. | Scope and profile determine what the projection preserves. Version linkage and loss are verified per contract. |

Study records and associations belong to a study boundary. Shared definitions have a library boundary. Tenant, sponsor and blinded attribute enforcement across those boundaries is unresolved under BLUE-AMB-706.

For the observed relative timing cases let \(t(v)\) be the offset of a scheduled visit in the study unit, \(a(v)\) its reference visit and \(\delta_v\) its signed offset from that reference. The global anchor \(g\) has \(t(g)=0\). For an anchored visit, \(t(v)=t(a(v))+\delta_v\). Day 14 plus 3 days resolves to day 17. This relationship models the evidenced examples. Bounds, cycle rejection, conversion and repetition expansion remain open. For distinct valid additions \(A\) and existing removals \(R\) in covered cases, the assignment count changes by \(\lvert A\rvert-\lvert R\rvert\). This counts logical assignments. Counting rules for expanded rows are open under BLUE-AMB-705.

## Study lifecycle

```mermaid
stateDiagram-v2
    [*] --> DraftUnreleased: Create or clone
    DraftUnreleased --> DraftReleased: Create minor snapshot
    DraftReleased --> DraftReleased: Create another minor snapshot
    DraftUnreleased --> Locked: Lock major snapshot
    DraftReleased --> Locked: Lock major snapshot
    Locked --> DraftReleased: Reopen
```

| Operation | Guard | Effect and terminal semantics |
| --- | --- | --- |
| Edit | Editable state and study write authority | Draft changes. Named versions remain historical. |
| Create minor snapshot | Eligible editable parent and authority | Persist a minor version including attached parts. Draft remains editable. |
| Lock | Eligible editable parent and authority | Persist major version and disable edits to the current design. Lock is reversible by reopening. A named snapshot has no edit transition. |
| Reopen | Locked study and authority | Resume editing in a draft. Prior major version remains readable where authorized. |

## Reusable definition and request lifecycles

```mermaid
stateDiagram-v2
    state "Library definition" as Library {
        [*] --> DefinitionDraft
        DefinitionDraft --> Approved: Approve
        Approved --> Retired: Retire
    }
    state "Study request" as Request {
        [*] --> Requested
        Requested --> Submitted: Submit
    }
```

| Transition | Guard | Effect and terminal semantics |
| --- | --- | --- |
| Approve | Valid draft and library write authority | Approved revision becomes available. Attempts to approve outside draft are rejected in covered cases. |
| Retire | Eligible approved definition and library authority | Retired status becomes visible. Restoration and dependent-study policy are open under BLUE-AMB-702. |
| Submit | Eligible unsubmitted request | Request is available for stewardship. Draft edit behavior ends at submission. Later fulfillment transitions are unresolved. |

## Capture, tabulation and observational design vocabulary

| Term | Cardinality and invariant | Ownership and scope |
| --- | --- | --- |
| Scheduled activity occurrence | One logical occurrence links a protocol visit and a versioned activity. A reused activity may have many distinct occurrences. | Study design owns occurrences. The supported exchange profile determines how its encounter construct represents a protocol visit. |
| Biomedical concept | A coded definition that may be referenced by multiple activities. Labels are descriptive. | Definition authority owns the version. Study references resolve by identity and revision. |
| Collection definition | A versioned form definition with zero or more ordered item groups and ordered items. Items may carry a type, units, requiredness and a coded response binding. | Standards library owns the reusable definition. The design handoff binds the chosen revision. |
| Tabulation definition and dataset shell | A tabulation definition specifies variables and their metadata. A shell expresses the same order, types and bindings without participant observations. | Standards steward owns the selected target profile and mapping revision. |
| Projection and finding | Each projection binds one exact input set. Each finding identifies its artifact revision and check or mapping disposition. | A study-scoped output inherits authorization from all contributing references. |
| Concept-set expression | Zero or more coded rows with inclusion or exclusion and two independent relationship expansion settings. Resolved membership is a derived view. | The authorized research scope owns the expression. The vocabulary authority owns the release. An expression revision and a vocabulary release are independent identities. |
| Observational cohort definition | One saved definition can have one index-event criterion, observation requirements before and after it, nested rules and end or censoring criteria. | The research scope owns the reusable rule. Protocol cohorts in BLUE-FEAT-706 and narrative eligibility in BLUE-FEAT-712 retain their study meaning. |
| Comparative design | One target role, one comparator role and zero or more outcome role selections in an editable design. | The research scope owns the design and each saved revision. Execution authority remains source-specific. |

For a requested reference set $R$, the reconciliation report assigns one disposition to each $r \in R$. Each distinct occurrence is accounted for even when several occurrences share one activity and concept. An authored observational endpoint is $b=a+d$, where $a$ is the chosen anchor date and $d$ is its signed day offset. Executed endpoint membership remains open under BLUE-AMB-725.

```mermaid
stateDiagram-v2
  [*] --> Staged
  Staged --> Assessed: findings recorded
  Assessed --> Held: evidence or approval missing
  Assessed --> Current: approval with current inputs
  Current --> Superseded: replaced or invalidated
  Held --> [*]
  Superseded --> [*]
```

| Transition | Guard and result |
| --- | --- |
| Stage | Authorized selection binds the exact design and dependent versions. |
| Assess | Record each applicable check or its skipped reason for the staged artifact. |
| Hold | Required evidence or policy condition is missing. The attempt ends outside the current projection. |
| Publish | Approval policy accepts the assessed candidate and the accepted input selection is still current. |
| Supersede | A replacement or input change ends current status. Retain history under the applicable records policy. |

An observational draft becomes a saved version upon acknowledgment. Editing it opens a modified draft. Previewing an authorized saved revision leaves it unchanged. Readiness for handoff also depends on validity and authority. The receiving system owns execution states and output availability subject to BLUE-AMB-726.
