# ADR-PLATFORM-20261218-partition-kernel-openapi-by-bounded-context: Partition Cadence.Kernel.Host OpenAPI, Exporter, Gateway, and Web Clients by Kernel Bounded Context

- **ID:** ADR-PLATFORM-20261218-partition-kernel-openapi-by-bounded-context
- **Date:** 2026-12-18
- **Last-Revised:** 2026-12-18
- **Status:** Accepted
- **Category:** platform
- **Scope:** Cross-Cutting
- **GxP-Impact:** None
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-PLATFORM-20261204-folio-ecrf-kernel-module-boundary, ADR-PLATFORM-20261216-partition-platform-openapi-per-product-and-dynamic-aggregation
- **Enforced-By:** tests/Cadence.UnitTests/Packages/OpenApiDriftTests.cs, tests/Cadence.UnitTests/Gateway/GatewayOpenApiTests.cs, tests/Cadence.UnitTests/Topology/ServiceTopologyTests.cs, tests/Cadence.UnitTests/Packages/Guardrails/OpenApiAndContractsGuardrailsTests.cs, apps/web/tests/api/generated_types.test.js
- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

Following `ADR-PLATFORM-20261216` (PR `#6620`), which partitioned `Cadence.Platform.Host` into `platform` plus 8 product OpenAPI contracts and retired the committed aggregate `docs/openapi/cadence_openapi.json`, the monolithic Clinical Kernel contract (`docs/openapi/kernel_openapi.json`, `docs/api/kernel.md`, and `apps/web/src/api/generated/kernel.ts`) remained the primary cross-lane merge-conflict bottleneck in the repository. Unrelated parallel PRs across protocol governance, observations/enrollments, assertion locks/SDV, governed proposals, validation/work queues, trust/DoA, and patient identity/vault all serialized on the same three generated files.

## 2. Decision Drivers & Constraints

- **Zero Cross-Lane Merge-Conflict Fan-In:** Changes to a single Kernel bounded-context endpoint slice under `packages/kernel/src/Cadence.Kernel.Api/` must regenerate only that domain's `docs/openapi/<contract>_openapi.json`, `docs/api/<contract>.md`, and `apps/web/src/api/generated/<contract>.ts`.
- **Behavior-Preserving Structural Equivalence (`PRD-SYS-001`):** Zero runtime `/api/v1/kernel/*` URL path changes, zero `SignedInCallerPolicy` or OpenAPI tag changes, zero `Kernel_` schema prefix changes, and 100% path/operation/schema equivalence between the union of the 8 partitioned Kernel specs and the former monolithic `kernel_openapi.json`.
- **Hosted Module Boundary Preservation (`ADR-PLATFORM-20261204`):** `Cadence.Products.Folio.Ecrf` (`execution_forms_openapi.json`) and `Cadence.Modules.Intelligence` (`intelligence_openapi.json`) remain isolated `CadenceModuleRegistration` contracts with zero diff.
- **Single-Host Boot & Zero Individual Endpoint Churn:** Partitioning is applied centrally via `KernelOpenApiDocuments` and `MapKernelApi(openApiDocument)` without modifying individual Kernel endpoint files, and `Cadence.OpenApiExporter` boots `Cadence.Kernel.Host` once to export all 8 Kernel documents plus the 2 hosted module documents.

## 3. Options Considered

### Option 1: Retain Monolithic `kernel_openapi.json`

- **Overview:** Keep all 125 Kernel paths and 274 `Kernel_*` schemas in a single `docs/openapi/kernel_openapi.json` and `apps/web/src/api/generated/kernel.ts`.
- **Pros:**
  - ✅ No changes to `Cadence.Kernel.Host`, `Cadence.OpenApiExporter`, `PlatformProductCatalog`, or `apps/web` client imports.
- **Cons:**
  - ❌ Parallel Kernel PRs across unrelated bounded contexts continue colliding on `kernel_openapi.json`, `kernel.md`, and `kernel.ts`.

### Option 2: Partition `Cadence.Kernel.Host` OpenAPI into 8 Bounded-Context Documents (Selected)

- **Overview:** Introduce a canonical `KernelOpenApiDocuments` registry in `Cadence.Kernel.Api` defining 8 Kernel-owned OpenAPI documents:
  1. `kernel` (`includeUngrouped: true`): host probes (`/healthz`, `/status`), `MapKernelRuntimeOperations()`, `MapKernelReads()`, `MapKernelStudyImports()`, `MapKernelEntitlements()`, and `MapTrialOnboarding()`.
  2. `kernel_governance` (`includeUngrouped: false`): `MapKernelProtocolGovernance()`.
  3. `kernel_observations` (`includeUngrouped: false`): `MapKernelObservations()` and `MapKernelExecution()`.
  4. `kernel_locks` (`includeUngrouped: false`): `MapKernelLocks()`.
  5. `kernel_proposals` (`includeUngrouped: false`): `MapKernelProposals()`.
  6. `kernel_validation` (`includeUngrouped: false`): `MapKernelValidation()` and `MapKernelWorkQueues()`.
  7. `kernel_trust` (`includeUngrouped: false`): `MapKernelTrust()`.
  8. `kernel_identity` (`includeUngrouped: false`): `MapKernelPatientIdentity()` and `MapKernelIdentityVault()`.
     Register all 8 documents via `AddCadenceKernelOpenApiDocuments()` in `Cadence.Kernel.Host`, export all 8 with the shared `Kernel_` schema prefix in `ExportKernelHostJobAsync`, expand `PlatformProductCatalog.KernelModuleContracts` for Gateway discovery and upstream fallback, add domain-scoped Kernel routing to `PreCommitOpenApiService`, and compose `KernelPaths` / `KernelSchemas` in `apps/web/src/api/kernel/shared.ts` while migrating `kernelGovernanceApi.ts` and `observationValue.ts` to domain-specific generated modules.
- **Pros:**
  - ✅ Eliminates cross-domain merge collisions across Kernel bounded-context lanes.
  - ✅ Preserves 100% route, `Kernel_` schema prefix, and dynamic `/openapi/cadence.json` equivalence.
  - ✅ Preserves `execution_forms` and `intelligence` isolation with zero diff.
- **Cons:**
  - ❌ Adds 7 per-domain OpenAPI specs, API reference pages, and generated TypeScript client files.

## 4. Decision Outcome

- **Chosen Option:** Option 2 — Partition `Cadence.Kernel.Host` OpenAPI into 8 Bounded-Context Documents.
- **Justification:** Option 2 applies the proven `ADR-PLATFORM-20261216` pattern to `Cadence.Kernel.Host`, unblocking parallel Kernel engineering lanes with zero runtime or contract regressions.

## 5. Consequences & Trade-offs

- **Positive Impact:**
  - Parallel Kernel PRs edit disjoint `docs/openapi/kernel*_openapi.json`, `docs/api/kernel*.md`, and `apps/web/src/api/generated/kernel*.ts` files.
  - `PreCommitOpenApiService` scopes pre-commit validation to the affected Kernel domain contract while falling back to all 8 Kernel contracts when shared Kernel core files change.
- **Negative Impact / Technical Debt:**
  - `KernelOpenApiDocuments` and `PlatformProductCatalog.KernelDomainContracts` must remain synchronized if a new Kernel bounded-context document is added.
- **Mitigation Strategy:**
  - `OpenApiDriftTests`, `GatewayOpenApiTests`, `ServiceTopologyTests`, `OpenApiAndContractsGuardrailsTests`, and `apps/web/tests/api/generated_types.test.js` enforce parity on every PR.

## 6. Implementation & Verification

- **Affected Repositories / Services:**
  - `packages/kernel/src/Cadence.Kernel.Api/KernelOpenApiDocuments.cs` & `KernelApiEndpointRouteBuilderExtensions.cs`
  - `packages/topology/src/PlatformProductCatalog.cs`
  - `packages/telemetry/src/CadenceTelemetryExtensions.cs`
  - `apps/kernel-api/src/KernelOpenApiExtensions.cs` & `Program.cs`
  - `packages/tooling_core/src/Cadence.OpenApiExporter/Program.cs`
  - `packages/tooling_core/src/Services/PreCommitOpenApiService.cs`, `PreCommitOpenApiService.ProjectGraph.cs`, & `PreCommitOpenApiService.KernelDomains.cs`
  - `docs/openapi/kernel*_openapi.json`, `docs/api/kernel*.md`, & `apps/web/src/api/`
- **Verification Plan:**
  - Automated before/after OpenAPI equivalence proof confirming 125 paths, 139 operations, 274 `Kernel_*` schemas with zero diff, and zero diff on `execution_forms_openapi.json` / `intelligence_openapi.json`.
  - Run `OpenApiDriftTests`, `GatewayOpenApiTests`, `ServiceTopologyTests`, `OpenApiAndContractsGuardrailsTests`, `Cadence.Architecture.Tests`, `Cadence.ArchitectureTests`, `apps/web/tests/api/generated_types.test.js`, `pnpm -r typecheck`, `pnpm frontend:policy`, `pnpm frontend:bundle`, and `node scripts/generate-adr-register.mjs --dry-run`.
