# ADR-KERNEL-20261227-protocol-decisions-commit-as-one: Protocol Decisions Commit as One and Name the Revision They Were Made On

- **ID:** ADR-KERNEL-20261227-protocol-decisions-commit-as-one
- **Date:** 2026-12-27
- **Last-Revised:** 2026-12-27
- **Status:** Accepted
- **Category:** kernel
- **Scope:** Core, Blueprint, Folio
- **GxP-Impact:** 21 CFR Part 11, Data Integrity
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** ADR-2452, ADR-2456, ADR-2622
- **Related-ADRs:** ADR-2621, ADR-2809
- **Enforced-By:** tests/Cadence.IntegrationTests/Kernel/KernelFormLifecycleGuardPostgresTests.cs, tests/Cadence.UnitTests/Kernel/ProtocolDecisionMultiAggregateRuleTests.cs
- **Authors:** @fderuiter
- **Deciders:** @fderuiter
- **Specification amendments:** §6.2, §7.1

---

## 1. Context & Problem Statement

The forms of a study belong to the protocol version that designs them, so a form's lifecycle is the version's: it is edited while the version is a draft, published when the version is approved, and out of use when the version is withdrawn. Three gaps let that lifecycle go wrong.

- **Edits and decisions named no revision.** Importing forms merges them onto a design that the request read earlier. Two people who imported at the same time both got a success, and the second write removed the first person's form. In the same way a person could submit, return, approve or withdraw a version that someone else had changed since they opened it.
- **A decision was several commands.** Approving over HTTP recorded the signature, then the approval, then six training requirements, in up to eight transactions. A failure in between left an `Approved` signature on a version that was never approved, or an approved version without its training requirements. The second state could not be repaired by trying again, because an approved version cannot be approved. Withdrawing had the same gap in two transactions.
- **A withdrawn version stayed in force.** Withdrawing changed the version and left its effectivities `Effective`. New forms still opened on it, and study sites were still activated on it.

## 2. Decision Drivers & Constraints

- **21 CFR 11.70:** a signature is linked to the record it signs. A signature on a decision that did not happen breaks that link.
- **K-TX-1:** a command changes one aggregate, apart from named exceptions.
- **K-TIME-1, K-TIME-8:** the history of what was in force is never rewritten, and a form is governed by the version in force when its data was collected.
- **`PRD-SYS-001`:** every clinical and metadata record carries a revision (`version_index`) that rises by one with each change, so a change can name the revision it was made from without a schema change.

## 3. Options Considered

### Option 1: Repair a partial decision when it is retried

- **Overview:** Keep the separate commands and let a retry pick up where the last attempt stopped.
- **Cons:**
  - ❌ Nobody has to retry, so the partial state can stay.
  - ❌ The orphan signature is still on record in between.

### Option 2: Filter withdrawn versions out wherever a version is selected

- **Overview:** Leave the effectivities as they are and check the version's status in each resolver.
- **Cons:**
  - ❌ A version's status has no valid time, so a filter would also hide the version from visits that took place while it was in force.
  - ❌ Every reader must remember the filter. Today there are five.

### Option 3: One command decides, signs and applies the consequences (Selected)

- **Overview:** The decision command carries the signature and the revision. Its handler records everything in one transaction, and a withdrawal ends the version's effectivities.
- **Pros:**
  - ✅ PostgreSQL commits or rolls back the whole decision.
  - ✅ Every existing resolver leaves a withdrawn version out, with no change of its own.
- **Cons:**
  - ❌ K-TX-1 gets wider for these two commands.

## 4. Decision Outcome

- **Chosen Option:** Option 3
- **Justification:** It removes the partial states instead of repairing them, and it says what a withdrawal means in the one place that decides what is in force.

**Revision guard.** `ReviseProtocolDraft`, `SubmitProtocolVersionForReview`, `ReturnProtocolVersionToDraft`, `ApproveProtocolVersion` and `WithdrawProtocolVersion` take an `ExpectedRevision`, and `ImportProtocolDraft` takes an `ExpectedVersion`. A version that has moved since is refused with `K.Aggregate.ConcurrencyConflict` (409) before any other check. Over HTTP a caller pins the reference it had loaded (`protocol_version:<uuid>@<revision>`), and an import names it in `expected_version_ref`. An import is always checked against the draft it was merged onto, whether or not the caller named one. A caller that pins nothing keeps the behavior it had for the other changes.

**One transaction for a decision.** `ApproveProtocolVersion` and `WithdrawProtocolVersion` may carry the signer's re-authentication. The handler then records the attestation itself, and the signer still needs `attestation.sign`. An approval also defines the training requirements in that transaction when the approver may define them. A decision over an attestation that was recorded earlier still works. K-TX-1 now permits these sets and nothing else, through `ProtocolApprovalSnapshotsMultiAggregateRule`:

- an approved version, its own attestation, its form snapshots and qualification requirements for it;
- a withdrawn version, its own attestation and its effectivities, each moved to `Withdrawn`.

**A withdrawal ends effectivity.** Every effectivity of the version that is not `Withdrawn` moves to `Withdrawn` at the withdrawal's recorded time. From then on the version is not selected for a new form, a site activation or a schedule. An earlier version that is still effective takes over. Before that time the version stays in force on the record.

## 5. Consequences & Trade-offs

- **Positive Impact:** Nobody's edit disappears without a message, and a decision is either complete or absent.
- **Collected data:** A form that is already open on a withdrawn version stays open: its values can be saved, corrected and signed. A visit that took place before the withdrawal can still be entered, because the version was in force on that date (K-TIME-8). Freezing those forms instead is a product decision that this record leaves open.
- **Database lock:** Withdrawing a version was never refused by a lock on the study, and still is not, so a withdrawal for safety is never blocked. Its effectivities therefore end under a lock as well.
- **Audit trail:** A decision has one provenance activity and one audit entry for each record it wrote. Each event keeps the subject it had: `AttestationRecorded` names the attestation, `EffectivityStatusChanged` the effectivity and `QualificationRequirementDefined` the requirement.
- **Negative Impact / Technical Debt:** The guard is optional for callers other than the import, because scripted callers do not send a revision yet. The web app always sends it.
- **Existing data:** Partial decisions that were recorded before this change are not repaired. Neither are the effectivities of versions withdrawn before it. They can be withdrawn by hand in Governance.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `packages/kernel` (`Abstractions`, `Application`, `Persistence`, `Api`), `apps/web`. No migration. Three optional contract additions: `revision` on a protocol version, `expected_version_ref` on an import, and a pinned reference on the lifecycle routes.
- **Verification Plan:** `KernelFormLifecycleGuardPostgresTests` runs the real host on PostgreSQL. It holds two requests at the same point to prove that one edit, one approval or one decision stands, makes PostgreSQL refuse a write in the middle of an approval and a withdrawal, retries both with the same key, and checks what a withdrawn version is still selected for. `ProtocolDecisionMultiAggregateRuleTests` covers what the K-TX-1 rule refuses.
