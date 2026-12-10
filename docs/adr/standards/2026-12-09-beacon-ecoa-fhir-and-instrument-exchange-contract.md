# ADR-STANDARDS-20261209-beacon-ecoa-fhir-and-instrument-exchange-contract: Beacon eCOA FHIR R4 Profile, Instrument Revision Binding, and Receipt Semantics

- **ID:** ADR-STANDARDS-20261209-beacon-ecoa-fhir-and-instrument-exchange-contract
- **Date:** 2026-12-09
- **Last-Revised:** 2026-12-09
- **Status:** Accepted
- **Category:** standards
- **Scope:** Beacon, Core
- **GxP-Impact:** USDM/DDF, Data Integrity
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-116, ADR-2452, ADR-2470, ADR-2472, ADR-2473, ADR-SECURITY-20261130-bind-smart-signing-keys-to-tenant-and-ehr-endpoints-to-study-and-site-scope
- **Enforced-By:** Scheduled: Phase 5
- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

Under `PRD-SYS-001`, `ADR-2472` and `ADR-2473` place canonical USDM v4 protocol definitions in Core/Blueprint, while `ADR-116` governs durable ePRO offline reconciliation. Two Beacon interoperability ambiguities remain open:

- **`BEAC-AMB-706`:** Downstream FHIR R4 mapping lacks an approved profile, pinned version, terminology binding, and validated round-trip contract; USDM design ownership and CDISC exchange boundaries for Beacon are unstated.
- **`BEAC-AMB-716`:** Responsibility split between Core's shared USDM/FHIR spine and Beacon's binding of released protocol/instrument revisions, typed answers, scope, and distinct server receipt statuses.

## 2. Decision Drivers & Constraints

- **One Canonical Design Source (`K-TRUTH-1`, `ADR-2472`):** Beacon consumes immutable released protocol and instrument revisions from Core/Blueprint and never invents an independent study-design schema.
- **Atomic Typed Capture (`BEAC-ADR-702`, `ADR-116`):** Only an authoritative server durable receipt proves eCOA acceptance; unknown revisions, unauthorized scopes, or unsupported vocabulary must fail closed with zero partial acceptance.

## 3. Options Considered

### Option 1: Best-Effort Lenient FHIR Mapping Without Revision Pinning

- **Overview:** Map eCOA answers into unprofiled FHIR `QuestionnaireResponse` JSON using latest instrument definitions and silently coerce unknown codes.
- **Pros:**
  - ✅ Lower initial validation friction.
- **Cons:**
  - ❌ Misattributes answers across instrument amendments and silently corrupts coded eCOA responses.

### Option 2: Core-Owned USDM/FHIR Spine with Pinned SDC FHIR R4 Profile and Exact Revision/Receipt Binding (Selected)

- **Overview:** Keep canonical USDM v4 design ownership in Core/Blueprint, pin Beacon's downstream FHIR R4 exchange to `FHIR R4.0.1` + `HL7 SDC IG v3.0` (`Questionnaire`/`QuestionnaireResponse`), require exact `(protocolVersionId, instrumentRevisionHash)` and pinned terminology (`ADR-2470`), and return distinct typed receipt outcomes.
- **Pros:**
  - ✅ Guarantees deterministic revision attribution, atomic rejection of invalid vocabulary/scopes, and verifiable FHIR R4 round trips.
- **Cons:**
  - ❌ External FHIR consumers must supply pinned profile URLs and handle explicit quarantine/duplicate receipt statuses.

## 4. Decision Outcome

- **Chosen Option:** Option 2.
- **Ownership & USDM/CDISC Boundary (`BEAC-AMB-706`):**
  - `Cadence Core` and `Cadence Blueprint` own canonical USDM v4 protocol/instrument definitions (`ADR-2472`, `ADR-2473`) and CDISC tabulation projections (`SDTM`/`Define-XML`). `Cadence Beacon` consumes released immutable instrument revisions and emits typed participant observations into Core.
- **Pinned FHIR R4 Profile & Terminology (`BEAC-AMB-706`, `BEAC-AMB-716`):**
  - Downstream FHIR exchange pins `FHIR R4.0.1` conforming to **HL7 Structured Data Capture (SDC) IG v3.0** (`Questionnaire` and `QuestionnaireResponse`), using study-pinned code-system versions (`ADR-2470`) and tenant/site-scoped endpoints (`ADR-SECURITY-20261130-bind-smart-signing-keys-to-tenant-and-ehr-endpoints-to-study-and-site-scope`).
- **Revision Binding & Distinct Receipt Semantics (`BEAC-AMB-716`):**
  - Every eCOA submission binds explicitly to `(studyId, siteId, protocolVersionId, instrumentRevisionHash, idempotencyKey)` and typed answer payloads.
  - Server acknowledgement returns a distinct durable receipt status: `Accepted`, `DuplicateReconciled` (idempotent retry returning the original receipt, `ADR-116`), `QuarantinedSupersededVersion` (captured against a superseded instrument revision), or `Rejected` (unknown revision, unauthorized scope, or unsupported vocabulary—failing closed atomically with zero partial persistence).

## 5. Consequences & Trade-offs

- **Positive Impact:** Eliminates silent revision drift and unverified FHIR mapping claims across Beacon eCOA capture and downstream exchange.
- **Negative Impact / Technical Debt:** Partner integrations using non-SDC FHIR payloads require an explicit adapter outside Beacon's core capture contract.
- **Mitigation Strategy:** Validate all FHIR R4 payloads against pinned SDC v3.0 profiles in automated contract tests.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `products/beacon/`, `platform/host/Cadence.Beacon.Portal/`, `packages/kernel/`.
- **Verification Plan:** Run synthetic timed eCOA round-trip tests against the pinned FHIR R4.0.1 / SDC v3.0 profile, and verify atomic rejection (zero partial acceptance) on unknown revision, unauthorized scope, and unsupported vocabulary.
