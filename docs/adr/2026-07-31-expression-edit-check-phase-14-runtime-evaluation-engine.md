# ADR-144: Expression Edit Check Phase 14 Runtime Evaluation Engine

- **ID:** ADR-144
- **Date:** 2026-07-31
- **Last-Revised:** 2026-12-01
- **Status:** Superseded
- **Category:** 2026-07-31-expression-edit-check-phase-14-runtime-evaluation-engine.md
- **Scope:** Blueprint, Folio
- **GxP-Impact:** USDM/DDF
- **Supersedes:** None
- **Superseded-By:** ADR-2506
- **Amends:** None
- **Related-ADRs:** ADR-PLATFORM-20261201-product-taxonomy-and-branding
- **Enforced-By:** Process

> [!NOTE]
> **Superseded (2026-12-01).** The legacy rule engine is replaced by the canonical rule language. See [ADR-2506](2026-09-30-the-engine-core-rule-ast-is-superseded-by-the-one-rule-language.md).

- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

Describe the architectural context and problem statement. Reference the applicable system requirement (PRD-SYS-001).

## 2. Decision Drivers & Constraints

- Technical constraint 1
- Business/GxP requirement (PRD-SYS-001)

## 3. Options Considered

### Option 1: Option A (Selected)

- **Overview:** Option A (Selected)
- _**Pros:**_
  - ✅ Satisfies architectural requirements
- _**Cons:**_
  - ❌ Requires implementation and maintenance overhead

### Option 2: Option B (Alternative)

- **Overview:** Option B (Alternative)
- _**Pros:**_
  - ✅ Satisfies architectural requirements
- _**Cons:**_
  - ❌ Requires implementation and maintenance overhead

## 4. Decision Outcome

- **Chosen Option:** Option A because it satisfies PRD-SYS-001 while ensuring system maintainability.
- **Justification:** Selected as primary architectural approach.

## 5. Consequences & Trade-offs

- Positive: Clear operational boundaries and compliance tracing.
- Negative: Additional abstraction layer required.

## 6. Implementation & Verification

- Target files/packages modified.
- Verification tests added under `tests/`.
