# ADR-PLATFORM-20261217-wave1-legacy-shell-retirement-and-canonical-topology-catalog: Wave 1 Retirement of Zero-Route Legacy Shells and 2+8-First Canonical Topology Catalog

- **ID:** ADR-PLATFORM-20261217-wave1-legacy-shell-retirement-and-canonical-topology-catalog
- **Date:** 2026-12-17
- **Last-Revised:** 2026-12-17
- **Status:** Accepted
- **Category:** platform
- **Scope:** Cross-Cutting
- **GxP-Impact:** None
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-PLATFORM-20261201-product-taxonomy-and-branding, ADR-PLATFORM-20261202-gxp-product-audited-write-transaction, ADR-PLATFORM-20261204-folio-ecrf-kernel-module-boundary, ADR-PLATFORM-20261216-partition-platform-openapi-per-product-and-dynamic-aggregation
- **Enforced-By:** tests/Cadence.UnitTests/Topology/ServiceTopologyTests.cs, tests/Cadence.UnitTests/Gateway/GatewayServiceUrlValidationTests.cs, tests/Cadence.UnitTests/Gateway/GatewayRouteCoverageTests.cs, tests/Cadence.UnitTests/Packages/OpenApiDriftTests.cs
- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

Fifteen standalone legacy microservices under `apps/` remained statically wired across `packages/topology/src/ServiceTopology.cs`, `apps/apphost/src/Program.cs`, `apps/gateway/src/Program.cs`, `apps/gateway/src/GatewayOpenApiEndpoints.cs`, `packages/tooling_core/src/Cadence.OpenApiExporter/Program.cs`, and `docker/docker-compose.yml`. Three of them (`apps/eisf`, `apps/org`, `apps/quality`) are already hollowed-out HTTP shells exposing zero business endpoints (only `/healthz` and `/api/v1/{service}/status`) and zero background workers. Meanwhile, the canonical 8-product prefix list was duplicated across three separate C# files, and `apps/gateway/src/Program.cs` failed startup outside `Development` if any of the legacy `*_SERVICE_URL` variables was omitted, coupling 2+8 staging and pilot deployments to unused legacy containers.

## 2. Decision Drivers & Constraints

- **2+8-First Deployment Independence:** Non-Development `Cadence.Apps.Gateway` deployments must boot cleanly with only `KERNEL_SERVICE_URL` and `PLATFORM_HOST_SERVICE_URL` configured, failing closed if either `CoreHost` URL is missing or any configured URL is malformed.
- **Single Canonical Product Catalog:** Eliminate three-way duplication of the 8-product prefix map and kernel/platform module contract mappings across `ServiceTopology.cs`, `GatewayOpenApiEndpoints.cs`, and `PreCommitOpenApiService.ProjectGraph.cs`.
- **Historical Migration & RLS Preservation:** Retain `apps/{eisf,org,quality}/` EF Core `DbContext` and `Migrations/` folders in `Cadence.DatabaseMigrator`, `Cadence.SchemaDocExporter`, `PersistenceModuleCatalog.cs`, and `GxpComplianceTests.cs` to preserve historical audit logging (`PRD-SYS-001`) and RLS compliance until a dedicated schema-archival ADR retires those schemas.
- **Worker Preservation:** Keep `apps/fileshare` wired in Wave 1 because it hosts `MediaTranscoderWorker` and `DocumentConversionWorker`.

## 3. Options Considered

### Option 1: Keep Static 17-Service Wiring and Mandatory Legacy Gateway URLs

- **Overview:** Retain all 15 legacy microservices in `ServiceTopology`, `AppHost`, `Gateway`, `OpenApiExporter`, and `docker-compose.yml`.
- **Pros:**
  - ✅ Zero immediate changes to shared topology and gateway files.
- **Cons:**
  - ❌ Non-Development 2+8 deployments cannot start `Cadence.Apps.Gateway` without provisioning placeholder URLs for dead or unused legacy shells.
  - ❌ Keeps 3 dead HTTP shells, 9 stale OpenAPI/doc/TS artifacts, and 3-way product-prefix duplication across high-churn files.

### Option 2: Wave 1 Retirement of Zero-Route Legacy Shells + Canonical `PlatformProductCatalog` & `ServiceTier` (Selected)

- **Overview:** Introduce `ServiceTier` (`CoreHost`, `LegacyTransitional`) and `PlatformProductCatalog` in `Cadence.Topology`, remove `eisf`, `org`, and `quality` from active runtime wiring (`ServiceTopology`, `AppHost`, `OpenApiExporter`, `docker-compose.yml`, `docs/env/gateway-routing.json`, and topology-verified docs) along with their 9 stale OpenAPI/doc/TS artifacts, and update `Cadence.Apps.Gateway` to fail closed on missing `CoreHost` URLs while cleanly omitting unconfigured `LegacyTransitional` clusters/routes outside `Development`.
- **Pros:**
  - ✅ Decouples non-Development 2+8 gateway deployments from legacy upstream configuration while preserving full fail-closed validation for `CoreHost` and all malformed URLs.
  - ✅ Establishes `PlatformProductCatalog` as the single source of truth for the 8 product prefixes and kernel/platform module contracts.
  - ✅ Preserves historical EF Core migration replay and RLS compliance audits without risk to `Cadence.DatabaseMigrator`.
- **Cons:**
  - ❌ Remaining 12 `LegacyTransitional` services stay wired until their respective migration waves complete.

## 4. Decision Outcome

- **Chosen Option:** Option 2 — Wave 1 Retirement of Zero-Route Legacy Shells and 2+8-First Canonical Topology Catalog.
- **Justification:** Option 2 achieves immediate deployment decoupling for the 2+8 stack and removes dead runtime wiring and duplicated catalogs while keeping blast radius bounded and preserving all GxP, RLS, and historical schema migration invariants.

## 5. Consequences & Trade-offs

- **Positive Impact:** Clean non-Development 2+8 gateway boot with only `KERNEL_SERVICE_URL` and `PLATFORM_HOST_SERVICE_URL`; 14 active topology services (2 `CoreHost`, 12 `LegacyTransitional`); single canonical `PlatformProductCatalog`; 9 fewer stale generated artifacts.
- **Negative Impact / Technical Debt:** Legacy `apps/{eisf,org,quality}` project files and `DbContext` migrations remain in the repository until a follow-up schema-archival ADR retires them.
- **Mitigation Strategy:** `ServiceTopologyTests`, `GatewayServiceUrlValidationTests`, `GatewayRouteCoverageTests`, and `OpenApiDriftTests` enforce manifest, gateway, and OpenAPI parity continuously in CI.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `packages/topology`, `apps/gateway`, `apps/apphost`, `packages/tooling_core`, `packages/cli`, `docker/docker-compose.yml`, `apps/web/src/api/qualityApi.ts`, and topology-verified documentation.
- **Verification Plan:** Verified via `ServiceTopologyTests`, `GatewayServiceUrlValidationTests`, `GatewayRouteCoverageTests`, `PlatformHostCompositionEquivalenceTests`, `OpenApiDriftTests`, `AppHostModelTests`, architecture test suites, `dotnet build Cadence.slnx`, and `pnpm -r typecheck`.
