# Workflows and contracts

Deferred budgets and the deadlines below are verification proposals where no production guarantee has been established.

| Workflow | Trigger and contract | Timeout, recovery and verification |
| --- | --- | --- |
| BEAC-WF-701 Publish content | An authorized activation identifies one effective release for a study. Readers bind returned content to that release | If activation is uncertain, expose pending and retry using the same release identity. Verify one effective release and no mix of draft and released content |
| BEAC-WF-702 Enroll and assign | Evaluate configured screening, invitation and consent. Bind authorized membership confirmation and reference before producing assigned work | Preserve separately successful account creation during a membership timeout. Query the scoped outcome before replay. Verify two simultaneous invitation redemptions yield at most one accepted enrollment |
| BEAC-WF-703 Apply consent amendment | Compare consent history with effective study material and preserve earlier decisions | If the version changes before commitment, reject the stale assent, retain history and require accessible review and confirmation of the effective release under BEAC-AMB-701. Verify activity reads, opening, resume and submission before and after acceptance |
| BEAC-WF-704 Schedule and reconcile | Resolve the approved assignment authority. Distinguish fresh, empty, stale and unavailable outcomes. Reconcile reminders after offset changes without changing task identity | Verify both DST transitions, midnight overlap, cached age and successful empty refresh. Apply the authoritative time and reminder rules below under BEAC-AMB-702 |
| BEAC-WF-705 Submit, retry and report | Capture under pinned instrument revision. Recheck authority before replay. Track local completion, transport and durable receipt independently | At 10 seconds without acknowledgement in the synthetic exercise, classify the outcome as indeterminate. Check scoped status or replay under the same identity. Verify concurrent identical and conflicting replays under BEAC-AMB-703 |
| BEAC-WF-706 Dispatch communications | Evaluate invitation or assignment validity and audience authorization before requesting an attempt | A missing delivery outcome remains unknown. Automatic replay reuses attempt identity. Authorized resend creates a distinct attempt. Recipient delivery SLA is open under BEAC-AMB-712 |
| BEAC-WF-707 Apply withdrawal | Record an effective decision and propagate by membership and withdrawal identity to custody, scheduling and delivery | Report outstanding propagation to authorized staff and retry the same operation. Recheck authority on offline return. Verify prior records, pending response disposition and cancellation under BEAC-AMB-704 |

```mermaid
sequenceDiagram
  actor P as Participant
  participant B as Beacon
  participant M as Membership authority
  participant R as Response custodian
  P->>B: Enroll with study entry context
  B->>M: Request scoped confirmation
  M-->>B: Membership and assignment reference
  B-->>P: Authorized assigned work
  P->>B: Complete assigned questionnaire
  B->>R: Submit under scoped identity
  Note over R: Commit response and receipt
  B->>R: Check or replay after missing receipt
  R-->>B: Original durable receipt
  B-->>P: Recorded progress after reconciliation
```

For the required half-open window $[a,b)$ and local civil day $[d_0,d_1)$, show an assignment when $a<d_1$ and $d_0<b$. Derive day endpoints in the display zone, including 23-hour and 25-hour days. The authoritative schedule uses the named site zone and pinned recurrence policy. Eligibility ends at the exact closing instant.

| Interaction | Inputs, output and consistency |
| --- | --- |
| Released content and assignments | Filter by study, authorized membership and requested interval as applicable. Order assignment results by opening instant then stable assignment identity. Report effective release and instrument revision. Reject unsupported versions with scoped errors |
| Roster, consent and response reads | Authorize scope before filters, counts and pagination. Proposed order is stable roster reference, descending decision instant plus record reference, or occurrence plus receipt identity, respectively. If paged, bind continuation to authorized query and snapshot. Verify zero omissions and duplicates on unchanged data |
| Roster import | Bind each batch to one authorized site and validate entry shape and duplicate identity. Mixed batch disposition and retry outcome depend on BEAC-ADR-703 |
| Submission and correction | Validate scoped membership, assignment, pinned instrument, typed values and authority. Preserve scheduled, item, completion and commit times separately. Reject unknown association or conflicting replay without altering the committed record. Correction and late receipt require approved policy |
| Scope-safe outcome | Distinguish invalid, denied, unavailable, pending, rejected, transport accepted and durable outcomes where disclosure is allowed. A receipt states its actual acceptance boundary |
| Events | Proposed at-least-once handoff for publication, membership, receipt and withdrawal. Deduplicate by scoped operation identity and check causal version before mutation. Verify redelivery and reordered arrival. No global ordering guarantee |
| Bulk and exchange | No approved bulk answer export or standards profile. Require explicit scope, version, vocabulary, rejection granularity, acknowledgement and replay rules before enabling exchange. See BEAC-AMB-706 |

Use BEAC-NFR-711 and BEAC-NFR-712 for synchronous performance and availability. Measure deferred response and delivery boundaries separately.

## Participant-edge crossings and offline reconciliation

BEAC-WF-701 through BEAC-WF-707 shall use the isolated participant edge in the master architecture for public material and participant operations. Only participant authentication, own membership and assignment projections, consent, response, own receipts and withdrawal may cross through a mediated participant interface. Reject staff and administration destinations, cross-participant selectors, raw regulated stores, treatment data and sensitive metadata. Participant sessions and rate limits shall have independent ingress and budgets. Restricted staff evidence and diagnostics are available only inside the staff boundary.

Keyboard and assistive-technology users shall be able to complete the last admitted consent form offline as a local pending draft, with accessible focus, status announcements and a recovery action. Offline completion confers no effective consent. On reconnection, the custodian shall revalidate authority, active version, site greenlight and withdrawal before accepting. A superseded or withdrawn intent cannot be recorded as current. Show a clear accessible outcome and retain a recoverable draft only within the approved privacy policy. Require fresh review and confirmation for the new effective consent.

Use stable participant-scoped operation identity and immutable intent, including exact release, assignment and canonical response, to reconcile the authoritative custodian receipt. Identical concurrent retries yield one commit and the original receipt. Changed intent under the same identity yields conflict. A missing receipt remains pending or indeterminate. A lookup never restarts an operation. A committed response is immutable and a correction uses a new identity linked to its predecessor.

Persist instants in UTC with original offset, named zone where applicable and separate event and recording times. Across site and participant workflows show the site or participant IANA timezone identity beside displayed instants. Use the authorized participant zone for personal display and the site zone for staff scheduling, with a labeled site zone fallback when there is no participant preference. Display never changes schedule eligibility. For a DST gap, reject a nonexistent wall-clock input and explain the allowed alternatives. For a repeated wall time, require selecting one offset before saving. Attendance windows use the authoritative site schedule with opening inclusive and close exclusive. A late or stale submission cannot create a new accepted completion. A known earlier receipt may be recovered after close under current authority. Suppress stale reminders and deduplicate by assignment and effective reminder revision.

```gherkin
Scenario: Staff destination is absent from public crossing
  Given a public participant session is valid
  When the session requests a staff provisioning or administration destination
  Then the crossing denies access without delivering a staff login challenge or route details

Scenario: Cross-participant read is denied
  Given participant A has a valid session and guesses participant B receipt identity
  When A requests that receipt
  Then no receipt, existence hint or participant metadata is disclosed

Scenario: Treatment data is unreachable
  Given a participant-facing identity holds valid access to own assignment progress
  When it requests the underlying treatment arm and blinding key
  Then both reads are denied at the data-access boundary

Scenario: Indirect outputs remain blinded
  Given two participant fixtures differ only by hidden assignment
  When a participant compares notifications, counts, errors and visible progress
  Then the outputs contain no treatment indicator

Scenario: Offline consent version changes
  Given a keyboard and screen reader user completes version 4 offline and version 5 becomes effective
  When the user reconnects and submits the draft
  Then the stale decision is refused with an announced explanation and keyboard focus on review of version 5

Scenario: Duplicate delivery after receipt loss
  Given the custodian accepted exact consent intent while the reply was lost
  When the user retries the same scoped identity after reconnecting with current authority
  Then the interface announces the original receipt and no second consent decision is created

Scenario: Repeated wall time is explicit
  Given a site appointment input falls in a repeated local hour
  When the scheduler selects the second named-zone offset
  Then the appointment persists the matching UTC instant and displays the site timezone and chosen offset

Scenario: Withdrawal during disconnection
  Given a withdrawal became effective while a participant response draft was pending offline
  When the user reconnects and attempts submission
  Then no new response commits and the refusal is announced without erasing earlier accepted evidence
```
