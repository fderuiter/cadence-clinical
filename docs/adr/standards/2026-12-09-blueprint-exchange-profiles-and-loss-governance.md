# ADR-STANDARDS-20261209-blueprint-exchange-profiles-and-loss-governance: Blueprint Exchange Profiles, Edition Pinning, and Blocking Loss Governance

- **ID:** ADR-STANDARDS-20261209-blueprint-exchange-profiles-and-loss-governance
- **Date:** 2026-12-09
- **Last-Revised:** 2026-12-09
- **Status:** Accepted
- **Category:** standards
- **Scope:** Blueprint, Core
- **GxP-Impact:** USDM/DDF, Data Integrity
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-086, ADR-2315, ADR-2413, ADR-2460, ADR-2463, ADR-2472, ADR-2473, ADR-2476
- **Enforced-By:** Scheduled: Phase 5
- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

Under `PRD-SYS-001`, `ADR-2472`, `ADR-2473`, and `ADR-2476` establish `ProtocolDesign` as the canonical kernel design representation with synchronous USDM v4 and ODM v1.3.2 draft import. Four related Blueprint interoperability ambiguities remain open:

- **`BLUE-AMB-704`:** Exchange interface versions and USDM model editions vary independently without a pinned compatibility and mismatch policy.
- **`BLUE-AMB-708`:** CDISC ODM v1.3.2 import profile boundaries and CDASH bindings lack an explicit metadata-only contract.
- **`BLUE-AMB-714`:** Ownership of USDM vs. FHIR projections in the shared interoperability spine—and whether active FHIR exchange or lossless USDM-to-FHIR mapping is claimed—is undecided.
- **`BLUE-AMB-720`:** Adopted editions, required bindings, and blocking vs. non-blocking mapping losses across USDM, ODM, CDASH, SDTM, and Define-XML are unpinned.

## 2. Decision Drivers & Constraints

- **No Silent Semantic Loss (`ADR-2473`):** Unmapped clinical structures, repeated groups, units, coded responses, annotations, or origins must never be silently dropped.
- **One Canonical Truth (`K-TRUTH-1`, `ADR-2472`):** Exchange formats are versioned boundary projections derived from `ProtocolDesign` and governed `MappingSpecification`s (`ADR-2463`).
- **Explicit Conformance Boundaries:** Do not claim active FHIR exchange or lossless cross-standard round-trips without pinned profiles and independent verification.

## 3. Options Considered

### Option 1: Best-Effort Lenient Parsing Across Unpinned Editions

- **Overview:** Accept arbitrary USDM/ODM/FHIR versions and silently ignore unrecognized elements or extensions.
- **Pros:**
  - ✅ Fewer upfront rejections on heterogeneous partner payloads.
- **Cons:**
  - ❌ Silently corrupts protocol schedules, units, or coded semantics and violates GxP data integrity.

### Option 2: Pinned Tier 1 Exchange Matrix, Core-Owned FHIR Spine, and Explicit Loss Diagnostics (Selected)

- **Overview:** Decouple API version from pinned clinical model editions, restrict Blueprint to pinned USDM/ODM/CDASH/SDTM/Define-XML contracts, keep FHIR spine ownership in Core without claiming lossless USDM-to-FHIR mapping, and classify critical mapping losses as blocking.
- **Pros:**
  - ✅ Deterministic schema validation, transparent loss reporting, and clean Core vs. Blueprint ownership.
- **Cons:**
  - ❌ Requires explicit version upgrades and migration adapters when adopting new CDISC editions.

## 4. Decision Outcome

- **Chosen Option:** Option 2.
- **Decoupled Interface vs. Model Editions (`BLUE-AMB-704`):** HTTP API versions (`/api/v1/...`) are independent of clinical payload model editions. Every import/export declares its exact model edition and profile identifier; unsupported or mismatched editions fail closed (`422`) with RFC 7807 diagnostics (`ADR-086`).
- **Pinned Tier 1 Editions & Profiles (`BLUE-AMB-708`, `BLUE-AMB-720`):**
  - **USDM:** `v4.0` (canonical bidirectional study design exchange, `ADR-2473`, `ADR-2476`).
  - **CDISC ODM:** `v1.3.2` metadata-only profile (`Study`/`MetaDataVersion`, forms, item groups, items, code lists) bound to **CDASHIG v2.2** via `ConceptRef` (`ADR-2476`); clinical subject data in Blueprint ODM imports is rejected, and unrecognized vendor extensions fail closed unless declared ignorable by profile.
  - **SDTM-IG & Define-XML:** `SDTM-IG v3.4` and `Define-XML v2.1` are downstream tabulation projections generated from governed `MappingSpecification`s (`ADR-2463`, `ADR-2413`).
- **Shared USDM/FHIR Spine Boundary (`BLUE-AMB-714`):** `Cadence Core` owns the shared USDM/FHIR interoperability spine. Blueprint supplies versioned `ProtocolDesign` inputs (`ADR-2472`) and does not claim active FHIR clinical exchange or lossless USDM-to-FHIR round-tripping in Tier 1; any future FHIR `ResearchStudy`/`PlanDefinition` projection requires a pinned FHIR R4 profile and independent conformance tests.
- **Blocking Loss Governance (`BLUE-AMB-720`):** Round-trip exports and imports emit a structured loss manifest covering repeated groups, units, coded responses, annotations, and origins. Loss of core clinical semantics (study arms, epochs, visits, timing anchors, coded concepts, eligibility criteria, or required units) is **blocking** and rejects commit; non-semantic presentation metadata losses are explicitly disclosed in the diagnostic report.

## 5. Consequences & Trade-offs

- **Positive Impact:** Provides a clear, testable interoperability contract for Tier 1 Blueprint and prevents silent data truncation.
- **Negative Impact / Technical Debt:** Legacy USDM v2/v3 payloads (`ADR-2315`) require explicit migration transformation rather than direct Blueprint ingestion.
- **Mitigation Strategy:** Maintain versioned schema fixtures and negative round-trip tests in CI for every pinned edition.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `products/blueprint/`, `packages/ddf/`, `packages/kernel/`.
- **Verification Plan:** Verify round-trip fixtures for USDM v4.0, ODM v1.3.2 metadata-only + CDASH v2.2, and SDTM v3.4 / Define-XML v2.1 projections, plus negative tests rejecting unsupported editions, unpinned extensions, missing references, and blocking semantic losses.
