# ADR-2159: PostgreSQL Migration for Regulatory Services

- **ID:** ADR-2159
- **Date:** 2026-08-05
- **Last-Revised:** 2026-12-01
- **Status:** Amended
- **Category:** legacy
- **Scope:** Core
- **GxP-Impact:** 21 CFR Part 11
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-PLATFORM-20261201-product-taxonomy-and-branding
- **Enforced-By:** tests/architecture/ModuleBoundaryTests.cs

> [!NOTE]
> The 2026-12-01 amendment below governs target implementation. Earlier sections record the original decision and its implementation context.

- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

Regulatory services store clinical trial audit logs, investigator PII, and protocol deviations in unencrypted SQLite database files inside the running containers, exposing sensitive GxP data to unauthorized host access. SQLite also fails to support native database session variables for reliable, transaction-linked identity auditing. To secure clinical data and keep legally binding audit logs, we must deploy dedicated PostgreSQL container instances for the eTMF, CTMS, and Quality & CAPA services, bound to encrypted host folders, and propagate user context inside SQL write transactions.

This decision implements requirements under PRD-SYS-001.

## 2. Decision Drivers & Constraints

- Secure sensitive clinical, compliance, and PII data at rest using operating system-level encrypted disks/volumes.
- Prevent unauthorized host access to relational data inside running containers.
- Enforce native, transaction-linked identity auditing at the database level.
- Standardize on production-grade PostgreSQL with active connection pooling.

## 3. Options Considered

### Option 1: **Option A (Selected):** Provision three dedicated PostgreSQL container instances in Docker Compose for eTMF, CTMS, and Quality services, using asyncpg drivers, active connection pools, host-level encrypted directory bindings, and propagation of active user identity contexts into Postgres session variables.

- **Overview:** **Option A (Selected):** Provision three dedicated PostgreSQL container instances in Docker Compose for eTMF, CTMS, and Quality services, using asyncpg drivers, active connection pools, host-level encrypted directory bindings, and propagation of active user identity contexts into Postgres session variables.
- _**Pros:**_
  - ✅ Satisfies architectural requirements
- _**Cons:**_
  - ❌ Requires implementation and maintenance overhead

### Option 2: **Option B:** Maintain local SQLite database files and use application-level encryption layers. (Rejected due to high application schema maintenance overhead, lack of native session variables, and vulnerability to key leakage).

- **Overview:** **Option B:** Maintain local SQLite database files and use application-level encryption layers. (Rejected due to high application schema maintenance overhead, lack of native session variables, and vulnerability to key leakage).
- _**Pros:**_
  - ✅ Satisfies architectural requirements
- _**Cons:**_
  - ❌ Requires implementation and maintenance overhead

## 4. Decision Outcome

- **Chosen Option:** Option A because it fully satisfies GxP and regulatory audit requirements (PRD-SYS-001) while leveraging standard system architecture and native PostgreSQL transaction logs.
- **Justification:** Selected as primary architectural approach.

## 5. Consequences & Trade-offs

- **Positive:**
  - 100% data isolation for eTMF, CTMS, and Quality databases.
  - Native, untamperable audit logs with database-session user contexts.
  - Active connection pooling (size 10, overflow 20) prevents concurrent transaction blockages.
- **Negative:**
  - Slightly higher container/infra overhead compared to SQLite files.

## 6. Implementation & Verification

- Docker Compose updated with dedicated PostgreSQL container definitions.
- `packages/database/__init__.py` updated to propagate user credentials directly to database session context on every transactional write route.
- `scripts/reset_db.py` updated to handle PostgreSQL resets and migrations concurrently.
- Verified using existing and updated test suites.

## Amendment (2026-12-01)

PostgreSQL is the regulated persistence standard. Use one schema per product with explicit grants and no cross-schema SQL joins.

See the [Product Taxonomy and Branding ADR](platform/2026-12-01-product-taxonomy-and-branding.md) for target ownership and migration sequencing.
