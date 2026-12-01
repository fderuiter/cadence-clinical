# ADR-2348: Expose Authenticated SDTM/ADaM Dataset-JSON Export Endpoints

- **ID:** ADR-2348
- **Date:** 2026-08-08
- **Last-Revised:** 2026-12-01
- **Status:** Deprecated
- **Category:** 2026-08-08-expose-authenticated-sdtm-adam-dataset-json-export-endpoints.md
- **Scope:** Cross-Cutting
- **GxP-Impact:** None
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-PLATFORM-20261201-product-taxonomy-and-branding
- **Enforced-By:** Process

> [!NOTE]
> **Deprecated (2026-12-01).** This cross-domain export prototype is outside current pilot scope. The phase roadmap governs any disposition of the existing interop modules. See the [product taxonomy and roadmap](platform/2026-12-01-product-taxonomy-and-branding.md).

Also known as: ADR-059 (former number)

- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

The platform requires a validated, authenticated mechanism within the execution-service to query clinical source rows and export them as conformant CDISC Dataset-JSON 1.0.0 format documents for biostatistical analysis. This covers SDTM domains (DM, AE, VS, LB, MH), ADaM datasets (ADSL, ADAE, ADVS), and full study-wide multi-dataset bundles.

This decision implements requirements under Trace-8.

## 2. Decision Drivers & Constraints

- **GxP Compliance & 21 CFR Part 11 Traceability:** Every export execution must participate in existing audit context conventions, and every export transaction must be logged.
- **CDISC Dataset-JSON 1.0.0 Validation:** Schema, keys, and relational/demographic cross-dataset consistency must be validated before returning any payload.
- **Security boundaries:** GatewayAuthMiddleware must protect all export endpoints against unauthenticated access.

## 3. Options Considered

### Option 1: On-the-fly serialization without database logging

- **Overview:** Build endpoints that transform and serialize clinical data dynamically on demand but do not persist any history of the export event.
- _**Pros:**_ Simplest implementation, no database table required.
- _**Cons:**_ Violates GxP trace constraints. If data is exported, the clinical trial audit log must record who performed the export and whether it succeeded or failed.

### Option 2: Transactional database logging via BiostatExport (Selected)

- **Overview:** Build a dedicated `BiostatExport` database model extending `AuditedModel` to log all exports, with extraction helper pipelines bridging the gap between raw data models, pure derivations, and the strict Dataset-JSON validator.
- _**Pros:**_ Ensures full compliance, secure authenticated endpoints, robust error logging, and schema conformance validations.
- _**Cons:**_ Additional table definition and database migration.

## 4. Decision Outcome

- **Chosen Option:** Option 2
- **Justification:** Choosing Option 2 guarantees that every biostatistical export execution participates in the database's GxP and audit trail conventions. It allows the system to log the success or failure status and specific error messages of validations.

## 5. Consequences & Trade-offs

- **Positive Impact:** Robust clinical export capabilities validated by strict Pydantic structures. Fully traceable exports logged transactionally.
- **Negative Impact / Technical Debt:** Requires maintenance of the `BiostatExport` table.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `apps/execution/`
- **Verification Plan:** Verified locally and in CI via standard integration tests in `tests/test_biostat_exports.py` covering SDTM, ADaM, bundle exports, and validation failure handling.
