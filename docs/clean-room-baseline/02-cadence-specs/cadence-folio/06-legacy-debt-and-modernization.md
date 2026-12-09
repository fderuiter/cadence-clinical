# Legacy debt and modernization

| Quarantined behavior | Impact | Independent alternative |
| --- | --- | --- |
| [QUARANTINED] Reversal can remove the prior missed-visit disposition. | Oversight can lose the outcome sequence. | Keep a reasoned reversal alongside the original disposition. FOLI-FEAT-727. |
| [QUARANTINED] Visit display order can shift after insertion. Using that order as an identity creates a migration defect. | Capture can be attributed to the wrong encounter. | Preserve a durable occurrence identity through reordering. FOLI-FEAT-728. |
| [QUARANTINED] A sampled neighboring-window restriction could be carried forward as a universal scheduling rule. | Valid protocol visits could be rejected. | Qualify the rule only under the protocol that selects it. FOLI-FEAT-725. |
| [QUARANTINED] A definition-level release can restore availability to multiple dependent records. | Independent protection can be lost during broad release. | Track protection scope independently and verify that releasing one scope leaves unrelated restrictions effective. FOLI-AMB-707. |
| [QUARANTINED] File and structured intake can select incompatible compatibility rules. | Identical documents can receive different acceptance results across entry points. | Publish the supported edition per operation and record the applied profile and validation outcome. FOLI-AMB-710. |
| [QUARANTINED] Scheduled failure diagnostics can be sent to a configured address. | Raw failure messages can disclose clinical details outside the current grant. | Send a minimal outcome notice with separately authorized diagnostic retrieval. FOLI-AMB-717. |
| [QUARANTINED] Signing availability and completed attestation can share an indication. | Users can infer a signature was applied. | Give availability and attested status distinct visible and accessible labels. FOLI-FEAT-748. |
| [QUARANTINED] Unavailable clinical data can trigger a query closure label. | Apparent closure can be mistaken for accepted resolution. | Retain the thread and explain evidence unavailability separately. FOLI-FEAT-739. |
| [QUARANTINED] Account recovery can distribute credential material by email. | Credential material can persist outside the controlled identity interaction. | Apply time-limited, single-use recovery authorization. FOLI-NFR-702. |
| [QUARANTINED] A connected operation can appear successful without its result, and replay cleanup can remove the last confirmed copy before replacement is accepted. | Apparent success and accepted state can diverge or a confirmed revision can be lost. | Reconcile the authoritative result before claiming shared acceptance or retiring an earlier copy. FOLI-WF-704. |
| [QUARANTINED] Compatibility import can infer structure or provenance. | The receiver can mistake a generated substitute for a supplied record. | Declare normalization and request authorization before commitment. FOLI-WF-706. |
| [QUARANTINED] Operation-specific scope checks can differ across listing, read and removal. | Metadata or clinical data can cross a boundary. | Verify each protected operation with the same principal and record scope fixtures. FOLI-NFR-701. |
| [QUARANTINED] Review presentation and mandatory-answer checks can diverge. | A review label can be mistaken for completeness. | Represent completeness, review decision and approved exceptions separately. FOLI-FEAT-746. |

| Priority | Gap and evidence needed |
| --- | --- |
| Must | Validate scope parity, correction and signature version linkage, effective protection, clinical and audit recovery, and regulatory applicability. |
| Should | Qualify receiver profiles, bulk interruption, accessibility, terminology fidelity and mixed-version operation. |
| Could | Qualify independent projections and additional locale or study-specific display variants where selected. |
| Won’t carry forward | Implicit compatibility substitutes, historical status removal, or acceptance inferred from transmission. |

## Proposed decisions

| ID and owner | Options and trade-off | Verification |
| --- | --- | --- |
| FOLI-ADR-701 Protocol owner | Versioned windows versus fixed deployment policy. Versioning broadens supported protocols and requires amendment precedence. | Test adjacent boundaries, baseline and unscheduled exceptions, and activation across versions. |
| FOLI-ADR-702 Access owner | Active-site workspace versus explicit multi-site delegation. Delegation reduces switching and needs scope parity and revocation checks. | Compare the same request across active-site and multi-site grants through retrieval and deferred delivery. |
| FOLI-ADR-703 Monitoring owner | Reopen the original thread or create a linked successor. Compare conversation continuity and distinction of review cycles. | Challenge a resolved issue, preserve earlier decisions and count the new work once. |
| FOLI-ADR-704 Data integrity owner | Version-wide conflict checks or explicitly qualified field-level protection. Field-level policies require qualification of dependent validation and lock ordering. | Race same-field and disjoint edits, a lock and replay. Reconcile accepted history and acknowledgements. |
| FOLI-ADR-705 Exchange and assurance owners | Carry copy evidence in a qualified package or use an associated verifiable copy. Associated copies require independent verification and binding. | Compare mismatched copies, missing signatures and corrected signed versions. |
| FOLI-ADR-706 Operations owner | Stage bulk results for one release or expose durable partial progress under an explicit continuation policy. | Interrupt a mixed-validity run and compare counts, replay and delivery after revocation. |
| FOLI-ADR-707 Interoperability owner | Treat nonconforming imports as rejected or offer approved explicit normalization. | Inspect independent validation of a mixed package and confirm no unapproved provenance changes. |
| FOLI-ADR-708 Clinical quality owner | Require complete data for designated review actions or permit reasoned exceptions. | Exercise partial and invalid data across review paths and reconstruct approved exceptions. |
| FOLI-ADR-709 Copy access owner | Generate on each delivery or retain reauthorized artifacts with invalidation. | Revoke a grant after selection and before retrieval. Compare denied content, counts and metadata. |
| FOLI-ADR-710 Exchange operations owner | Limit cancellation to queued jobs or allow governed termination with reconciliation of committed units. Running cancellation can reduce wasted work and requires a declared publication cutoff. | Race cancellation against start and artifact release. Retry by the same job identity and confirm final counts and status. |
