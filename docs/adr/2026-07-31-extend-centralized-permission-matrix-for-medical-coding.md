# ADR-130: Extend Centralized Permission Matrix for Medical Coding

- **ID:** ADR-130
- **Date:** 2026-07-31
- **Last-Revised:** 2026-12-01
- **Status:** Superseded
- **Category:** 2026-07-31-extend-centralized-permission-matrix-for-medical-coding.md
- **Scope:** Folio
- **GxP-Impact:** Data Integrity
- **Supersedes:** None
- **Superseded-By:** ADR-2664
- **Amends:** None
- **Related-ADRs:** ADR-PLATFORM-20261201-product-taxonomy-and-branding
- **Enforced-By:** Process

> [!NOTE]
> **Superseded (2026-12-01).** Apply shared .NET scope guards, attributable GxP authorization, and signer verification for regulated writes. See [ADR-2664](2026-11-23-enforce-default-gxp-audits-signatures-and-sentinels.md).

- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

Medical dictionary lookup, coding assignment, and recoding impact analysis endpoints in clinical execution require explicit role-based access control (RBAC) governance. Prior to this change, the centralized `ROLE_PERMISSIONS` matrix in `packages/security/rbac.py` did not explicitly define resource capabilities for `medical_coding`.

Requirements: PRD-SYS-001

## 2. Decision Drivers & Constraints

- PRD-SYS-001 (21 CFR Part 11 & GxP Role Authorization Controls)
- Security principle of least privilege across clinical roles (sysadmin, sponsor_dm, terminology_manager, cra, investigator).

## 3. Options Considered

### Option 1: Option A (Selected): Extend `ROLE_PERMISSIONS` in `packages/security/rbac.py` with `medical_coding` resource permissions (`create`, `read`, `update`) for authorized roles (`sysadmin`, `sponsor_dm`, `terminology_manager`, `cra`).

- **Overview:** Option A (Selected): Extend `ROLE_PERMISSIONS` in `packages/security/rbac.py` with `medical_coding` resource permissions (`create`, `read`, `update`) for authorized roles (`sysadmin`, `sponsor_dm`, `terminology_manager`, `cra`).
- _**Pros:**_
  - ✅ Satisfies architectural requirements
- _**Cons:**_
  - ❌ Requires implementation and maintenance overhead

### Option 2: Option B (Alternative): Ad-hoc inline role checks in FastAPI endpoint handlers.

- **Overview:** Option B (Alternative): Ad-hoc inline role checks in FastAPI endpoint handlers.
- _**Pros:**_
  - ✅ Satisfies architectural requirements
- _**Cons:**_
  - ❌ Requires implementation and maintenance overhead

## 4. Decision Outcome

- **Chosen Option:** Option A because extending `ROLE_PERMISSIONS` centralizes auditability and satisfies PRD-SYS-001 without fragmenting authorization rules.
- **Justification:** Selected as primary architectural approach.

## 5. Consequences & Trade-offs

- Positive: Centralized authorization matrix for all medical coding endpoints.
- Negative: Requires updating RBAC test suites for any new clinical role additions.

## 6. Implementation & Verification

- Modified `packages/security/rbac.py` to map `medical_coding` capabilities across sysadmin, sponsor_dm, terminology_manager, cra, and monitor roles.
- Added unit test `test_medical_coding_rbac_permissions()` in `tests/test_rbac.py`.
