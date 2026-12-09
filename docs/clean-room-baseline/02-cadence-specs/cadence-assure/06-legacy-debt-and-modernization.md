# Legacy debt and modernization

## Quarantine

| Exposure | Impact | Independent alternative |
| --- | --- | --- |
| [QUARANTINED] A summary can express positive conclusions despite incomplete assurance or treat a skip as compatible with an aggregate pass. | Reviewers can miss a blocking gap. | Derive conclusions from the frozen list of required per-use claims and their reviewed outcomes. |
| [QUARANTINED] Local integrity proxies can accept an empty extract or equate present readability with long-term availability. | Incomplete evidence can appear sufficient. | Reconcile the expected item and record inventory, validate provenance and separately exercise protected retention and restoration. |
| [QUARANTINED] Scoring shortcuts use category-derived detection assumptions and an automatic method suggestion. | Risk and rigor can appear justified without independent process or detection evidence. | Require accountable assessment of each score and documented selection of assurance rigor against the intended use. |
| [QUARANTINED] Verification, evidence collection and report production can use distinct executions or sources without explicit bindings. Early failures can suppress publication. | Evidence can be credited to the wrong run or excluded from review. | Freeze run scope, track recording and publication separately, and preserve failure outcomes for review. |
| [QUARANTINED] Creation history can lack a durable reference to the created record. | The initial entry can be difficult to reconcile with later changes. | Confirm the initial audit entry resolves to the created subject before acknowledging a successful integrity-protected operation. |
| [QUARANTINED] Overlapping populated mapping declarations can preserve the first declaration, while the mapping description suggests conflict resolution for requiredness. Type disagreements can yield warnings. | A reorder can change the effective declaration or hide a required field. | Collapse identical definitions and return unresolved differences to a steward before publication. |
| [QUARANTINED] A specialized review view can supply a site classification when analytical output is absent. | Reviewers can confuse a presentation-derived result with a pinned analysis outcome. | Preserve unavailable status and identify any independently governed supplemental evaluation by its basis and revision. |
| [QUARANTINED] Historical selection by date alone excludes current-date history from comparison. | A correction sharing that date can escape comparison or be mistaken for the original. | Keep cutoff and revision distinct. Allow an explicit same-cutoff revision comparison independently of the prior-cutoff review. |
| [QUARANTINED] Result assembly can omit entries lacking a usable metric identity. | An incomplete set can look complete when the diagnostic is unavailable. | Publish a reconciliation of expected and available results with controlled omission dispositions. |
| [QUARANTINED] A document's current-use status depends on its publishing location. Document-control procedure. | A location change can obscure the approval, issue or effective-use decision. | Record explicit edition-level decisions and an effective-use policy. |
| [QUARANTINED] Reminder-led manual copying is the observed backup posture. Custody procedure and reminder configuration. | A reminder provides no restoration evidence. | Track recoverable snapshots and verify restore and reconciliation. |
| [QUARANTINED] Archival dating can depend on record naming, with deletion tied directly to retention expiry in the procedure. | Reviewers can lose a reliable date anchor or disposition evidence. | Use explicit custody dates and a disposition review that evaluates holds and retains proof. |
| [QUARANTINED] Closure dated by procedure has no dedicated date field in the closure aid. | A reviewer may have to infer the closure date from other evidence. | Capture the dated closure decision and its evidence explicitly. |
| [QUARANTINED] Portable behavior cannot be based on local numeric trend triggers or local review intervals. | A copied threshold can misclassify escalation outside its original policy. | Apply an approved, versioned policy scoped to the owning process. |
| [QUARANTINED] Missing example dependency | An illustrative preparation path expects mapping material unavailable in the inspected evidence. It cannot serve as a standalone reproducibility check. | Supply a complete synthetic input set with expected outputs and explicit mapping checks. |
| [QUARANTINED] Conflicting description of model score | Method prose describes a probability while its threshold guidance refers to residuals. Applying limits on the wrong scale could change flags. Runtime behavior remains open. | Declare one score scale for each validated method and test mutually distinguishable boundary cases. See ASSU-AMB-706. |

## Standards gaps

| Priority | Gap | Verification |
| --- | --- | --- |
| Must | Scoped evidence access, reconstructable regulated history and release gating | Exercise denied disclosures, replay and failed assurance under ASSU-NFR-701, ASSU-NFR-703 and ASSU-WF-709. |
| Must | Device QMS applicability where intended use warrants it | Trace applicable hazards, controls, assurance and residual-risk disposition under ASSU-WF-708. |
| Should | Study tolerance and governed signal handoff | Exercise a study tolerance departure and an independent site signal under ASSU-AMB-705. |
| Should | Verified restoration and event reconciliation | Trace a lost response and protected restore under ASSU-NFR-707 and ASSU-WF-710. |
| Could | Versioned exchange and scoped reminder delivery | Verify rejected profile versions and revoked recipient access under ASSU-AMB-727 and ASSU-AMB-728. |
| Outside this scope | Primary data capture, safety case reporting, imaging and trial master file exchange | Confirm intended-use and interface boundaries. |

## Architecture decision candidates

| Decision | Context, options and ownership | Trade-off and verification | Status or evidence |
| --- | --- | --- | --- |
| ASSU-ADR-701 · Statistical monitoring lead | Use exclusive or inclusive threshold boundaries and choose whether to classify at full calculation precision or declared quantization. | Reconcile reviewer-visible values with exact classification. Test both directions, severity precedence and rounded ties. | Proposed |
| ASSU-ADR-702 · Data management lead | Use retained immutable input snapshots or retained versioned contributions with replay. | Compare storage cost, retention and reconstruction effort. Reproduce all four runs in ASSU-WF-702. | Proposed |
| ASSU-ADR-703 · Sponsor quality owner | Hand off by authorized reference to a governed oversight process or manage follow-up within the product. | Compare duplicate case risk, accountability and reviewer workload. Verify assignment, escalation rationale and closure in a candidate end-to-end exercise. | Proposed |
| ASSU-ADR-704 Mapping conflicts | Data stewardship. Reject all unresolved conflicts or allow an explicitly approved override. | Overrides preserve selected exceptions but add approval and replay obligations. Reverse conflicting input order and compare dispositions. | Proposed |
| ASSU-ADR-705 Sparse and absent indicators | Statistical methods. Retain an explicit unavailable state or omit rows with a separately reconciled reason. | Explicit rows help interpret missingness. Omitted rows reduce report volume but require completeness checks. Compare composite membership and screen/export evidence for ASSU-WF-701. | Proposed |
| ASSU-ADR-706 Result revision identity | Study quality and data integrity. Use distinct same-cutoff revisions or require distinct publication cutoffs. | Separate revision identity preserves the intended analytical cutoff. New cutoffs can alter comparability. Rebuild both outputs after a same-cutoff correction. | Proposed |
| ASSU-ADR-707 Review evidence exposure | Security and study governance. Permit explicitly scoped listings and export or restrict the surface to group summaries. | Detailed evidence aids investigation and increases disclosure risk. Test revoked permission, wrong study/site and blinded fields in views and copies. | Proposed |
| ASSU-ADR-708 | Quality manager, open | An explicit effective-use decision supports training and delayed applicability. A policy tying effective use to release reduces decision steps where intended use allows it. | Reconstruct the applicable edition before and after a delayed effective date. |
| ASSU-ADR-709 | Records custodian, open | Distinct linked replacements preserve historical copies. An ordered amendment history preserves corrections within the same record identity. Each demands clear classification and retention. | Retrieve prior content, reason, replacement and authority after restoration. |
| ASSU-ADR-710 | Quality manager, open | Distinct review outcomes for failed and inconclusive effectiveness support reassessment. A single pending outcome reduces states but needs clear reason and revisit evidence. | Verify closure stays pending and the next review is attributable in both cases. |
| ASSU-ADR-711 | Service owner, open | Confirm atomic electronic decision and history capture, or use tracked cross-boundary reconciliation where custody is external. The latter exposes a visible pending interval. | Interrupt release or replacement and recover a complete evidence chain without duplicate authoritative outcomes. |
| ASSU-ADR-712 | Evidence binding and carry-forward. Verification reviewer. | Attempt-scoped evidence gives direct lineage. Explicit review of reusable evidence reduces repetition and adds an equivalence decision. | Inject wrong-environment evidence and a changed use. Proposed. |
| ASSU-ADR-713 | Release blocking and partial disposition. QA lead. | A system-wide hold simplifies authority. Per-use disposition requires a dependency review where the uses share critical controls. | Hold the lot use while exposing the independent administrative outcome. Proposed. |
| ASSU-ADR-714 | Evidence custody. Evidence custodian. | Protected copies permit direct retrieval. Verified references reduce duplicate custody and depend on source retention guarantees. | Attempt restoration after the origin is unavailable and verify manifest completeness. Proposed. |
