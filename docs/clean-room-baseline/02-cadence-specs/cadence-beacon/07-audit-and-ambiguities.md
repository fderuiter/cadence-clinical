# Audit and ambiguities

## Coverage

| Area | Confidence | Abstract evidence and limits | Canonical feature coverage |
| --- | --- | --- | --- |
| Study releases | High | Draft and participant interactions support publication and study binding. Activation timing is open | BEAC-FEAT-701 through BEAC-FEAT-708 |
| Enrollment and withdrawal | High for entry and roster, medium for withdrawal | Screening, credential, registry and recovery interactions. Downstream withdrawal disposition remains open | BEAC-FEAT-709 through BEAC-FEAT-722 |
| Consent | Medium | Version, decision, copy and scope evidence. Amendment action gates remain open | BEAC-FEAT-723 through BEAC-FEAT-727 |
| Assignments | Medium | Reference and delegated assignment surfaces, calendar checks and stale refresh interactions | BEAC-FEAT-728 through BEAC-FEAT-735 |
| Capture and reporting | High for local capture, medium for scoped retrieval, low for durable reconciliation | Validation, timed exchange and progress interactions. Receipt authority and reporting entitlements require approval | BEAC-FEAT-736 through BEAC-FEAT-749 |
| Communications | Medium | Invitation, reminder and announcement interactions. Recipient delivery outcomes are incomplete | BEAC-FEAT-750 through BEAC-FEAT-754 |
| Participant views | Low for host composition, medium for delegated authorization | Configurable views have limited corroboration. Provider delegation has interaction evidence | BEAC-FEAT-755 and BEAC-FEAT-756 |

## Open owner decisions

| ID and origin | Alternatives or gap and impact | Owner and disposition |
| --- | --- | --- |
| BEAC-AMB-701 [INFERRED: Low] | Current effective release and consent are checked at each protected boundary. Superseded offline assent is refused and requires accessible fresh review. | Resolved. Exercise listing, opening, resume and submit across a concurrent amendment. |
| BEAC-AMB-702 [INFERRED: Low] | Use authoritative site-zone schedule, explicit displayed participant or site zone, half-open windows, suppressed stale reminders and scoped reminder deduplication. | Resolved. Exercise both DST transitions and immediately before, at and after closure. |
| BEAC-AMB-703 [INFERRED: Low] | Only the authoritative durable receipt proves commitment. Reconcile identical authorized scoped retries to one receipt. Changed intent conflicts. | Resolved. Drop the receipt and race repeat and changed requests under BEAC-WF-705. |
| BEAC-AMB-704 [INFERRED: Low] | Direct withdrawal versus staff referral depends on study policy. Decide effective time, immediate hold versus authorized pre-effective queue processing, cancellation latency, re-entry, retained consent and prior access | Study operations and privacy. Open. Interrupt propagation and exercise stale offline authority across all affected domains |
| BEAC-AMB-705 [INFERRED: Medium] | Site-scoped consent evidence supports scoped review. Ordinary staff response access, linkage, sponsor blinding, exports and emergency disclosure lack approved entitlements | Privacy and security. Open. Verify distinct grants, zero unauthorized rows and counts, and export and event scope |
| BEAC-AMB-706 [INFERRED: Medium] | Partial evidence for conditional downstream FHIR R4 mapping has no approved profile or validated round trip. USDM study design ownership and CDISC exchange remain unevidenced | Interoperability. Open. Pin versions, scopes, mappings, terminology and acknowledgement before conformance |
| BEAC-AMB-707 [INFERRED: Low] | Account verification, confirmed study membership and enrollment reference may have different authorities. Late enrollment and partial writes can affect attribution | Identity and study integration. Open. Test reference selection and repeated or delayed membership confirmation |
| BEAC-AMB-708 [INFERRED: Low] | Configurable navigation, task and device views need corroboration across enabled, disabled and unavailable states | Product. Open. Test deployed navigation, callback authority, notifications and recovery |
| BEAC-AMB-709 [INFERRED: Low] | Roster import can accept valid rows independently or reject an invalid batch atomically | Enrollment operations. Open. Verify status of each row and safe replay under a chosen policy |
| BEAC-AMB-710 [INFERRED: Low] | Release activation and enrollment deadlines are unsettled. Production timeout, retry and workload profiles remain open | Service and study operations. Open. Approve deadlines and workloads and inject interrupted dependencies |
| BEAC-AMB-711 [INFERRED: Low] | Reporting evidence supports scoped roster, consent history, participant progress and restricted answer retrieval. Population reporting, aggregation disclosure controls, governed bulk export and analytics have no approved capability | Product, privacy and reporting. Open. Define audiences, data classes, aggregation policy and validation before expanding scope |
| BEAC-AMB-712 [INFERRED: Low] | Notification authority and local versus delegated reminders can diverge. Channel consent, payload, provider outcome vocabulary, retry budget, expiry, opt-out and cancellation acknowledgement lack approval | Notification platform and study operations. Open. Test expired invitations, duplicate attempts, withdrawn recipients and provider loss |

## Proposed platform deltas

Platform requirement IDs await an approved contract snapshot and owner review. These proposals preserve Beacon-specific bindings without assuming an existing contract ID or altering a shared contract.

| ID | Proposed shared responsibility and Beacon binding | Owner and compatibility impact | Verification scenario |
| --- | --- | --- | --- |
| BEAC-AMB-713 | Shared identity establishes account verification, recovery and session revocation. Beacon binds the result to an authoritative study membership and separate entry version | Identity platform and enrollment. Existing consumers may need a distinct pending membership result | Verify account recovery with revoked membership yields no protected tasks |
| BEAC-AMB-714 | Shared tenancy carries tenant, study and delegated site and purpose scope through reads, writes and async handoffs. Beacon applies membership, consent and linkage rules | Authorization platform and privacy. Existing consumers may need scope-bound query continuations and async recheck | Replay a withdrawn or cross-site operation and verify zero unauthorized attributes, counts and mutations |
| BEAC-AMB-715 | Shared regulated audit and signing supply attributable chronology, retention, signature manifestation and exact-version linkage. Beacon identifies consent, response and withdrawal events and record versions | Quality, regulatory and audit platform. Existing exports may need an integrity-verifiable record and audit history | Amend a signed consent version, retrieve the retained copy and detect a one-byte export change |
| BEAC-AMB-716 | Shared USDM/FHIR spine governs approved design and clinical exchange profiles. Beacon binds released protocol and instrument revision, typed answers, scope and receipt semantics to selected profiles | Interoperability platform and capture. Exchange consumers may need pinned versions, terminology and distinct receipt status | Round-trip a synthetic timed response and reject unknown revision, unauthorized scope and unsupported vocabulary without partial acceptance |
| BEAC-AMB-717 | Shared notifications govern recipient routing, privacy, delivery attempt identity and outcome. Beacon owns study trigger, scope and eligibility at dispatch | Notification platform and study operations. Providers may need explicit idempotency, indeterminate status and cancellation semantics | Revoke membership after scheduling, replay a dispatch and verify suppressed ineligible delivery and one eligible attempt |

For integrated assurance, exercise two synthetic participants across different sites and zones, a consent amendment during an open assignment, conflicting replay after receipt loss, and withdrawal during pending delivery. Verify each observed outcome against the approved decision, including restricted access before and after reconciliation. Human release is pending.
