# ADR-COMPLIANCE-20261209-atlas-retention-legal-hold-and-regulatory-applicability: Atlas Regulatory Applicability Profiles, Legal Hold Precedence, and Audit Survival

- **ID:** ADR-COMPLIANCE-20261209-atlas-retention-legal-hold-and-regulatory-applicability
- **Date:** 2026-12-09
- **Last-Revised:** 2026-12-09
- **Status:** Accepted
- **Category:** compliance
- **Scope:** Atlas, Core
- **GxP-Impact:** 21 CFR Part 11, ICH E6(R3), Data Integrity
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-098, ADR-2258, ADR-2414, ADR-2449, ADR-2454
- **Enforced-By:** Scheduled: Phase 5
- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

Under `PRD-SYS-001`, `ADR-098` defines regulatory compliance profiles for eTMF/eISF data handling, `ADR-2414` exposes study archival endpoints, and `ADR-2258` restricts cascade deletes onto audit trails and regulated children. Two Atlas compliance ambiguities remain open:

- **`ATLA-AMB-707`:** Intended use, jurisdictional scope, retention basis, and effective regulatory control applicability must be explicitly bound before making regulated claims.
- **`ATLA-AMB-714`:** Retention periods, legal-hold precedence over scheduled disposition, restore location, cutoff semantics, and audit-trail survival after disposition require a binding decision.

## 2. Decision Drivers & Constraints

- **Regulatory Retention Floors:** Clinical trial essential documents must meet jurisdictional minimums (e.g., 25 years under EU CTR 536/2014, FDA 21 CFR 312.62, ICH E6(R3)).
- **Fail-Closed Legal Hold Precedence:** Uncertain or unconfirmed hold propagation must never permit premature destruction of regulated trial evidence.
- **Immutable Provenance (`ADR-2258`, `ADR-2449`):** Disposition of expired document payloads must never erase or break the Merkle-chained audit record of their lifecycle.

## 3. Options Considered

### Option 1: Implicit Default Retention and Best-Effort Hold Checks

- **Overview:** Apply a single hardcoded retention window and proceed with disposition if a hold service times out.
- **Pros:**
  - ✅ Minimal configuration overhead.
- **Cons:**
  - ❌ Violates jurisdictional retention laws and risks spoliation of evidence under active legal hold.

### Option 2: Versioned Study Regulatory Profiles, Positive Hold Clearance, and Audit-Preserving Disposition (Selected)

- **Overview:** Bind every Atlas study to an explicit versioned regulatory applicability profile (`ADR-098`), require positive confirmation of zero active legal holds before disposition, restore archives to their original scoped location with verified hashes, and preserve Merkle audit lineage permanently.
- **Pros:**
  - ✅ Eliminates ambiguous regulatory claims and prevents unlawful disposition under hold.
  - ✅ Guarantees verifiable restore fidelity and unbroken audit chains.
- **Cons:**
  - ❌ Requires explicit study compliance profile selection prior to regulated site activation.

## 4. Decision Outcome

- **Chosen Option:** Option 2.
- **Regulatory Applicability & Intended Use (`ATLA-AMB-707`):**
  - Every Atlas study declares an explicit, versioned regulatory compliance profile (`ADR-098`: applicable jurisdictions, controlling editions of `21 CFR Part 11`, `ICH E6(R3)`, `EU Annex 11`, `EU CTR 536/2014`, `GDPR/HIPAA`, and retention schedule floor) attested prior to site greenlight activation.
  - Regulated compliance claims apply strictly to studies operating under an active, attested profile.
- **Retention, Legal Hold, Restore & Audit Survival (`ATLA-AMB-714`):**
  - **Hold Precedence:** Active legal or regulatory holds unconditionally block scheduled retention disposition. Before any disposition executes, every custodian must positively confirm zero active holds; any timeout or uncertain hold state **fails closed** and aborts disposition.
  - **Restore Location & Fidelity:** Restoring an archived study or document returns it to its original `(tenantId, studyId, siteId)` scope with intact SHA-256 content hashes (`ADR-2454`) and original classification metadata.
  - **Audit Survival:** Merkle-chained audit entries (`ADR-2449`, `ADR-2258`) and disposition certificates survive payload disposition permanently so historical custody and authorized destruction remain independently verifiable.

## 5. Consequences & Trade-offs

- **Positive Impact:** Provides inspection-ready retention governance and eliminates legal-hold race hazards.
- **Negative Impact / Technical Debt:** Requires maintaining a custodian hold-clearance registry and retention-profile catalog.
- **Mitigation Strategy:** Automate hold-clearance verification checks in the Atlas archival disposition job before any payload purge executes.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `products/atlas/`, `packages/kernel/`.
- **Verification Plan:** Exercise placing a legal hold immediately before a retention cutoff, simulate an unreachable hold custodian (confirming fail-closed abort), restore an archived artifact to its original scope, and verify hash and Merkle audit continuity post-disposition.
