# ADR-PLATFORM-20261216-partition-platform-openapi-per-product-and-dynamic-aggregation: Partition Platform.Host OpenAPI Per Product and Retire Committed Aggregate Spec

- **ID:** ADR-PLATFORM-20261216-partition-platform-openapi-per-product-and-dynamic-aggregation
- **Date:** 2026-12-16
- **Last-Revised:** 2026-12-16
- **Status:** Accepted
- **Category:** platform
- **Scope:** Cross-Cutting
- **GxP-Impact:** None
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-PLATFORM-20261201-product-taxonomy-and-branding, ADR-PLATFORM-20261204-folio-ecrf-kernel-module-boundary
- **Enforced-By:** tests/Cadence.UnitTests/Packages/OpenApiDriftTests.cs, tests/Cadence.UnitTests/Gateway/GatewayOpenApiTests.cs, tests/Cadence.UnitTests/Packages/Guardrails/OpenApiAndContractsGuardrailsTests.cs, apps/web/tests/api/generated_types.test.js
- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

In Cadence Clinical's modular platform architecture, eight product modules (`allocate`, `assure`, `atlas`, `beacon`, `blueprint`, `folio`, `lens`, `vigil`) are hosted inside `Cadence.Platform.Host` alongside Core host endpoints. Previously, three shared OpenAPI and documentation fan-in files caused systematic cross-product merge conflicts whenever any two product PRs modified API contracts in parallel:

1. **Committed aggregate OpenAPI (`docs/openapi/cadence_openapi.json`):** Every single API change in any service regenerated a single monolithic committed JSON file, even though `apps/gateway` already dynamically aggregates per-contract specs in memory via `OpenApiSyncService.AggregateOpenApiSpecs` and `GatewayOpenApiEndpoints.LoadUnifiedSpecAsync`.
2. **Volatile API documentation index (`docs/api/index.md`):** Embedding per-contract operation counts in `docs/api/index.md` caused unrelated PRs adding or removing endpoints to collide on the same index table rows.
3. **Monolithic `Cadence.Platform.Host` spec and TypeScript client (`docs/openapi/platform_openapi.json`, `apps/web/src/api/generated/platform.ts`):** All eight `ICadenceProductModule` endpoints were exported into a single `platform_openapi.json` and single generated `platform.ts`, forcing product-scoped PRs to conflict on shared generated files and triggering unnecessary cross-product regeneration in pre-commit hooks.

## 2. Decision Drivers & Constraints

- **Zero Cross-Product Merge-Conflict Fan-In:** Product-scoped API changes under `products/<product>/**` should regenerate only that product's OpenAPI spec (`docs/openapi/<product>_openapi.json`), API doc (`docs/api/<product>.md`), and TypeScript client (`apps/web/src/api/generated/<product>.ts`).
- **Behavior-Preserving Structural Equivalence (`PRD-SYS-001`):** Zero HTTP route path changes, zero `Platform_` schema prefix changes, and 100% path/operation/schema equivalence between the dynamically aggregated unified spec and the former committed `cadence_openapi.json`, as well as between the union of `platform` + 8 product specs and the former `platform_openapi.json`.
- **Single-Host Boot & Zero Product Endpoint Churn:** Partitioning must be applied centrally in `MapCadenceProductModules` via `WithGroupName(module.ModuleName)` without modifying individual product endpoint files, and `Cadence.OpenApiExporter` must boot `Cadence.Platform.Host` once to export all 9 documents.
- **Gateway Live Fallback Continuity:** `apps/gateway/src/GatewayOpenApiEndpoints.cs` must continue serving both per-contract `/openapi/<contract>.json` (including all 8 product contracts) and the dynamically aggregated `/openapi/cadence.json`.

## 3. Options Considered

### Option 1: Retain Monolithic `platform_openapi.json` and Committed `cadence_openapi.json` with Merge Drivers

- **Overview:** Keep the single `platform_openapi.json`, committed `cadence_openapi.json`, and `docs/api/index.md` operation counts, relying on git merge drivers or post-merge regeneration bots.
- **Pros:**
  - ✅ No changes to `Cadence.OpenApiExporter`, `GatewayOpenApiEndpoints`, or `apps/web` generated client imports.
- **Cons:**
  - ❌ GitHub pull request mergeability still marks parallel product PRs as `dirty` on every contract change because GitHub does not execute custom local git merge drivers.
  - ❌ `apps/web` product API modules remain coupled to a monolithic `platform.ts` containing unrelated product schemas.

### Option 2: Partition `Platform.Host` OpenAPI Per Product, Decouple `docs/api/index.md`, and Retire Committed Aggregate Spec (Selected)

- **Overview:** Wrap each `ICadenceProductModule` in `MapCadenceProductModules` with `WithGroupName(module.ModuleName)`, register `platform` (`includeUngrouped: true`) plus one OpenAPI document per `GxPModuleRegistry` descriptor (`includeUngrouped: false`) in `AddCadencePlatformOpenApiDocuments`, boot `Cadence.Platform.Host` once in `Cadence.OpenApiExporter` preserving the `Platform_` schema prefix, retire committed `docs/openapi/cadence_openapi.json` in favor of dynamic gateway aggregation (with opt-in `--emit-unified <path>`), remove volatile operation counts from `docs/api/index.md`, add `PlatformModuleContracts` in `apps/gateway/src/GatewayOpenApiEndpoints.cs`, update `PreCommitOpenApiService` product-lane routing, and switch `apps/web` consumers to narrow `generated/<product>.ts` imports.
- **Pros:**
  - ✅ Eliminates cross-product merge conflicts across `docs/openapi/`, `docs/api/`, and `apps/web/src/api/generated/`.
  - ✅ Preserves 100% route, schema prefix, and unified aggregate equivalence with zero edits to individual product endpoint definitions.
  - ✅ Supports on-demand unified artifact generation via `--emit-unified <path>` for release/CI packaging without committing churn-prone aggregate JSON.
- **Cons:**
  - ❌ Increases the number of committed per-contract OpenAPI JSON and generated TS files by 8 (one per product module).

## 4. Decision Outcome

- **Chosen Option:** Option 2 — Partition `Platform.Host` OpenAPI Per Product, Decouple `docs/api/index.md`, and Retire Committed Aggregate Spec.
- **Justification:** Option 2 directly removes the three structural merge-conflict fan-in points across all eight product lanes while keeping runtime HTTP routes, `Platform_` schema prefixes, gateway `/openapi/cadence.json` aggregation, and `Cadence.Kernel.Host` (`kernel_openapi.json`) completely unchanged.

## 5. Consequences & Trade-offs

- **Positive Impact:**
  - Parallel product PRs touching `products/<product>/**` no longer collide on `docs/openapi/cadence_openapi.json`, `docs/openapi/platform_openapi.json`, `docs/api/index.md`, or `apps/web/src/api/generated/platform.ts`.
  - Pre-commit OpenAPI drift routing (`PreCommitOpenApiService`) scopes regeneration strictly to the affected product lane without pulling in unrelated modules.
  - Frontend API modules import only the generated types for their own product contract(s).
- **Negative Impact / Technical Debt:**
  - External consumers or release scripts that previously read a static `docs/openapi/cadence_openapi.json` from disk must either query the gateway's `/openapi/cadence.json` endpoint or invoke `cadence sync-openapi-spec --emit-unified <path>`.
  - `GatewayOpenApiEndpoints.PlatformModuleContracts` and `GxPModuleRegistry` must stay aligned when new product modules are added.
- **Mitigation Strategy:**
  - `OpenApiDriftTests`, `GatewayOpenApiTests`, `PreCommitGuardrailsTests`, and `apps/web/tests/api/generated_types.test.js` enforce parity across exported specs, dynamic aggregation, gateway fallback mappings, pre-commit routing, and generated TypeScript clients on every PR.
  - `Cadence.OpenApiExporter` discovers product modules dynamically from `GxPModuleRegistry.Descriptors`, preventing manual list drift during export.

## 6. Implementation & Verification

- **Affected Repositories / Services:**
  - `platform/core/Cadence.Core.GxP/Modules/GxPModules.cs`
  - `platform/host/Cadence.Platform.Host/Capabilities/PlatformCoreCompositionExtensions.cs` & `Program.cs`
  - `apps/gateway/src/GatewayOpenApiEndpoints.cs`
  - `packages/tooling_core/src/Cadence.OpenApiExporter/`
  - `packages/tooling_core/src/Services/OpenApiSyncService.cs`, `ApiDocsGeneratorService.cs`, `PreCommitOpenApiService.cs`, & `PreCommitOpenApiService.ProjectGraph.cs`
  - `packages/cli/src/Commands/ToolCommands.cs`
  - `docs/openapi/*_openapi.json`, `docs/api/*.md`, & `apps/web/src/api/`
- **Verification Plan:**
  - Run `dotnet test tests/Cadence.UnitTests/Cadence.UnitTests.csproj --filter "GatewayOpenApiTests|OpenApiDriftTests|PreCommitGuardrailsTests|LocalCiPlanTests"` and `dotnet test tests/architecture/Cadence.Architecture.Tests.csproj`.
  - Run `node scripts/run-cli.js check openapi`, `check api-clients`, `check adrs`, and the full CI `Repository Quality & Sentinel Checks` suite.
  - Run `node scripts/generate-adr-register.mjs --dry-run` (leaving derived `docs/adr/README.md` and `docs/adr/adr-registry.json` untouched for `.github/workflows/repo-sync.yml`).
