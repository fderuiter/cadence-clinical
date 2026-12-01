# ADR-118: Chronological Date Validation and Visit Date Constraints in SDTM Models

- **ID:** ADR-118
- **Date:** 2026-08-11
- **Last-Revised:** 2026-12-01
- **Status:** Amended
- **Category:** 2026-08-11-chronological-sdtm-date-validation.md
- **Scope:** Cross-Cutting
- **GxP-Impact:** Data Integrity
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-PLATFORM-20261201-product-taxonomy-and-branding
- **Enforced-By:** Scheduled: Phase 4

> [!NOTE]
> **Amended (2026-12-01).** The [dated amendment](#amendment-2026-12-01) defines how to apply this decision.

- **Authors:** @jules
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

To prevent silent clinical data loss and maintain strict compliance with GxP and FDA standards, the clinical dataset transformation pipeline must robustly validate temporal relationships between dates. Specifically:

1. Subject Visit start dates (`SVSTDTC` in `SDTMRecordSV`) must be strictly required, and non-empty.
2. In domains with start and end dates (such as Adverse Events `AE`, Concomitant Medications `CM`, and Subject Visits `SV`), the end date must not chronologically precede the start date if both are provided.
3. Observations must be correctly partitioned between domains (e.g. Adverse Events `AE` must not be misclassified as Demographics `DM`).

This decision establishes how these chronological constraints are model-validated and enforced in our SDTM domain models.

This addresses clinical mapping and validation fidelity under PRD-CRF-006.

## 2. Decision Drivers & Constraints

- **Regulatory Compliance:** Under GxP and 21 CFR Part 11, missing visit start dates or chronological end dates before start dates represent severe validation failures.
- **Traceability:** Maintain correct mapping paths from verbatim CDASH to target SDTM datasets, in accordance with Trace-24 / PRD-CRF-006.
- **Data Integrity:** Prevent invalid dates from persisting in our relational database ledger.

## 3. Options Considered

### Option 1: Database-Level Constraints (Postgres CHECK constraints)

Add CHECK constraints directly to Postgres to enforce date ranges.

- _**Pros:**_
  - ✅ High reliability at the storage layer.
- _**Cons:**_
  - ❌ Difficult to support dynamic or flexible schema changes.
  - ❌ Validation fails late (at save time) rather than during API ingestion/mapping validation.

### Option 2: Pydantic Model-Level Validators (Selected)

Add model-level validators (`@model_validator(mode="after")`) to `SDTMRecordAE`, `SDTMRecordCM`, and `SDTMRecordSV`.

- _**Pros:**_
  - ✅ Fail-fast: Rejects invalid date pairs during the mapping and conversion pipeline before database interaction.
  - ✅ Flexible: Handles standard/partial ISO 8601 strings cleanly.
  - ✅ Reusable: Fully integrated with Pydantic's typing and validation system.
- _**Cons:**_
  - ❌ Adds slight overhead during parsing (mitigated by highly-optimized string digit comparison).

## 4. Decision Outcome

- **Chosen Option:** Option 2
- **Justification:** Implementing Pydantic model-level validators ensures robust, early validation of SDTM chronological dates. It also aligns perfectly with our existing schema definitions in `apps/execution/domain/sdtm/sdtm_models.py`.

## 5. Consequences & Trade-offs

- **Positive Impact:** Invalid chronological ranges (e.g., end dates before start dates) are cleanly caught and rejected with descriptive ValidationError messages. Visit start dates are strictly enforced.
- **Negative Impact / Technical Debt:** Requires keeping string validation clean and robust against various ISO 8601 partial representations.
- **Mitigation Strategy:** Extract digits to compare equivalent-precision strings cleanly without fully parsing incomplete dates as datetime objects.

## 6. Implementation & Verification

- **Affected Repositories / Services:**
  - `apps/execution/domain/sdtm/sdtm_models.py` (Add model validators, enforce `SVSTDTC` required)
  - `apps/execution/services/sdtm_mapper.py` (Refactor mappings and domains)
- **Verification Plan:**
  - Enforce via automated validation scripts (`uv run python scripts/validate_adrs.py`).
  - Unit and integration testing via `pytest apps/execution/tests/test_sdtm_mapper.py`.

## Amendment (2026-12-01)

Keep isolation of private clinical attributes at the data boundary. Export sanitized projections only through authorized contracts and preserve reproducible de-identification transformations.

See the [Product Taxonomy and Branding ADR](platform/2026-12-01-product-taxonomy-and-branding.md) for product ownership and migration gates. References to the earlier implementation document the original decision.
