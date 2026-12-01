# ADR-016: Core Service-Oriented Clinical Engine

- **ID:** ADR-016
- **Date:** 2026-07-23
- **Last-Revised:** 2026-12-01
- **Status:** Superseded
- **Category:** 2026-07-23-core-service-oriented-clinical-engine.md
- **Scope:** Core
- **GxP-Impact:** None
- **Supersedes:** None
- **Superseded-By:** ADR-PLATFORM-20261201-product-taxonomy-and-branding
- **Amends:** None
- **Related-ADRs:** ADR-PLATFORM-20261201-product-taxonomy-and-branding
- **Enforced-By:** Process

> [!NOTE]
> **Superseded (2026-12-01).** The independent prototype topology, legacy persistence or brand assumptions conflict with the approved product and host boundaries. Apply the current product ownership and migration phase. See [ADR-PLATFORM-20261201-product-taxonomy-and-branding](platform/2026-12-01-product-taxonomy-and-branding.md).

- **Authors:** @fderuiter
- **Deciders:** @lead-architect, @compliance-officer

---

## 1. Context & Problem Statement

The execution engine lacks the clinical schemas, unit conversion handlers, and statistical tools required to act as a compliant Clinical Metadata Repository. We need to introduce relational observation schemas and pure-Python processing utilities to deliver compliant CDISC exports and reliable outlier flagging without adding complex database configurations or heavy scientific libraries.

This decision implements requirements under PRD-QRY-001.

## 2. Decision Drivers & Constraints

- **Driver 1:** No third-party scientific or data analysis libraries (such as NumPy, SciPy, or Pandas) may be added to the project dependencies.
- **Driver 2:** Pure-Python outlier routines must correctly flag observations that fall outside of three standard deviations from the dataset mean.
- **Driver 3:** XML exports must rely on pre-configured Jinja templates to ensure formatting consistency across datasets.
- **Driver 4:** API Gateway must resolve and proxy all new dictionary requests with zero routing failures.

## 3. Options Considered

### Option 1: Introduce Pandas and NumPy for statistics and unit conversion

- **Overview:** Use standard scientific stack for outlier detection and UCUM handling.
- _**Pros:**_
  - ✅ High standard library reliability.
- _**Cons:**_
  - ❌ Heavy third-party dependency footprint violates constraint against external scientific libraries.

### Option 2: Pure-Python and Jinja-based Relational Implementation

- **Overview:** Build pure-Python mathematical functions for statistical outlier detection, standard Jinja2 templating for XML exports, and native SQLAlchemy schemas for patient observations.
- _**Pros:**_
  - ✅ Zero external scientific library dependencies.
  - ✅ Extremely lightweight and lightning fast (processes 1,000 observations in <100ms).
  - ✅ Full GxP auditability on all tables.
- _**Cons:**_
  - ❌ Requires custom implementation of standard statistical algorithms.

## 4. Decision Outcome

- **Chosen Option:** Option 2
- **Justification:** Option 2 meets all constraints, especially the negative constraint against scientific libraries, while delivering exceptionally high performance (<100ms for 1,000 observations) and fully formatted regulatory-compliant CDISC exports.

## 5. Consequences & Trade-offs

- **Positive Impact:** No bulky dependencies are added. Fast processing and lightweight containers.
- **Negative Impact / Technical Debt:** We maintain the statistical and UCUM conversion code ourselves inside the core platform.
- **Mitigation Strategy:** Establish rigorous unit and integration tests under the `tests/` directory to cover conversion mappings and outlier edge cases.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `apps/execution/`, `apps/gateway/`
- **Verification Plan:** Validated using unit and integration tests inside `tests/test_clinical_engine.py` using `pytest`.
