# ADR-STANDARDS-20261209-blueprint-conformance-validation-and-rule-provenance: Blueprint Conformance Validation and Versioned Rule Provenance

- **ID:** ADR-STANDARDS-20261209-blueprint-conformance-validation-and-rule-provenance
- **Date:** 2026-12-09
- **Last-Revised:** 2026-12-09
- **Status:** Accepted
- **Category:** standards
- **Scope:** Blueprint, Core
- **GxP-Impact:** USDM/DDF, Data Integrity
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-2254, ADR-2454, ADR-2461, ADR-2462, ADR-2501, ADR-2624
- **Enforced-By:** Scheduled: Phase 5
- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

Under `PRD-SYS-001`, `ADR-2254`, `ADR-2461`, and `ADR-2462` establish Core's unified versioned rule language and immutable `ValidationRun` findings, and `ADR-2501` enforces DDF form accessibility checks. However, `BLUE-AMB-709` notes that template validation is visible while CDISC CORE engine invocation and versioned rule provenance for Blueprint conformance claims remain unconfirmed.

## 2. Decision Drivers & Constraints

- **Verifiable Conformance Claims (`ADR-2462`, `ADR-2501`):** A passing validation report must prove the exact engine, rule-pack version, and protocol revision evaluated—never an unversioned or fabricated pass.
- **Deterministic Offline/CI Execution:** Blueprint validation must run deterministically inside Cadence without unpinned external network dependencies.

## 3. Options Considered

### Option 1: Implicit Unversioned Template Validation Claiming CDISC CORE Conformance

- **Overview:** Run local structural checks and label passing designs as CDISC CORE conformant without recording engine or rule-set versions.
- **Pros:**
  - ✅ Zero integration overhead.
- **Cons:**
  - ❌ Misrepresents conformance evidence and violates GxP traceability.

### Option 2: Native Versioned Rule-Packs Primary with Explicit Pinned CORE Adapter Provenance (Selected)

- **Overview:** Execute Blueprint structural and semantic checks via Core's unified versioned rule engine (`ADR-2254`, `ADR-2461`) producing immutable `ValidationRun` records (`ADR-2462`); treat CDISC CORE as an optional, explicitly version-pinned adapter whose outputs are required before any CORE conformance claim is made.
- **Pros:**
  - ✅ Every validation finding is reproducibly bound to `(protocolVersionHash, engineVersion, rulePackVersion)`.
  - ✅ Clearly separates native Cadence validation from external CDISC CORE certification.
- **Cons:**
  - ❌ Requires explicit rule-pack version pinning and adapter registration before emitting CORE conformance badges.

## 4. Decision Outcome

- **Chosen Option:** Option 2.
- **Primary Validation Path (`BLUE-AMB-709`):** Blueprint validates protocol designs, templates, and DDF form outputs using Core's unified rule engine (`ADR-2254`, `ADR-2461`, `ADR-2501`, `ADR-2624`). Every run persists an immutable `ValidationRun` (`ADR-2462`) recording `protocolVersionHash`, `engineName`, `engineVersion`, `rulePackVersion`, and individual finding severities (`Error`, `Warning`, `Info`).
- **CDISC CORE Boundary:** CDISC CORE is **not** assumed to be implicitly active. Any CDISC CORE conformance claim requires invoking a pinned CORE engine and rule-set release through an explicit validation adapter and storing its signed output as an immutable `Artifact` (`ADR-2454`) linked to the exact `ProtocolVersion` hash.

## 5. Consequences & Trade-offs

- **Positive Impact:** Eliminates ambiguous conformance claims and ensures full auditability of validation findings across protocol amendments.
- **Negative Impact / Technical Debt:** External CDISC CORE container/CLI integration remains an explicit opt-in capability to be qualified separately.
- **Mitigation Strategy:** Display the exact `engineName` and `rulePackVersion` on every Blueprint validation summary and export manifest.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `products/blueprint/`, `packages/kernel/`, `packages/ddf/`.
- **Verification Plan:** Verify that Blueprint validation runs record exact `(protocolVersionHash, engineVersion, rulePackVersion)`, fail closed on missing rule-pack pins, and never emit a CDISC CORE conformance claim without a linked pinned CORE `ValidationRun` artifact.
