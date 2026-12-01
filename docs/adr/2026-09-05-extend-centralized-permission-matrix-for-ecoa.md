# ADR-250: Extend Centralized Permission Matrix for eCOA and ePRO

- **ID:** ADR-250
- **Date:** 2026-09-05
- **Last-Revised:** 2026-12-01
- **Status:** Superseded
- **Category:** 2026-09-05-extend-centralized-permission-matrix-for-ecoa.md
- **Scope:** Beacon
- **GxP-Impact:** None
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

Clinical eCOA (electronic Clinical Outcome Assessment) and ePRO (electronic Patient-Reported Outcome) schedules, diaries, and submissions require granular, role-based access control (RBAC) governance. Prior to this change, the centralized `ROLE_PERMISSIONS` matrix in `packages/security/rbac.py` did not explicitly define resource capabilities for `ecoa_schedule`, `ecoa_diary`, and `ecoa_submission`.

Requirements: PRD-SYS-001

## 2. Decision Drivers & Constraints

- PRD-SYS-001 (21 CFR Part 11 & GxP Role Authorization Controls)
- Least-privilege access: Subject role must not be allowed to create schedules or diaries, while clinical/staff roles (sysadmin, sponsor_dm, investigator, crc, cra) must be permitted to manage/review them.

## 3. Options Considered

### Option 1: Option A (Selected): Extend `ROLE_PERMISSIONS` in `packages/security/rbac.py` with `ecoa_schedule`, `ecoa_diary`, and `ecoa_submission` resource permissions (`create`, `read`) for authorized staff roles, and restrict Subject to `read` on schedules/diaries and `create`, `read` on submissions.

- **Overview:** Option A (Selected): Extend `ROLE_PERMISSIONS` in `packages/security/rbac.py` with `ecoa_schedule`, `ecoa_diary`, and `ecoa_submission` resource permissions (`create`, `read`) for authorized staff roles, and restrict Subject to `read` on schedules/diaries and `create`, `read` on submissions.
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

- Positive: Centralized, auditable permission map for all eCOA and ePRO operations.
- Negative: Matrix needs to be maintained if new roles are introduced.

## 6. Implementation & Verification

- Modified `packages/security/rbac.py` to map `ecoa_schedule`, `ecoa_diary`, and `ecoa_submission` capabilities across staff roles and subject roles.
- Added comprehensive automated verification tests in `tests/test_interop.py` and `tests/test_ecoa_coverage.py`.
