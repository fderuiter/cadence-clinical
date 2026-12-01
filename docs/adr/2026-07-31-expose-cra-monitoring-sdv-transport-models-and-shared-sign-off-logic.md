# ADR-139: Expose CRA Monitoring SDV Transport Models and Shared Sign-Off Logic

- **ID:** ADR-139
- **Date:** 2026-07-31
- **Last-Revised:** 2026-12-01
- **Status:** Superseded
- **Category:** 2026-07-31-expose-cra-monitoring-sdv-transport-models-and-shared-sign-off-logic.md
- **Scope:** Folio
- **GxP-Impact:** 21 CFR Part 11
- **Supersedes:** None
- **Superseded-By:** ADR-2620
- **Amends:** None
- **Related-ADRs:** ADR-PLATFORM-20261201-product-taxonomy-and-branding
- **Enforced-By:** Process

> [!NOTE]
> **Superseded (2026-12-01).** Folio verification and correction use authoritative Core revision history and an atomic clinical transaction. See [ADR-2620](2026-10-15-ecrf-correction-transaction-boundary.md).

- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

Clinical Research Associate (CRA) monitoring requires unified Source Data Verification (SDV) sign-off capabilities across study, subject, visit, page, and field scopes. This step exposes enhanced transport models in `packages/core-models/execution/sdv_transport_models.py` and modularized verification helpers in `apps/execution/sdv_helper.py` to ensure GxP-compliant audit logging and bulk SDV operations.

## 2. Decision Drivers & Constraints

- Ensure strict alignment with GxP 21 CFR Part 11 audit trails (`verified_by`, `verified_at`, `signing_reason`).
- Maintain backward compatibility with existing SDV request/response DTOs while supporting multi-scope verification.
- System requirement compliance: PRD-SYS-001.

## 3. Options Considered

### Option 1: **Modular SDV Transport & Helper Abstraction (Selected)**: Create dedicated `sdv_helper.py` and extend `sdv_transport_models.py` with optional legacy fields.

- **Overview:** **Modular SDV Transport & Helper Abstraction (Selected)**: Create dedicated `sdv_helper.py` and extend `sdv_transport_models.py` with optional legacy fields.
- _**Pros:**_
  - ✅ Satisfies architectural requirements
- _**Cons:**_
  - ❌ Requires implementation and maintenance overhead

### Option 2: Direct inline endpoint logic: Embed sign-off database operations inside route handlers without reusable helpers.

- **Overview:** Direct inline endpoint logic: Embed sign-off database operations inside route handlers without reusable helpers.
- _**Pros:**_
  - ✅ Satisfies architectural requirements
- _**Cons:**_
  - ❌ Requires implementation and maintenance overhead

## 4. Decision Outcome

- **Chosen Option:** Option 1
- **Justification:** Chosen option 1 because reusable helper methods in `apps/execution/sdv_helper.py` enable consistent SDV verification across single and bulk routes while maintaining strict database isolation.

## 5. Consequences & Trade-offs

- **Positive**: Shared sign-off logic prevents duplication between individual and bulk SDV endpoints.
- **Positive**: Preserves backward compatibility via optional legacy fields in `BulkSdvSignOffResponse`.
- **Negative**: Requires maintaining helper functions alongside ORM model mappings.

## 6. Implementation & Verification

- Modified `packages/core-models/execution/sdv_transport_models.py` and `apps/execution/sdv_helper.py`.
- Verified with existing and expanded SDV test suites in `tests/`.
