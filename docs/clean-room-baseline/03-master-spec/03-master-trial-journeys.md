# Master trial journeys

The sequence uses synthetic study Study A, sites East and West, participant reference P-01 and initial and amended design releases. These are illustrative coordination points. Each local workflow retains its own acceptance boundary. The gates below are binding for the flagship journey. Additional exchange profiles require approval before automated handoff.

| Phase and initiating actor | Local workflow and handoff evidence | Failure outcome and pending decision |
| --- | --- | --- |
| Design and amendment by protocol author and reviewer | Blueprint releases a version, pins dependencies and derives schedule and capture/tabulation metadata. A qualified exchange identifies the release and profile for Core registration and any downstream adoption. | A stale or invalid draft does not supply a new release. Hold downstream adoption for missing mappings, loss or unsupported profile. Earlier capture keeps its original binding. BLUE-WF-701 through BLUE-WF-706, CORE-WF-701, PLAT-AMB-705 |
| Setup by study operations and statistician | Cadence Atlas establishes scoped duties and visit operations. Folio binds eligible capture definitions. Workspace can release its own form definition. Beacon activates a participant-facing release. Allocate qualifies and activates its own approved design. | Invalid configuration or approval blocks its own activation. A successful release in one module supplies no readiness evidence for the others. The deployment owner needs a version and readiness coordination policy. ATLA-WF-701, ATLA-WF-703, FOLI-WF-701, WORK-WF-707, BEAC-WF-701, ALLO-WF-701, ALLO-AMB-701 |
| Recruitment, consent and admission by site staff and participant | Cadence Atlas records a recruitment decision. Beacon records version-linked consent and membership confirmation. Folio creates enrollment-linked capture. Allocate admits eligible scoped enrollment and commits one assignment under an effective design. | Account creation may succeed while membership remains pending. Reconcile uncertain assignment before new intent. Withhold treatment under blinded policy. Check admission against the exact-version gate below before any local enrollment or assignment effect. ATLA-WF-702, BEAC-WF-702, BEAC-WF-703, FOLI-WF-701, ALLO-WF-702, ALLO-WF-703, ALLO-AMB-703 |
| Conduct by investigator, participant and source operators | Folio captures against a pinned definition, resolves discrepancies and attests/protects eligible records. Workspace records care and corrections. Beacon schedules assignments and records responses through the custody boundary. Lens stages imaging, issues laboratory results and reconciles device observations. | A disconnected operation may be pending or indeterminate. Check current scope and prior outcome before replay. A staging receipt or transport acknowledgement supplies no clinical issuance evidence. Source associations, mapping and supported replay windows need qualification. FOLI-WF-702 through FOLI-WF-706, WORK-WF-709 through WORK-WF-711, BEAC-WF-704 through BEAC-WF-707, LENS-WF-701 through LENS-WF-706, PLAT-WF-701 |
| Monitoring and quality review by monitor and quality owner | Use authorized inputs at a declared cutoff for Assure evaluation. Preserve revised results alongside predecessors. Use separate quality work for approved investigation, effectiveness review or assurance disposition. Cadence Atlas evaluates expected artifacts at a cutoff. | Missing, sparse or otherwise unassessable inputs require explicit disposition. Hold unsupported severity claims or release decisions based on incomplete or disputed evidence. Input mappings and threshold boundaries need approval. ASSU-WF-701, ASSU-WF-702, ASSU-WF-706, ASSU-WF-708, ASSU-WF-709, ASSU-AMB-701, ASSU-AMB-702, ATLA-WF-707 |
| Safety review by investigator and safety operations | Safety staff maintain a scoped Vigil report and prepare a local artifact under the selected terminology and message profile. When the study invokes emergency disclosure, Allocate exercises study policy and records restricted evidence under the platform disclosure contract. | Reject invalid content at the applicable validation boundary. Local artifact creation leaves delivery or acknowledgement unconfirmed. Intake linkage, reportability clocks, escalation and receiver operation require a separately qualified procedure. Denied emergency requests disclose zero treatment information. VIGI-WF-701 through VIGI-WF-703, VIGI-AMB-716, VIGI-ADR-702, ALLO-WF-704, PLAT-WF-702 |
| Closeout by investigator, sponsor quality and records staff | Reconcile capture, queries, attestation and authorized copies. Produce the applicable monitoring and release dispositions. Cadence Atlas identifies version and completeness evidence and prepares authorized inspection copies. Allocate handles local closure and retained history. | Open discrepancies, incomplete custody or uncertain delivery retain their original disposition. The joint closeout gate below governs database lock and final inspection filing. FOLI-WF-702, FOLI-WF-703, FOLI-WF-705, ASSU-WF-710, ATLA-WF-707, ATLA-WF-708, ALLO-WF-705 |
| Retention and disposition by custodians | Recover versions and attributable audit, apply approved retention and holds, retrieve authorized copies and record permitted disposition. Beacon propagates withdrawal to custody and scheduling under approved policy. | Active applicable hold blocks disposition. Unresolved withdrawal propagation stays visible. Restore and reconcile before certifying completeness. Cross-custodian hold propagation and jurisdictional precedence require approval. ATLA-WF-709, ALLO-WF-705, BEAC-WF-707, PLAT-AMB-703, PLAT-NFR-702, PLAT-NFR-703 |

```mermaid
sequenceDiagram
  participant D as Design authority
  participant O as Study operations
  participant C as Capture custodian
  participant Q as Oversight
  participant R as Records custodian
  D->>O: Exact released design under admitted profile
  O->>C: Approved activation and scoped enrollment references
  alt Binding and current authority confirmed
    C->>C: Record acceptance against pinned definition
    C->>Q: Authorized evidence selection for declared cutoff
    Q->>R: Approved review artifact for filing
  else Binding missing or acknowledgement uncertain
    C-->>O: Denied, pending or indeterminate as applicable
    O->>C: Reconcile prior status before retry
  end
```

```gherkin
Scenario: A recorded response survives a lost acknowledgement
  Given P-01 has authority for the assigned instrument revision in Study A
  And the authorized custodian committed the response before acknowledgement was lost
  When the participant repeats the same scoped submission with unchanged intent and current authority
  Then the custodian returns the original durable receipt
  And the committed response count for the submission identity remains one

Scenario: A blinded site operator attempts a restricted retry
  Given an allocation decision for Study A exists
  And the operator is blinded and has no authorized emergency disclosure
  When the operator queries the outcome after a lost reply
  Then the view exposes zero treatment identifiers or treatment-bearing attributes
  And the query creates zero additional assignments
```

The response case exercises BEAC-WF-705. The allocation case exercises ALLO-WF-703, ALLO-WF-704 and PLAT-FEAT-704.

## Exact-version activation, admission and closeout gates

1. Blueprint publishes an approved immutable protocol revision and declared effective instant. Cadence Atlas greenlights an existing authoritative site for that exact revision after approval and records effective Delegation of Authority by actor, duty, site and validity interval. Mere registration or an earlier greenlight confers no activation.
2. Beacon binds participant membership and active consent to the same tenant, sponsor, study, site, participant and applicable protocol and consent releases. At the effective boundary, withdrawal supersedes prior consent. A changed release requires newly valid consent when the approved release specifies it. Missing, stale, inaccessible or inconsistent evidence blocks the new effect.
3. At enrollment, capture acceptance or allocation commitment, Folio and Allocate shall verify that binding, current greenlight, effective duty for the actor or approved service grant, and applicable eligibility. Resolve the participant via an authorized scoped crosswalk. Check exact versions again at commit. When a pending write races revocation, release or withdrawal, current authoritative state at commit decides. Preserve earlier accepted records and reconcile prior receipts under current disclosure authority. See ATLA-WF-701, BEAC-WF-702, BEAC-WF-703, BEAC-WF-707, FOLI-WF-701 and ALLO-WF-702.
4. For joint closeout, Folio freezes a candidate with exact data, edit-check and discrepancy revisions and SDV status. A high-risk edit-check failure, open lock-critical discrepancy, missing required SDV, invalidated SDV or pending exception blocks lock. Only a scoped sponsor quality approver independent of the requester may approve a policy-permitted noncritical exception, with signed reason, expiry and exact candidate digest. No exception can waive the listed critical blockers. Assure binds a lock-readiness disposition to the exact Folio candidate and in-scope monitoring evidence. Folio locks only that candidate after a current accepted disposition. Cadence Atlas files an immutable inspection copy after matching the executed lock and disposition, including the exact data manifest, rule policy and run, discrepancy decisions, SDV evidence, exception and audit digests. A correction invalidates any pending earlier disposition and requires a new review. See FOLI-FEAT-740, FOLI-FEAT-743, FOLI-FEAT-745, ASSU-WF-710 and ATLA-WF-708.

```gherkin
Scenario: Stale protocol cannot activate
  Given East has a greenlight for revision 8 and revision 9 is effective
  When Folio or Allocate evaluates admission using revision 8
  Then the request is blocked and neither enrollment nor assignment is committed

Scenario: Revoked duty blocks queued work
  Given an East operator is revoked before queued acceptance commits
  When the queued write rechecks its duty
  Then the write is denied and the earlier participant records remain intact

Scenario: Cross-site binding denied
  Given an East participant reference is presented under West site authority
  When Beacon or a downstream caller resolves the reference
  Then no membership, consent, enrollment or assignment is linked or disclosed

Scenario: Withdrawal wins over offline work
  Given a consent withdrawal became effective while an offline draft was retained
  When the participant reconnects and submits the pre-withdrawal draft
  Then no new accepted response or capture record commits and prior accepted history is preserved

Scenario: Correction invalidates lock readiness
  Given Assure accepted a candidate whose required SDV is then invalidated by a correction
  When Folio requests lock and Cadence Atlas checks filing eligibility
  Then neither lock nor final filing succeeds until the new candidate is verified and approved
```
