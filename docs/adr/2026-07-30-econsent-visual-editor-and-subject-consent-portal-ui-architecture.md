# ADR-113: eConsent Visual Editor and Subject Consent Portal UI Architecture

- **ID:** ADR-113
- **Date:** 2026-07-30
- **Last-Revised:** 2026-12-01
- **Status:** Amended
- **Category:** 2026-07-30-econsent-visual-editor-and-subject-consent-portal-ui-architecture.md
- **Scope:** Beacon
- **GxP-Impact:** 21 CFR Part 11
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-PLATFORM-20261201-product-taxonomy-and-branding
- **Enforced-By:** Scheduled: Phase 4

> [!NOTE]
> **Amended (2026-12-01).** The [dated amendment](#amendment-2026-12-01) defines how to apply this decision.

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

## Amendment (2026-12-01)

Keep the Vue consent editor and multilingual versioned content. Beacon owns authoring and the isolated participant experience, and Core binds the signature to the approved revision.

See the [Product Taxonomy and Branding ADR](platform/2026-12-01-product-taxonomy-and-branding.md) for product ownership and migration gates. References to the earlier implementation document the original decision.
