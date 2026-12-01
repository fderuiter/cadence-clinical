# ADR-2208: Participant Financial Wallet and EU CTR Lay Summary Portal

- **ID:** ADR-2208
- **Date:** 2026-08-23
- **Last-Revised:** 2026-12-01
- **Status:** Deprecated
- **Category:** 2026-08-23-participant-financial-wallet-and-eu-ctr-lay-summary-portal.md
- **Scope:** Beacon
- **GxP-Impact:** 21 CFR Part 11
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-PLATFORM-20261201-product-taxonomy-and-branding
- **Enforced-By:** Process

> [!NOTE]
> **Deprecated (2026-12-01).** The participant wallet, reimbursement and payments workflows are outside approved pilot scope. See the [product taxonomy and roadmap](platform/2026-12-01-product-taxonomy-and-branding.md).

- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

Describe the architectural context and problem statement. Reference the applicable system requirement (PRD-SYS-127).

## 2. Decision Drivers & Constraints

- Technical constraint 1
- Business/GxP requirement (PRD-SYS-127)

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

- **Chosen Option:** Option A because it satisfies PRD-SYS-127 while ensuring system maintainability.
- **Justification:** Selected as primary architectural approach.

## 5. Consequences & Trade-offs

- **Positive Impact:** Clear operational boundaries and compliance tracing.
- **Negative Impact / Technical Debt:** Additional abstraction layer required.
- **Mitigation Strategy:** Managed via automated tests and verification.

## 6. Implementation & Verification

- Target files/packages modified.
- Verification tests added under `tests/`.
