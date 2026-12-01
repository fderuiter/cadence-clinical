# ADR-014: 2026-07-22 Compliance Tracing and Automated Trial Locks

- **ID:** ADR-014
- **Date:** 2026-07-22
- **Last-Revised:** 2026-12-01
- **Status:** Superseded
- **Category:** legacy
- **Scope:** Core, Assure
- **GxP-Impact:** 21 CFR Part 11
- **Supersedes:** None
- **Superseded-By:** ADR-2600
- **Amends:** None
- **Related-ADRs:** ADR-PLATFORM-20261201-product-taxonomy-and-branding
- **Enforced-By:** Process

> [!NOTE]
> **Superseded (2026-12-01).** Use one authorized kernel command transaction for shared clinical writes, locks and audit effects. See [ADR-2600](2026-10-19-modules-write-through-the-kernel-command-path.md).

## Status

Superseded.

- **Date:** 2026-07-22
- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

To bring the platform into complete alignment with global clinical regulations (21 CFR Part 11 and EU Annex 11), we need to establish database-level audit protections, multi-party cryptographic key splitting, automatic key rotation, and automated read-only trial locks upon safety compromises. This guarantees a zero-loss, tamper-proof audit trail and secure blinding mechanics.

This decision implements requirements under Trace-3.

## 2. Decision Drivers & Constraints

- **Driver 1:** Regulatory Compliance (21 CFR Part 11, EU Annex 11) requiring tamper-proof audit trails.
- **Driver 2:** Security and Blinding Mechanics requiring no single point of failure in treatment allocation.
- **Driver 3:** Patient Safety requiring immediate data freezing upon compromise.

## 3. Options Considered

### Option 1: Application-level auditing and soft locks

- **Overview:** Rely on application logic and soft-delete flags for auditing, with application-level checks for trial locking.
- _**Pros:**_
  - ✅ Easier to implement.
- _**Cons:**_
  - ❌ Susceptible to bypass via direct database access or bugs.
  - ❌ Does not fully satisfy strict regulatory requirements for tamper-proof logs.

### Option 2: Database-level audit protection with threshold cryptography and global locks

- **Overview:** Hard-delete blocks at the database flush listener level. Multi-party threshold cryptography for blinding keys. Immediate global read-only lock with multi-channel alerting.
- _**Pros:**_
  - ✅ Meets stringent regulatory standards for immutable audit logs.
  - ✅ Eliminates single point of failure for unblinding.
  - ✅ Ensures rapid response to safety compromises.
- _**Cons:**_
  - ❌ Increased complexity in database transaction management and cryptographic operations.

## 4. Decision Outcome

- **Chosen Option:** Option 2
- **Justification:** Only Option 2 provides the necessary guarantees to meet 21 CFR Part 11 and EU Annex 11 compliance, ensuring that no manual intervention or application bug can bypass the audit trail or unblinding mechanisms.

## 5. Consequences & Trade-offs

- **Positive Impact:** Full regulatory compliance and enhanced security posture.
- **Negative Impact / Technical Debt:** Added complexity to database operations and key management.
- **Mitigation Strategy:** Extensive integration and unit testing to ensure smooth operations. Use of established cryptographic algorithms (Shamir's Secret Sharing) to minimize custom cryptography risks.

## 6. Implementation & Verification

- **Affected Repositories / Services:** Execution Service (`apps/execution`)
- **Verification Plan:** Unit and integration tests in `tests/test_cryptography.py` and `tests/test_trial_lock.py` to validate hard-delete blocks, key splitting, and read-only locks.
