# ADR-PLATFORM-20270102-atlas-rls-blob-store-part11-signoff-and-tmf-completeness: PostgreSQL RLS Essential Document Blob Store, 21 CFR Part 11 Sign-Off, and DIA TMF Completeness Enforcement in Atlas

- **ID:** ADR-PLATFORM-20270102-atlas-rls-blob-store-part11-signoff-and-tmf-completeness
- **Date:** 2027-01-02
- **Last-Revised:** 2027-01-02
- **Status:** Accepted
- **Category:** platform
- **Scope:** Atlas
- **GxP-Impact:** 21 CFR Part 11, Blinding/RLS, Data Integrity
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-PLATFORM-20261202-gxp-product-audited-write-transaction, ADR-PLATFORM-20261210-per-schema-typed-merkle-audit-and-multi-schema-verifier
- **Enforced-By:** products/atlas/tests/Cadence.Products.Atlas.IntegrationTests/AtlasPersistencePostgresTests.cs, products/atlas/tests/Cadence.Products.Atlas.UnitTests/AtlasDocumentTaxonomyCompletenessTests.cs
- **Authors:** @fderuiter
- **Deciders:** @fderuiter
- **Requirements:** PRD-SYS-001

---

## 1. Context & Problem Statement

Cadence Atlas stores essential clinical trial documents (`ATLA-FEAT-741`, `ATLA-NFR-704`, `ATLA-NFR-705`) in the `atlas` PostgreSQL schema. Prior to this change:

1. **Volatile document bytes:** Essential document payloads were stored in `InMemoryAtlasEssentialDocumentStoragePort`, losing binary content on process restart and bypassing PostgreSQL tenant Row-Level Security (RLS).
2. **Client-asserted approval state:** Filing an essential document defaulted `Status` to an approved-like state and did not block client-supplied signature fields (`Signer`, `SignedAtUtc`, `SignatureReceiptId`) or enforce a server-verified 21 CFR Part 11 sign-off workflow.
3. **Non-authoritative greenlight completeness:** Site greenlight readiness evaluated document readiness using a `documents.Count > 0` check instead of live DIA TMF Reference Model completeness across required site-startup artifacts (`05.02.01`–`05.02.04`).

## 2. Decision Drivers & Constraints

- **Atomic GxP Persistence (`ADR-PLATFORM-20261202-gxp-product-audited-write-transaction`):** Document metadata, binary payload, and Merkle-chained audit records (`ADR-PLATFORM-20261210-per-schema-typed-merkle-audit-and-multi-schema-verifier`) must commit atomically inside `ExecuteGxPProductWriteAsync`.
- **Fail-Closed Tenant Isolation:** All `atlas.*` tables must enforce `FORCE ROW LEVEL SECURITY` scoped by `cadence.tenant_id` under the runtime application role.
- **21 CFR Part 11 Integrity:** E-signatures must be server-verified via `RequireGxPProductSignature`, single-use (`jti` replay protection), bound to the exact document version and SHA-256 content digest, and protected by optimistic concurrency (`VersionIndex`).
- **Tamper-Evident Reads:** Every content download must verify the stored SHA-256 digest in fixed time (`CryptographicOperations.FixedTimeEquals`) and fail closed on mismatch.

## 3. Options Considered

### Option 1: External Object Store with Out-of-Band Metadata Sync

- **Overview:** Store essential document bytes in an external S3-compatible bucket and keep metadata rows in `atlas.atlas_essential_documents`.
- **Pros:**
  - Offloads binary storage from PostgreSQL tablespaces.
- **Cons:**
  - Cannot commit binary payloads atomically with PostgreSQL metadata and Merkle audit entries without a two-phase reconciliation pipeline.
  - Does not inherit PostgreSQL `FORCE ROW LEVEL SECURITY` directly under `cadence.tenant_id`.

### Option 2: PostgreSQL RLS-Protected Blob Table with Server-Verified Part 11 Sign-Off (Selected)

- **Overview:** Add `atlas.atlas_essential_document_blobs` (`AtlasEssentialDocumentBlobRecord`, `IGxPAuditable`) in `AtlasDbContext` with `FORCE ROW LEVEL SECURITY` (`GxPTenantRlsSql.EnableForTenantColumn`), `bytea` payload storage, unique `(tenant_id, storage_key)`, and `DeleteBehavior.Restrict` FK to `atlas.atlas_essential_documents`. Replace `InMemoryAtlasEssentialDocumentStoragePort` with scoped `PostgresAtlasEssentialDocumentStoragePort`, default newly filed documents to `DRAFT`, reject client-asserted signature/approval fields, expose `GET /api/v1/atlas/documents/{documentId:guid}/content` and `POST /api/v1/atlas/documents/{documentId:guid}/sign-off`, and evaluate live DIA TMF completeness in `AtlasGreenlightReadinessEvaluator`.
- **Pros:**
  - Single-transaction atomicity across metadata, binary content, and Merkle audit log entries.
  - Native PostgreSQL forced tenant RLS isolation across all `atlas.*` tables.
  - Server-derived Part 11 sign-off eliminates client-forged approval states.
- **Cons:**
  - Requires enforcing a configurable payload size cap (`Atlas:Documents:MaxPayloadBytes`, 25 MiB default) to bound PostgreSQL row sizes.

## 4. Decision Outcome

- **Chosen Option:** Option 2.
- **Justification:** Storing bounded essential document blobs in `atlas.atlas_essential_document_blobs` guarantees atomic GxP persistence, enforces tenant RLS at the database layer, enables fixed-time SHA-256 verification on every download, and anchors 21 CFR Part 11 sign-off and DIA TMF completeness on authoritative database state.

## 5. Consequences & Trade-offs

- **Positive Impact:** Essential documents survive restarts, remain tenant-isolated under PostgreSQL RLS, fail closed on byte tampering or version conflict (`409 ATLAS.DOCUMENT_VERSION_CONFLICT`), and block site greenlight until required DIA TMF artifacts (`05.02.01`–`05.02.04`) are complete.
- **Negative Impact / Technical Debt:** Large binary payloads above 25 MiB (`Atlas:Documents:MaxPayloadBytes`) are rejected with HTTP `413` (`ATLAS.DOCUMENT_PAYLOAD_TOO_LARGE`) until an external WORM object-store adapter with durable transactional receipts is introduced.
- **Mitigation Strategy:** Keep storage behind `IAtlasEssentialDocumentStoragePort` so future WORM object storage adapters can be introduced without changing domain services or HTTP contracts.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `products/atlas/Cadence.Products.Atlas` (`AtlasDbContext`, `AtlasEntities`, migration `20270102065432_AddAtlasEssentialDocumentBlobStorageAndDraftDefault`, `PostgresAtlasEssentialDocumentStoragePort`, `AtlasDocumentService`, `AtlasDocumentService.SignOff`, `AtlasDocumentEndpoints`, `AtlasGreenlightReadinessEvaluator`), `products/atlas/Cadence.Products.Atlas.Contracts`, `docs/openapi/atlas_openapi.json`, `docs/schema/atlas.md`, `docs/parity/ledger/atlas.json`.
- **Verification Plan:** Verified by `Cadence.Products.Atlas.UnitTests` (upload hardening, Part 11 sign-off validation, DIA TMF completeness), `Cadence.Products.Atlas.IntegrationTests` against live PostgreSQL 18 (blob durability across restart, forced RLS isolation across all `atlas.*` tables, fixed-time SHA-256 tamper detection, single-use `jti` replay protection, audit atomicity), and repository quality sentinel gates (`check adrs`, `check security`, `generate-adr-register.mjs --dry-run`).
