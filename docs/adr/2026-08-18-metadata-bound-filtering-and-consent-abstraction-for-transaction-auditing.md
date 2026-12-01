# ADR-2387: Metadata-Bound Filtering and Consent Abstraction for Transaction Auditing

- **ID:** ADR-2387
- **Date:** 2026-08-18
- **Last-Revised:** 2026-12-01
- **Status:** Superseded
- **Category:** 2026-08-18-metadata-bound-filtering-and-consent-abstraction-for-transaction-auditing.md
- **Scope:** Core
- **GxP-Impact:** 21 CFR Part 11
- **Supersedes:** None
- **Superseded-By:** ADR-2600
- **Amends:** None
- **Related-ADRs:** ADR-PLATFORM-20261201-product-taxonomy-and-branding
- **Enforced-By:** Process

> [!NOTE]
> **Superseded (2026-12-01).** Use one authorized kernel command transaction for shared clinical writes, locks and audit effects. See [ADR-2600](2026-10-19-modules-write-through-the-kernel-command-path.md).

Also known as: ADR-2184 (former number)

- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

Transaction auditing in the execution microservice previously lacked strict metadata-bound entity filtering and an abstract interface for eConsent client verification. As a result, shared database sessions could attempt to audit un-audited or foreign entities, and cross-service eConsent checks were tightly coupled to concrete HTTP client implementations.

## 2. Decision Drivers & Constraints

- GxP 21 CFR Part 11 audit logging requirement (PRD-SYS-001) for execution entities.
- Microservice boundary isolation: execution audit handlers must inspect `AuditedModel` metadata rather than assuming all session-attached entities are execution audited models.
- Need for a decoupled, injectable `IConsentVerificationClient` port interface for subject consent status verification.

## 3. Options Considered

### Option 1: Metadata-bound entity filtering in transaction audit triggers + Abstract consent verification client port (Selected)

- **Overview:** Metadata-bound entity filtering in transaction audit triggers + Abstract consent verification client port (Selected)
- _**Pros:**_
  - ✅ Satisfies architectural requirements
- _**Cons:**_
  - ❌ Requires implementation and maintenance overhead

### Option 2: Direct class-name checks without metadata inspection + concrete client coupling

- **Overview:** Direct class-name checks without metadata inspection + concrete client coupling
- _**Pros:**_
  - ✅ Satisfies architectural requirements
- _**Cons:**_
  - ❌ Requires implementation and maintenance overhead

## 4. Decision Outcome

- **Chosen Option:** Option 1 because inspecting `AuditedModel` metadata guarantees safe entity filtering across shared ORM sessions, and `IConsentVerificationClient` provides a clean hexagonal port interface satisfying PRD-SYS-001.
- **Justification:** Selected as primary architectural approach.

## 5. Consequences & Trade-offs

- **Positive Impact:** Safe transaction auditing without cross-service entity pollution; testable consent verification client interface.
- **Negative Impact / Technical Debt:** Small runtime metadata inspection overhead during session flushing.
- **Mitigation Strategy:** Managed via automated tests and verification.

## 6. Implementation & Verification

- Modified `apps/execution/database/audit.py`, `apps/execution/econsent_client.py`, `apps/execution/domain/ports.py`, and `apps/execution/application/ports.py`.
- Verification tests added under `apps/execution/tests/test_audit_metadata_filtering.py`.
