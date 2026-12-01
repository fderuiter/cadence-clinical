# ADR-[DOMAIN]-YYYYMMDD-[slug]: [Short, Descriptive Title]

- **ID:** ADR-[DOMAIN]-YYYYMMDD-[slug]
- **Date:** YYYY-MM-DD
- **Last-Revised:** YYYY-MM-DD
- **Status:** Proposed
- **Category:** [domain]
- **Scope:** Cross-Cutting
- **GxP-Impact:** None
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** None
- **Enforced-By:** Process
- **Authors:** @[github-username]
- **Deciders:** @[reviewer1], @[reviewer2]

---

<!--
Keep the ID in the heading and metadata identical. New decisions use an existing
domain directory and a YYYY-MM-DD-slug.md filename. Use the lowercase directory
name as Category and uppercase in the ID. The filename date is the original
decision date. The eight domains are kernel, platform, security, standards,
operations, compliance, frontend, and tooling. Existing sequential ADRs keep
their original IDs and flat paths, and use Category legacy.

Date is the original decision date. Update Last-Revised on each revision.
Status is Proposed, Accepted, Amended, Superseded, or Deprecated.
Only Accepted and Amended decisions govern current work.

Scope accepts comma-separated Core, Workspace, Blueprint, Folio, Atlas, Beacon,
Assure, Allocate, Vigil, Lens, or Cross-Cutting. Use Cross-Cutting on its own.
GxP-Impact accepts comma-separated 21 CFR Part 11, ICH E6(R3), USDM/DDF,
Blinding/RLS, or Data Integrity. Use None on its own.

Use comma-separated canonical IDs or None for graph relationships. Each
Supersedes entry requires the reciprocal Superseded-By entry on the superseded
record. Keep Amends and Related-ADRs for references with their own semantics.

Enforced-By accepts comma-separated repository-relative test, linter, or
CI gate paths, Scheduled: Phase X (X from 1 to 7), or Process. Concrete
paths identify executable controls. Scheduled and Process describe coverage
that cannot be attributed to an executable control.

Preserve prior decision text and record a decision revision in a dated
Amendment section. Add a dated lifecycle callout to superseded or deprecated
records. Explain the effect on the current decision and link the controlling
record when one exists.
-->

## 1. Context & Problem Statement

_Describe the background, architectural context, and the specific technical or business problem this decision addresses._

## 2. Decision Drivers & Constraints

_List the primary criteria driving this decision (e.g., performance, developer velocity, cost, security, compliance)._

- **Driver 1:**
- **Driver 2:**

## 3. Options Considered

### Option 1: [Name of Option 1]

- **Overview:** Brief description.
- **Pros:**
  - ✅ ...
- **Cons:**
  - ❌ ...

### Option 2: [Name of Option 2 - Selected]

- **Overview:** Brief description.
- **Pros:**
  - ✅ ...
- **Cons:**
  - ❌ ...

## 4. Decision Outcome

- **Chosen Option:** Option 2
- **Justification:** Explain why this option was chosen over the others based on the decision drivers.

## 5. Consequences & Trade-offs

- **Positive Impact:** What becomes easier or better?
- **Negative Impact / Technical Debt:** What liabilities or trade-offs are accepted?
- **Mitigation Strategy:** How will we monitor or manage those trade-offs?

## 6. Implementation & Verification

- **Affected Repositories / Services:**
- **Verification Plan:** How will this decision be validated in tests or CI/CD?
