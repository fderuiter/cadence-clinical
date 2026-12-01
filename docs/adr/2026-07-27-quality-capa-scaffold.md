# ADR-047: Quality & CAPA Foundation and Domain Models

- **ID:** ADR-047
- **Date:** 2026-07-27
- **Last-Revised:** 2026-12-01
- **Status:** Amended
- **Category:** 2026-07-27-quality-capa-scaffold.md
- **Scope:** Assure
- **GxP-Impact:** 21 CFR Part 11, ICH E6(R3)
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-PLATFORM-20261201-product-taxonomy-and-branding
- **Enforced-By:** Scheduled: Phase 4

> [!NOTE]
> **Amended (2026-12-01).** The [dated amendment](#amendment-2026-12-01) defines how to apply this decision.

> [!NOTE]
> Partly superseded by [ADR-2610](2026-10-15-scaffold-services-become-modules-merge-or-are-deleted.md): quality runs as a module in the composition host instead of a separate service (#5376). The feature decisions below stand.

- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

The Cadence Clinical platform requires a robust, compliant, and isolated Quality & CAPA subsystem to handle protocol deviation management, Root Cause Analysis (RCA), and Corrective and Preventive Actions (CAPA) tracking. To support 21 CFR Part 11 auditing regulations and avoid database schema leakage across bounds, we need to create a dedicated FastAPI microservice package (`apps/quality/`) with its own isolated database persistence managers and domain schema definitions.

This decision implements requirements under Trace-7.

## 2. Decision Drivers & Constraints

- **Driver 1 (Compliance):** Strict FDA 21 CFR Part 11 compliance requires mandatory change justification reasons, explicit versioning, creation metadata, and an append-only audit trail logging mechanism.
- **Driver 2 (Database Isolation):** Bounded contexts must be strictly decoupled; hence, Quality schemas and operational connections must be separate from CTMS and trial execution databases.
- **Driver 3 (Traceability):** Relational integrity must connect Deviation, Root Cause Analysis, and CAPA records with explicit SQLite/PostgreSQL foreign key constraints.

## 3. Options Considered

### Option 1: Shared Database Schema with CTMS

Incorporate deviation and CAPA management directly into the CTMS database and microservice.

- Pros:
  - ✅ Less microservice configuration.
- Cons:
  - ❌ Increases coupling between operations (CTMS) and quality assurance workflows.
  - ❌ Harder to scale or deploy the Quality system independently.

### Option 2: Standalone Quality Service with Isolated Persistence (Selected)

Establish a separate FastAPI service under `apps/quality/` with its own `QualityDatabaseManager` and separate SQLAlchemy 2.0 tables for Deviation, RCA, CAPARecord, and QualityAuditLog.

- Pros:
  - ✅ Clean microservice boundaries.
  - ✅ Isolated database connections using environment variables (`QUALITY_DATABASE_URL`).
  - ✅ Enforced database-level relationships and foreign key referential integrity.
- Cons:
  - ❌ Minimal operational overhead of an additional microservice setup.

## 4. Decision Outcome

- **Chosen Option:** Option 2
- **Justification:** Option 2 delivers perfect boundary isolation, making it straightforward to audit the Deviation → RCA → CAPA lifecycle without side effects on CTMS or trial execution models. It is fully aligned with our architectural principles.

## 5. Consequences & Trade-offs

- **Positive Impact:** Decoupled, highly cohesive, easily maintainable code. Perfect compliance with regulatory needs for mutable records using traceability fields and a separate append-only QualityAuditLog ledger.
- **Negative Impact / Technical Debt:** Requires separate deployment configuration.
- **Mitigation Strategy:** Decouple standard API authentication and gateways, using consistent GatewayAuthMiddleware setup.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `apps/quality/`
- **Verification Plan:** Unit and integration testing verifying the database initialization, table creation, referential integrity cascading, and `/health` status endpoint access.

## Amendment (2026-12-01)

Keep the deviation, root-cause and CAPA workflow in Assure. Assure projects lock readiness and Core authorizes and enforces clinical locks.

See the [Product Taxonomy and Branding ADR](platform/2026-12-01-product-taxonomy-and-branding.md) for product ownership and migration gates. References to the earlier implementation document the original decision.
