# Legacy debt and modernization

| Quarantined behavior | Effect | Independent alternative |
| --- | --- | --- |
| [QUARANTINED] Credential matching can accept a case variation | Credential issuers can disagree on the accepted space | Approve matching semantics and strength against the threat model, then test near matches |
| [QUARANTINED] Roster group labels can obscure historical withdrawal | Staff can confuse display categories with current authority | Derive actions from effective membership and label historical visibility explicitly |
| [QUARANTINED] Default enrollment material can display for a different study | Consent or screening can be presented under the wrong study | Bind entry material to the published study version and surface unavailable content |
| [QUARANTINED] Empty schedule and unavailable refresh can trigger the same fallback | Removed assignments can reappear from stale data | Distinguish authoritative emptiness, staleness and service failure |
| [QUARANTINED] Local completion and transport acknowledgement can be read as clinical acceptance | A pending response can disappear from follow-up | Expose distinct states and reconcile through a durable, scoped receipt |
| [QUARANTINED] Response handoff may omit an exact questionnaire revision | Historical answers can lose their interpretation | Retain the pinned revision through capture, handoff and authorized export |
| [QUARANTINED] Generic screen checks establish little journey coverage | Cross-boundary enrollment or recovery faults can escape | Test synthetic participant journeys with access denials and interrupted handoffs |

| Priority | Gap and closure |
| --- | --- |
| Must | Prove cross-scope denials, versioned consent integrity, receipt and withdrawal reconciliation, and applicability of regulated controls |
| Must | Verify accessible participant and staff critical journeys |
| Should | Rehearse restoration and compatible releases, and verify civil time and reminders across travel |
| Could | Validate a separately approved interoperability profile and authorized export |
| Won't in this scope | Sensor processing, general clinical analytics and population reporting |

| Candidate and owner | Options and trade-offs | Pending validation |
| --- | --- | --- |
| BEAC-ADR-701 Study operations and scheduling | Study-zone recurrence aligns protocol activity. Participant-zone recurrence supports local routines and needs travel and repeated-time rules | Test two zones, both DST edges, late enrollment and the exact close instant. BEAC-AMB-702 |
| BEAC-ADR-702 Response custody | Resolved. Only a durable authorized receipt establishes acceptance. | Lose the receipt, replay unchanged and changed intent and exercise withdrawal. |
| BEAC-ADR-703 Enrollment operations | Row-level acceptance preserves valid entries and needs reproducible row outcomes. Atomic acceptance simplifies recovery and rejects the entire mixed batch | Verify invalid rows, duplicate entries and retry after acknowledgement loss. BEAC-AMB-709 |
| BEAC-ADR-704 Study operations and privacy | Immediate intake hold prioritizes privacy. Authorized pre-effective intake can preserve clinical data and requires explicit gates. A pending propagation state exposes partial completion | Interrupt each handoff, then test reminders, receipt, retention and previous access. BEAC-AMB-704 |
| BEAC-ADR-705 Study integration | A study authority gives one confirmation and reference source. Delegation requires explicit identity and reference mapping plus recoverable partial writes | Confirm late membership, lost confirmation and repeated confirmation. BEAC-AMB-707 |
