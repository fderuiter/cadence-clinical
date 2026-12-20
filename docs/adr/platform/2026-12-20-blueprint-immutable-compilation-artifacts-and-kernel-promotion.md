# ADR-PLATFORM-20261220-blueprint-immutable-compilation-artifacts-and-kernel-promotion: Blueprint Immutable Compilation Artifacts and Part 11 Kernel Promotion Bridge

- **ID:** ADR-PLATFORM-20261220-blueprint-immutable-compilation-artifacts-and-kernel-promotion
- **Date:** 2026-12-20
- **Last-Revised:** 2026-12-20
- **Status:** Accepted
- **Category:** platform
- **Scope:** Blueprint
- **GxP-Impact:** 21 CFR Part 11, USDM/DDF, Blinding/RLS, Data Integrity
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-2600, ADR-PLATFORM-20261201-product-taxonomy-and-branding, ADR-PLATFORM-20261202-gxp-product-audited-write-transaction
- **Enforced-By:** products/blueprint/tests/Cadence.Products.Blueprint.UnitTests/BlueprintArtifactAndPromotionTests.cs, products/blueprint/tests/Cadence.Products.Blueprint.IntegrationTests/BlueprintPostgresIntegrationTests.cs, products/blueprint/tests/Cadence.Products.Blueprint.IntegrationTests/BlueprintPromotionAndSimulationPostgresTests.cs, tests/Cadence.IntegrationTests/PlatformHost/PlatformHostBlueprintFolioPromotionPostgresTests.cs, tests/architecture/Cadence.Architecture.Tests.csproj
- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

Cadence Blueprint compiles USDM v4, OpenRosa XML, DDF-IR JSON, and ODM v1.3.2 XML artifacts from study designs. Previously, `POST /api/v1/blueprint/compilations` returned compiled payloads only in its ephemeral HTTP response while persisting summary metadata in `blueprint.blueprint_protocol_builds`. Once the response returned:

1. Compiled artifacts were lost and could not be retrieved or downloaded across restarts.
2. There was no 21 CFR Part 11-signed promotion bridge to commit a verified Blueprint compilation bundle into the Clinical Kernel (`CreateProtocolDraft` / `ImportProtocolDraft`) via `IKernelCommandSender`.
3. Amendment impact analysis (`POST /api/v1/blueprint/amendments/impact`) required callers to manually copy and pass `KernelProtocolVersionId` to invoke `ISimulationEngine.SimulateAsync`.

## 2. Decision Drivers & Constraints

- **Data Integrity & Immutability (`PRD-SYS-001`, `BLUE-NFR-704`, `BLUE-NFR-705`, 21 CFR Part 11, ALCOA+):** Compiled artifact payloads must be persisted atomically with their build metadata and SHA-256 checksums, protected by forced PostgreSQL tenant RLS (`PRD-SYS-004`, `BLUE-NFR-714`) and a `BEFORE UPDATE OR DELETE` database trigger (`SQLSTATE '23000'`) so stored artifacts cannot be silently mutated or deleted.
- **Lightweight Listing Performance (`BLUE-FEAT-717`, `BLUE-FEAT-756`):** `GET /api/v1/blueprint/compilations` must remain payload-free and avoid loading large JSON/XML blobs during list queries.
- **2+8 Module Boundary (`K-XS-2`, `BLUE-NFR-715`):** `Cadence.Products.Blueprint` must communicate with the Clinical Kernel exclusively via `IKernelCommandSender` and `ISimulationEngine` from `Cadence.Kernel.Abstractions`, with zero cross-schema SQL joins.
- **21 CFR Part 11 Step-Up Promotion Governance (`PRD-SYS-001`, `BLUE-FEAT-766`, `BLUE-FEAT-772`, `BLUE-FEAT-773`):** Promoting a compilation to Kernel must require capability `blueprint.compilations.promote`, a single-use `X-Sig-Token` enforced via `RequireGxPProductSignature`, pre-dispatch SHA-256 verification against the stored digest, idempotent linkage with optimistic concurrency (`VersionIndex++`), and a Merkle audit record (`PROMOTE_TO_KERNEL`). When the caller supplies no target, the Kernel protocol version id is derived deterministically from tenant, build and mode, so a retry after a failure between the Kernel commit and the Blueprint write replays the Kernel outcome instead of conflicting; the `PROMOTE_TO_KERNEL` audit entry and the build linkage commit in one product write.

## 3. Options Considered

### Option 1: Add nullable payload columns directly onto `blueprint.blueprint_protocol_builds`

- **Overview:** Store `CanonicalUsdmJson`, `OpenRosaXml`, `DdfIrJson`, `OdmXml`, `ImportNotesJson`, and `StagedConceptsJson` directly on `blueprint.blueprint_protocol_builds`.
- **Pros:**
  - Single table to query for detail views.
- **Cons:**
  - Bloats `blueprint_protocol_builds` rows and degrades list query scans.
  - Prevents database-level `BEFORE UPDATE OR DELETE` immutability on payloads because `blueprint_protocol_builds` must still accept post-compilation promotion metadata updates (`KernelProtocolVersionId`, `PromotedAtUtc`, `PromotionAuditBlockHash`, `VersionIndex`).

### Option 2: Normalized append-only `blueprint.blueprint_compilation_artifacts` table and dedicated `IBlueprintPromotionService` (Selected)

- **Overview:** Keep `blueprint.blueprint_protocol_builds` lightweight (adding SHA-256 digests and nullable Kernel promotion linkage columns) and persist full payloads, import notes, and staged concepts in a dedicated 1:1 append-only `blueprint.blueprint_compilation_artifacts` table with `ON DELETE RESTRICT` FK, forced PostgreSQL tenant RLS, and a `BEFORE UPDATE OR DELETE` immutability trigger (`SQLSTATE '23000'`). Expose version-bound retrieval/streaming endpoints and a dedicated `BlueprintPromotionService` behind `POST /api/v1/blueprint/compilations/{buildId:guid}/promote`, and automatically resolve persisted `KernelProtocolVersionId` in `AnalyzeAmendmentImpactAsync`.
- **Pros:**
  - Keeps `GET /api/v1/blueprint/compilations` completely payload-free.
  - Enforces strict database-level immutability (`SQLSTATE '23000'`) on artifact payloads while allowing audited, optimistic-concurrency promotion linkage updates on `blueprint_protocol_builds`.
  - Preserves 2+8 module boundaries (`K-XS-2`) with zero cross-schema SQL joins.
- **Cons:**
  - Requires a 1:1 lookup across `blueprint_protocol_builds` and `blueprint_compilation_artifacts` for detail, download, and promotion operations.

## 4. Decision Outcome

- **Chosen Option:** Option 2
- **Justification:** Separating immutable compiled payloads into `blueprint.blueprint_compilation_artifacts` while keeping promotion metadata and SHA-256 digests on `blueprint.blueprint_protocol_builds` satisfies both 21 CFR Part 11 append-only immutability and lightweight listing performance, while cleanly enabling Part 11-signed Kernel promotion and automatic amendment simulation resolution.

## 5. Consequences & Trade-offs

- **Positive Impact:** Compiled artifacts survive restarts with cryptographic integrity verification (`ETag`, `X-Content-SHA256`, pre-dispatch SHA-256 check), Part 11-signed promotion bridges Blueprint into Kernel and downstream Folio eCRF execution, and amendment impact simulation resolves `KernelProtocolVersionId` automatically.
- **Negative Impact / Technical Debt:** Pre-existing builds created before this migration do not have historical artifact rows in `blueprint_compilation_artifacts` and return HTTP 404 on artifact retrieval/promotion.
- **Mitigation Strategy:** Promotion and download endpoints fail closed with explicit RFC 7807 errors when an artifact bundle is absent or fails SHA-256 verification.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `products/blueprint/Cadence.Products.Blueprint.Contracts`, `products/blueprint/Cadence.Products.Blueprint`, `docs/openapi/blueprint_openapi.json`, `apps/web/src/api/generated/blueprint.ts`, `docs/parity/ledger/blueprint.json`.
- **Verification Plan:**
  - Unit tests (`BlueprintArtifactAndPromotionTests`) for SHA-256 persistence, fail-closed tamper detection, promotion dispatch, idempotency, Kernel error mapping, and automatic `KernelProtocolVersionId` resolution.
  - Live PostgreSQL 18 integration tests (`BlueprintPostgresIntegrationTests`, `BlueprintPromotionAndSimulationPostgresTests`) verifying forced tenant RLS (`NOSUPERUSER NOBYPASSRLS`), `SQLSTATE '23000'` immutability trigger, cross-restart retrieval/streaming, Part 11 `X-Sig-Token` enforcement and replay rejection, and automatic Kernel simulation.
  - Cross-product Platform Host integration test (`PlatformHostBlueprintFolioPromotionPostgresTests`) verifying Blueprint compile + Part 11 promote to Kernel -> approve -> Folio `OpenFormInstanceHandler` eCRF handoff.
  - Architecture boundary tests (`Cadence.Architecture.Tests`, `Cadence.ArchitectureTests`) and `node scripts/generate-adr-register.mjs --dry-run`.
