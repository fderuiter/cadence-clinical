# ADR-112: Signatures and Workflow Automation Phase 1 and 2 Primitives

- **ID:** ADR-112
- **Date:** 2026-07-30
- **Last-Revised:** 2026-12-01
- **Status:** Superseded
- **Category:** 2026-07-30-signatures-and-workflow-automation-phase-1-and-2-primitives.md
- **Scope:** Core, Folio
- **GxP-Impact:** 21 CFR Part 11
- **Supersedes:** None
- **Superseded-By:** ADR-2259
- **Amends:** None
- **Related-ADRs:** ADR-PLATFORM-20261201-product-taxonomy-and-branding
- **Enforced-By:** Process

> [!NOTE]
> **Superseded (2026-12-01).** Core verifies signed intent for the exact revision, authenticated signer and recorded time through the step-up contract. See [ADR-2259](2026-09-29-electronic-signature-step-up-re-authentication.md).

- **Authors:** @fderuiter
- **Deciders:** Lead Architect

---

## 1. Context & Problem Statement

21 CFR Part 11 and GxP regulatory compliance require robust signature gating, RBAC permissions, and signature manifestation tracking across study versioning, monitoring visits, regulatory forms, and training logs (PRD-SYS-001).

## 2. Decision Drivers & Constraints

- Require generalized 21 CFR Part 11 SigningReason enum values.
- Centralize signature-gated path matching in `packages/security/gating.py`.
- Register fine-grained RBAC permissions across SysAdmin, Sponsor Designer, Sponsor DM, and Site staff roles.
- Extend core relational models (`StudyVersion`, `MonitoringVisit`, `Ticket`) with signature manifestation fields and introduce `RegulatoryForm` and `TrainingLog` models.

## 3. Options Considered

### Option 1: Centralized signature gating and RBAC permission registration (Selected).

- **Overview:** Centralized signature gating and RBAC permission registration (Selected).
- _**Pros:**_
  - ✅ Satisfies architectural requirements
- _**Cons:**_
  - ❌ Requires implementation and maintenance overhead

### Option 2: Ad-hoc per-endpoint signature validation logic in individual FastAPI routers.

- **Overview:** Ad-hoc per-endpoint signature validation logic in individual FastAPI routers.
- _**Pros:**_
  - ✅ Satisfies architectural requirements
- _**Cons:**_
  - ❌ Requires implementation and maintenance overhead

## 4. Decision Outcome

- **Chosen Option:** Option 1
- **Justification:** Chosen option 1 because centralizing signature gating in `packages/security/gating.py` and security middleware guarantees uniform enforcement across all eClinical service boundaries.

## 5. Consequences & Trade-offs

- Positive: Standardized 21 CFR Part 11 electronic signature enforcement across gateway and downstream services.
- Negative: Requires maintainers to register new signature-gated endpoints in `gating.py` or `regulated_actions.py`.

## 6. Implementation & Verification

- Modified `packages/security/gating.py`, `packages/security/middleware.py`, `packages/security/rbac.py`, `apps/ctms/models.py`, `apps/org/models.py`, and `apps/tickets/models/__init__.py`.
- Verified with automated unit and integration test suites.
