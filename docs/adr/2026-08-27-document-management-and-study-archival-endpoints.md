# ADR-2414: Exposing Document Storage and Study Archival REST Endpoints

- **ID:** ADR-2414
- **Date:** 2026-08-27
- **Last-Revised:** 2026-12-01
- **Status:** Amended
- **Category:** legacy
- **Scope:** Atlas
- **GxP-Impact:** None
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-PLATFORM-20261201-product-taxonomy-and-branding
- **Enforced-By:** Scheduled: Phase 4
  Also known as: ADR-118 (former number)

- **Authors:** @jules
- **Deciders:** @fderuiter, @reviewer

---

## 1. Context & Problem Statement

To support the frontend Vue 3 SPA document manager view and let authorized auditors and study managers access regulated trial records, we need REST API endpoints for document upload, metadata indexing, version history browsing, watermarked PDF/file download, and background study archival package generation. These must adhere to 21 CFR Part 11 auditing and GxP standards.

This decision implements requirements under PRD-SYS-001.

## 2. Decision Drivers & Constraints

- **Driver 1 (Compliance):** Enforce strict role-based access control (RBAC) permissions (`documents:read`, `documents:write`, and `archive:export`) registered as first-class permissions.
- **Driver 2 (Auditability):** Record GxP-compliant audit logs with action `DOCUMENT_VIEW` during content downloads.
- **Driver 3 (Usability & Safety):** Dynamically watermark downloads for auditors to prevent unauthorized propagation, and perform ZIP packaging asynchronously via background tasks.

## 3. Options Considered

### Option 1: In-database BLOB storage

- **Overview:** Save document binary contents in the primary database.
- _**Pros:**_
  - ✅ Simplifies transactions.
- _**Cons:**_
  - ❌ Increases database footprint significantly.

### Option 2: Microservice-isolated in-memory storage & dynamic watermarking

- **Overview:** Expose a dedicated Documents router under the execution microservice using format-agnostic watermarking and background tasks for archival, referencing core Pydantic v2 schemas.
- _**Pros:**_
  - ✅ Lightweight, format-agnostic, and self-contained.
  - ✅ Seamless integration with `AuditLog` table and `GatewayAuthMiddleware`.
- _**Cons:**_
  - ❌ Relies on memory buffers for large files (mitigated via streaming responses).

## 4. Decision Outcome

- **Chosen Option:** Option 2
- **Justification:** Choosing Option 2 isolates the document management routing cleanly while leveraging the existing GxP audit trail and gateway security middleware.

## 5. Consequences & Trade-offs

- **Positive Impact:** Secure, format-agnostic copy watermarking and robust 21 CFR Part 11 audit logging of view actions.
- **Negative Impact / Technical Debt:** Memory-based caching is transient across app restarts (to be persisted to S3/LocalStorage provider in production).
- **Mitigation Strategy:** Local unit and integration tests under `tests/test_document_router.py` verify all states and persistence boundaries.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `apps/execution/presentation/routers/documents.py`, `apps/etmf/presentation/routers/archive.py`, `packages/core-models/storage/document_models.py`, `packages/security/permissions.py`
- **Verification Plan:** Verified via `tests/test_document_router.py` covering uploads, watermarked downloads, audit trail generation, and background archival jobs.

## Amendment (2026-12-01)

Keep tenant-scoped evidence durability and idempotent reconciliation. Use the owning product schema and Core's scoped evidence and audited write contracts. Beacon verifies participant scope on each retry.

See the [product taxonomy and roadmap](platform/2026-12-01-product-taxonomy-and-branding.md).
