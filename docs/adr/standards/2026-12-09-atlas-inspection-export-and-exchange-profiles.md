# ADR-STANDARDS-20261209-atlas-inspection-export-and-exchange-profiles: Atlas Inspection Binders, TMF Exchange Profile, and Core USDM/FHIR Spine Binding

- **ID:** ADR-STANDARDS-20261209-atlas-inspection-export-and-exchange-profiles
- **Date:** 2026-12-09
- **Last-Revised:** 2026-12-09
- **Status:** Accepted
- **Category:** standards
- **Scope:** Atlas, Core
- **GxP-Impact:** 21 CFR Part 11, ICH E6(R3), Data Integrity
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-049, ADR-2186, ADR-2256, ADR-2414, ADR-2454, ADR-2473, ADR-2476, ADR-2517, ADR-2548
- **Enforced-By:** Scheduled: Phase 5
- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

Under `PRD-SYS-001`, `ADR-2414` and `ADR-2186` establish Atlas document archival endpoints and object-storage envelope security, while `ADR-2473` and `ADR-2476` pin USDM v4 protocol design import in Core/Blueprint. Three Atlas exchange and inspection ambiguities remain open:

- **`ATLA-AMB-713`:** Choice between read-only inspection access and portable copies, pickup authorization after post-completion revocation, mixed-access behavior, receipt tracking, and cancellation vs. completion semantics.
- **`ATLA-AMB-715`:** Exact external eTMF repository exchange profile, mappings, transfer trust, interface negotiation, and compatible versions.
- **`ATLA-AMB-720`:** Responsibility split between Core's shared USDM/FHIR spine and Atlas's trial operations and filing projections.

## 2. Decision Drivers & Constraints

- **Fail-Closed Pickup Authorization (`ADR-2548`):** Revoking access to any artifact included in a generated portable export must prevent unauthorized pickup.
- **Standards-Based TMF Interoperability (`ADR-049`):** External sponsor/CRO eTMF exchanges must use a pinned, verifiable standard rather than ad-hoc zip dumps.
- **Core Spine Ownership (`K-SCOPE-1`):** Core owns canonical study/site/protocol identities and FHIR/USDM profiles; Atlas owns trial operations and filing projections over typed Core IDs.

## 3. Options Considered

### Option 1: Static Pre-Signed Export URLs and Unpinned Custom Exchange Formats

- **Overview:** Issue long-lived pre-signed download links at export completion and accept arbitrary partner TMF folder layouts.
- **Pros:**
  - ✅ Simpler download and partner onboarding.
- **Cons:**
  - ❌ Cannot enforce post-completion revocation at pickup time and produces brittle, unverifiable TMF transfers.

### Option 2: Dual Inspection/Portable Modes with Pickup Recheck, Pinned TMF EMS v1.0, and Core Spine Binding (Selected)

- **Overview:** Support both time-bounded read-only inspection views and Merkle-verified portable PDF/A binders with pickup-time authorization re-checks; pin CDISC TMF Exchange Mechanism Standard (EMS) v1.0 for external eTMF exchange; keep USDM/FHIR spine ownership in Core.
- **Pros:**
  - ✅ Prevents revoked-artifact leakage at download pickup and records attributable receipt/cancellation evidence.
  - ✅ Establishes deterministic, privilege-separated external TMF transfer contracts.
- **Cons:**
  - ❌ Export pickup requires a live authenticated authorization check before streaming bytes.

## 4. Decision Outcome

- **Chosen Option:** Option 2.
- **Inspection Access vs. Portable Copies (`ATLA-AMB-713`):**
  - **Inspection Access:** Time-bounded, read-only, study/site-scoped auditor grants (`ADR-2548`) with zero mutation rights and attributable view logs.
  - **Portable Copy Binders:** Generated as immutable PDF/A + SHA-256 + Merkle manifest packages (`ADR-2414`, `ADR-2454`). Pickup re-validates caller authorization against **every** included artifact version; if any version's access was revoked after generation, pickup fails closed (`403`) rather than silently redacting the package. Each export records explicit `Completed`, `PickedUp` (with recipient receipt), or `Cancelled` terminal states.
- **External Repository Exchange Profile (`ATLA-AMB-715`):**
  - External eTMF repository exchange pins the **CDISC TMF Exchange Mechanism Standard (EMS) v1.0** bound to the study's pinned DIA TMF Reference Model edition (`v3.3.1`, `ADR-049`).
  - Transfers require signed service credentials / mTLS (`ADR-2256`, `ADR-2517`), manifest SHA-256 verification, idempotent replay handling, and privilege-separated import staging before filing into live binders.
- **Shared USDM/FHIR Spine Boundary (`ATLA-AMB-720`):**
  - `Cadence Core` owns canonical USDM v4 (`ADR-2473`, `ADR-2476`) and FHIR R4 exchange profiles, vocabulary pins, and study/site identifiers.
  - `Cadence Atlas` binds operational projections (sites, greenlight, DOA, monitoring, TMF filings) strictly to Core's typed `StudyId`, `SiteId`, and `ProtocolVersionId` contracts (`K-SCOPE-1`), rejecting incompatible profile editions or unauthorized scopes fail-closed.

## 5. Consequences & Trade-offs

- **Positive Impact:** Delivers inspection-ready binder governance and clean standards alignment for external TMF and USDM/FHIR interoperability.
- **Negative Impact / Technical Debt:** Revoking one artifact in a multi-document export requires regenerating a newly scoped export package.
- **Mitigation Strategy:** Surface clear RFC 7807 diagnostics naming the revocation-triggered invalidation so authorized staff can trigger a fresh scoped export.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `products/atlas/`, `platform/core/`.
- **Verification Plan:** Revoke access to one artifact version after portable export completion and verify pickup denial and receipt/cancellation audit state; run valid, invalid, replay, and privilege-separated round trips against pinned TMF EMS v1.0 and Core USDM/FHIR scope contracts.
