# ADR-COMPLIANCE-20261230-atlas-monitoring-gxp-controls-and-signature-attribution: Atlas Monitoring GxP Controls, Write-Lock Enforcement, and Signature Attribution

- **ID:** ADR-COMPLIANCE-20261230-atlas-monitoring-gxp-controls-and-signature-attribution
- **Date:** 2026-12-30
- **Last-Revised:** 2026-12-30
- **Status:** Accepted
- **Category:** compliance
- **Scope:** Atlas, Workspace
- **GxP-Impact:** 21 CFR Part 11, ICH E6(R3), Data Integrity
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-PLATFORM-20261202-gxp-product-audited-write-transaction, ADR-COMPLIANCE-20261216-workspace-audit-evidence-signature-receipts-and-signing-convergence
- **Enforced-By:** products/atlas/tests/Cadence.Products.Atlas.UnitTests/AtlasMonitoringHttpEndpointTests.cs, products/atlas/tests/Cadence.Products.Atlas.IntegrationTests/AtlasPersistencePostgresTests.cs, apps/web/tests/components/AtlasLiveCtmsWiring.spec.ts
- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

Cadence Atlas monitoring visit report filing (`POST /api/v1/atlas/monitoring-visits/{visitId:guid}/report`) and site startup greenlight workflows (`AtlasSiteStartupService`) previously lacked several fail-closed GxP controls required for regulated clinical trial monitoring:

1. **Record-level study/site scope enforcement:** The monitoring report endpoint accepted a `visitId` route parameter without an endpoint filter verifying that the authenticated caller had `IClinicalScopeAuthorizationService` access to the target visit's `(StudyKey, SiteKey)`.
2. **21 CFR Part 11 product-bound e-signature attribution:** Filing a monitoring visit report did not require a product-bound step-up signature token (`atlas.monitoring.report.file`), and `atlas.atlas_monitoring_visits` did not persist `ReportedBy` or `SignatureReceiptId` columns to bind the verified signer and cryptographic receipt directly to the monitoring visit record.
3. **Immutability guard:** Re-filing a report against a monitoring visit already in `"Reported"` status was not rejected with `409 Conflict`.
4. **Clinical write-lock enforcement:** `AtlasMonitoringService` (`ScheduleVisitAsync`, `FileVisitReportAsync`) and `AtlasSiteStartupService` (`EvaluateGreenlightAsync`, `CertifyGreenlightAsync`) did not call `IGxPClinicalWriteLock.EnsureWritableAsync(...)` prior to mutating study/site operational records.
5. **Live Workspace contract alignment:** Non-demo builds of Cadence Workspace fell back to deprecated `/api/v1/ctms/*` endpoints when study or site identifiers were not UUIDs instead of resolving canonical UUIDs via the Clinical Kernel and calling the canonical `/api/v1/atlas/*` endpoints.

## 2. Decision Drivers & Constraints

- **21 CFR Part 11 & data integrity (`PRD-SYS-001`):** Monitoring visit report filing must bind a verified single-use step-up e-signature receipt to the target visit, persist signer attribution on the record and in the transactional Merkle audit log, and prevent silent overwrite of already-filed reports.
- **Fail-closed study/site isolation (`K-SCOPE-1`, `K-XS-1`):** Unauthorized or cross-scope `visitId` lookups must fail closed without disclosing record existence (`404 Not Found` at the HTTP filter boundary, with defense-in-depth `403 Forbidden` in the application service).
- **Clinical write-lock enforcement:** Locked study/site scopes must reject Atlas monitoring and startup mutations with `423 Locked`.
- **Zero fallback to deprecated CTMS endpoints in live builds:** Non-demo Workspace builds must resolve human-readable study/site codes to canonical Kernel UUIDs and invoke `/api/v1/atlas/*` exclusively.

## 3. Options Considered

### Option 1: Store signer attribution only in the Merkle audit log without schema columns

- **Overview:** Enforce `RequireGxPProductBoundSignature` and write-locks in the HTTP/service layers while recording `ReportedBy` and `SignatureReceiptId` solely in the audit log JSON payload.
- **Pros:**
  - ✅ No EF Core migration on `atlas.atlas_monitoring_visits`.
- **Cons:**
  - ❌ Read projections (`AtlasMonitoringVisitView`) and OpenAPI contracts cannot expose verified signer attribution or signature receipt references without joining or parsing audit log payloads.
  - ❌ Diverges from the durable receipt attribution pattern established across Cadence products.

### Option 2: Persist `ReportedBy` and `SignatureReceiptId` on `AtlasMonitoringVisit` with full HTTP/service GxP guards - Selected

- **Overview:** Add nullable `ReportedBy` (`character varying(256)`) and `SignatureReceiptId` (`character varying(128)`) columns to `atlas.atlas_monitoring_visits` via migration `20261230164000_AddAtlasMonitoringVisitSignatureColumns`, expose them on `AtlasMonitoringVisitView`, enforce `AtlasMonitoringVisitScopeFilter`, `RequireGxPProductBoundSignature("atlas.monitoring.report.file", ...)`, `"Reported"` immutability (`409 Conflict`), and `IGxPClinicalWriteLock` (`423 Locked`), and align Cadence Workspace with canonical Atlas APIs and `ClinicalSignatureModal` step-up signing.
- **Pros:**
  - ✅ First-class, queryable signer attribution and receipt linkage on monitoring visit records and API views.
  - ✅ Backward-compatible additive nullable columns require no destructive rewrite of existing rows.
  - ✅ End-to-end fail-closed alignment across backend endpoints, OpenAPI types, and Workspace UI.
- **Cons:**
  - ❌ Requires an additive schema migration and updated schema/OpenAPI artifacts.

## 4. Decision Outcome

- **Chosen Option:** Option 2
- **Justification:** Persisting `ReportedBy` and `SignatureReceiptId` directly on `atlas.atlas_monitoring_visits` while enforcing record-level scope filtering, product-bound e-signatures, immutability, and clinical write-locks delivers complete 21 CFR Part 11 traceability and fail-closed isolation without breaking existing scheduled visits.

## 5. Consequences & Trade-offs

- **Positive Impact:** Monitoring visit reports are now cryptographically signed, scope-verified, write-lock protected, immutable once filed, and directly linked to their signature receipt in both the database and Workspace UI.
- **Negative Impact / Technical Debt:** Operators must apply migration `20261230164000_AddAtlasMonitoringVisitSignatureColumns` before deploying the updated Atlas module; legacy visits filed prior to this migration retain `NULL` for `ReportedBy` and `SignatureReceiptId`.
- **Mitigation Strategy:** Both new columns are nullable and additive, allowing zero-downtime rollout while enforcing non-null signer attribution on all newly filed monitoring reports.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `products/atlas/Cadence.Products.Atlas` (`AtlasMonitoringVisitScopeFilter`, `AtlasEndpoints`, `AtlasStartupEndpoints`, `AtlasMonitoringService`, `AtlasSiteStartupService`, `AtlasEntities`, `AtlasDbContext`, migration `20261230164000_AddAtlasMonitoringVisitSignatureColumns`), `products/atlas/Cadence.Products.Atlas.Contracts`, `docs/openapi/atlas_openapi.json`, `docs/schema/atlas.md`, and `apps/web` (`atlasApi`, `useAtlasScopeResolver`, `useLiveMonitoringController`, `CtmsMonitoringSection`, `liveAtlas*` modules).
- **Verification Plan:** Validated via `Cadence.Products.Atlas.UnitTests` (`AtlasMonitoringHttpEndpointTests`), `Cadence.Products.Atlas.IntegrationTests` (`AtlasPersistencePostgresTests`, `AtlasAuditAtomicityPostgresTests`), `Cadence.Architecture.Tests`, `Cadence.ArchitectureTests`, targeted Vitest suites (`AtlasLiveCtmsWiring.spec.ts`, `useAtlasScopeResolver.spec.ts`), `pnpm cadence check adrs`, `pnpm cadence check schema-doc`, and `pnpm cadence check openapi`.
