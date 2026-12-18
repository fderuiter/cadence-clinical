# ADR-PLATFORM-20261209-folio-ecrf-canonical-edc-surface: Canonical Folio EDC Surface and Retirement of In-Memory `/api/v1/folio/*` Core EDC Stubs

- **ID:** ADR-PLATFORM-20261209-folio-ecrf-canonical-edc-surface
- **Date:** 2026-12-09
- **Last-Revised:** 2026-12-09
- **Status:** Accepted
- **Category:** platform
- **Scope:** Folio
- **GxP-Impact:** 21 CFR Part 11, ICH E6(R3), Data Integrity, Blinding/RLS
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-PLATFORM-20261204-folio-ecrf-kernel-module-boundary, ADR-PLATFORM-20261202-gxp-product-audited-write-transaction, ADR-2600, ADR-2601, ADR-2621, ADR-2622, ADR-2515
- **Enforced-By:** tests/architecture/ModuleBoundaryTests.cs, tests/architecture/GxpComplianceTests.cs, products/folio/tests/Cadence.Products.Folio.IntegrationTests/Ecrf/ExecutionFormReviewAndEditChecksHostPostgresTests.cs, products/folio/tests/Cadence.Products.Folio.IntegrationTests/FolioESourcePostgresTests.cs
- **Authors:** @fderuiter
- **Deciders:** Cadence Clinical

---

## 1. Context & Problem Statement

Under `PRD-SYS-001`, Cadence Folio previously exposed core EDC workflows across two disjoint API surfaces:

1. **`Cadence.Products.Folio.Ecrf` (`/api/v1/execution/forms/*`)**, hosted on `Cadence.Kernel.Host` under [ADR-PLATFORM-20261204](2026-12-04-folio-ecrf-kernel-module-boundary.md), which writes atomically through `KernelCommandTransaction` ([ADR-2600](../2026-10-19-modules-write-through-the-kernel-command-path.md), [ADR-2622](../2026-10-19-ecrf-forms-are-collection-instances-saved-in-one-command.md)), enforces PostgreSQL RLS, blinding masks, optimistic concurrency, automated edit checks, bitemporal discrepancy queries, SDV invalidation alerts, and single-use `X-Sig-Token` Part 11 form signing ([ADR-2515](../2026-10-15-step-up-tokens-are-single-use-across-instances-and-restarts.md)). Every production Clinical Canvas and eCRF frontend view (`ecrfFormsApi.ts`, `ecrfQueries.transport.ts`) already consumes `/api/v1/execution/forms/*` exclusively.
2. **`Cadence.Products.Folio` (`/api/v1/folio/{forms,edit-checks,queries,sdv,esource}`)**, hosted on `Cadence.Platform.Host`, where all five services were volatile `ConcurrentDictionary` singletons with zero production frontend callers.

Maintaining dual EDC API surfaces created architectural drift, volatile in-memory GxP data-loss risk, and ambiguity over which surface owns capture completeness, edit-check validation, discrepancy query resolution, record protection, SDV verification, medical review, and Part 11 signing (`FOLI-AMB-703`, `FOLI-AMB-705`, `FOLI-AMB-706`, `FOLI-AMB-707`, `FOLI-AMB-713`, `FOLI-AMB-715`).

## 2. Decision Drivers & Constraints

- **Single Canonical EDC Surface:** Eliminate duplicate clinical capture, edit-check, query, SDV, and signing code paths so every GxP control (Kernel atomicity, Merkle audit, RLS, blinding, hard locks, single-use Part 11 step-up tokens) is enforced once.
- **Assembly Boundary Preservation (`ADR-PLATFORM-20261204`):** `Cadence.Products.Folio.Ecrf` remains the sole product assembly referencing `Cadence.Database` and `Cadence.Security`; no product assembly may reference `Cadence.Products.Folio.Ecrf`.
- **Zero `Folio.Ecrf` Migration Churn:** New form-level SDV verification, medical review, and on-demand edit-check execution endpoints in `Cadence.Products.Folio.Ecrf` delegate to existing Kernel commands (`VerifyObservation`, `ReviewObservation`) and `ICollectionValidationService.ValidateStudyCollectionsAsync` without modifying `execution`-schema migrations.
- **Durable eSource Persistence:** eSource attestation (`/api/v1/folio/esource`) remains in `Cadence.Products.Folio` alongside medical coding synonyms (`/api/v1/folio/coding/*`) and Core enrollment synchronization (`/api/v1/folio/subjects/*`), backed durably by PostgreSQL (`FolioDbContext` via `GxPProductPostgres.ExecuteGxPProductWriteAsync`), forced tenant RLS, `IGxPClinicalWriteLock`, and single-use `X-Sig-Token` verification (`Cadence.Core.GxP.Security.GxPProductSignatures`).
- **Backward-Compatible Schema Retention:** Unused `folio.*` tables (`folio_form_records`, `folio_edit_check_results`, `folio_query_records`, `folio_sdv_verifications`) are not dropped in this change to avoid destructive DDL and preserve read-only compatibility (`IFolioFormReader`) for Tier-3 Vigil SAE reconciliation until a dedicated cleanup ADR.

## 3. Options Considered

### Option 1: Persist Both `/api/v1/folio/*` and `/api/v1/execution/forms/*` EDC Surfaces

- **Overview:** Rewrite `FolioFormService`, `FolioEditCheckService`, `FolioQueryService`, and `FolioSdvService` onto `FolioDbContext` while keeping `Cadence.Products.Folio.Ecrf` active.
- **Pros:**
  - ✅ Avoids removing existing `/api/v1/folio/{forms,edit-checks,queries,sdv}` routes from `platform_openapi.json`.
- **Cons:**
  - ❌ Permanently duplicates EDC capture, edit-check, query, SDV, and signing logic across two schemas (`execution` and `folio`).
  - ❌ Breaks Kernel atomicity (`ADR-2600`, `ADR-2622`) for any caller using `/api/v1/folio/*`.

### Option 2: Consolidate Core EDC onto `Cadence.Products.Folio.Ecrf` and Retire `/api/v1/folio/*` Stubs (Selected)

- **Overview:** Designate `Cadence.Products.Folio.Ecrf` (`/api/v1/execution/forms/*`) as the sole canonical EDC surface; add form-level SDV verification (`/verifications`), medical review (`/reviews`), and on-demand edit-check execution (`/edit-checks/run`) on `Folio.Ecrf`; retire the four volatile `ConcurrentDictionary` EDC stub services and `/api/v1/folio/{forms,edit-checks,queries,sdv}` routes from `Cadence.Products.Folio`; convert `FolioESourceService` to a durable PostgreSQL-backed scoped service with `IGxPClinicalWriteLock` and `X-Sig-Token` enforcement.
- **Pros:**
  - ✅ Single Kernel-atomic, RLS-protected, blinding-aware EDC surface for all clinical capture, validation, query, SDV, medical review, and Part 11 signing workflows.
  - ✅ Zero volatile `ConcurrentDictionary` EDC singletons remain in `Cadence.Products.Folio`.
  - ✅ Resolves `FOLI-AMB-703`, `FOLI-AMB-705`, `FOLI-AMB-706`, `FOLI-AMB-707`, `FOLI-AMB-713`, and `FOLI-AMB-715` under unified Kernel + Folio.Ecrf semantics.
- **Cons:**
  - ❌ Removes `/api/v1/folio/{forms,edit-checks,queries,sdv}` from `platform_openapi.json` and `platform.ts` (breaking change for any unpublished stub caller, governed by this ADR).

## 4. Decision Outcome

- **Chosen Option:** Option 2
- **Justification:** All production frontend views already target `/api/v1/execution/forms/*`, and `Cadence.Products.Folio.Ecrf` already implements Kernel-atomic persistence, blinding masks, automated edit checks, bitemporal queries, SDV invalidation alerts, and durable single-use Part 11 signatures. Retiring the unused in-memory `/api/v1/folio/*` EDC stubs eliminates GxP volatility and closes the remaining form-level SDV, medical review, on-demand edit-check, and durable eSource gaps cleanly.

### Resolution of Folio Architectural Ambiguities

- **`FOLI-AMB-703` (Completeness & missing-form policy):** Completeness is derived deterministically from required `CollectionItem` values and reasoned null-flavors in `Folio.Ecrf` (`CollectionInstanceRecord.Complete`, `MissingRequired`); signing and hard-lock readiness gates check open/answered queries, missing required items, and open Error findings consistently.
- **`FOLI-AMB-705` (Validation & exception semantics):** Edit-check validation executes through `ICollectionValidationService` both on-save (`EvaluateEditChecksOnCollectionChanged`), in-memory draft preview (`/preview`), and on-demand (`/edit-checks/run`), with typed `ObservationValue` (UCUM units, null flavors) and atomic automated `System` query reconciliation.
- **`FOLI-AMB-706` (Query reopening & post-correction staleness):** `FormQuery` transitions (`Open -> Answered -> Closed/Cancelled` and explicit `Reopen`) preserve full bitemporal history mirrored to Kernel assertions; subsequent edits to a verified observation trigger `AlertMonitorOnVerifiedObservationCorrected` and require re-verification of the new revision.
- **`FOLI-AMB-707` (Record protection & concurrency):** Hard locks (`LockKind.Locked`) and freezes (`LockKind.Frozen`) are enforced via Kernel scope locks (`ADR-2621`, `423 Locked`), while observation edits and verifications/reviews enforce optimistic revision checks (`409 RevisionStale`) and rejected attempts are audited.
- **`FOLI-AMB-713` (Identity, grants & step-up):** Every `Folio.Ecrf` and `Folio` operation resolves verified gateway identity and scope grants (`IKernelReadAccess` / `IGxPScopeGuard`); regulated signing and eSource attestation require single-use `X-Sig-Token` step-up tokens bound to actor, semantic action, and resource (`ADR-2515`, `GxPProductSignatures`).
- **`FOLI-AMB-715` (Audit & signing manifestation):** `SignCollectionInstance` binds investigator attestations to exact observation revisions and `ContentHash` (superseding prior signatures on any value change), while `FolioESourceService` binds SHA-256 payload digests, verified signer identity, and Merkle audit entries inside `ExecuteGxPProductWriteAsync`.

## 5. Consequences & Trade-offs

- **Positive Impact:** Single canonical EDC runtime surface; zero in-memory EDC state; durable eSource persistence with forced tenant RLS and step-up replay protection; clean separation between `Folio.Ecrf` (core EDC) and `Folio` (coding synonyms, enrollment sync, eSource).
- **Negative Impact / Technical Debt:** Legacy `folio_form_records`, `folio_edit_check_results`, `folio_query_records`, and `folio_sdv_verifications` tables remain in schema `folio` (read-only `IFolioFormReader` retained for Tier-3 Vigil SAE reconciliation).
- **Mitigation Strategy:** A follow-up cleanup ADR will migrate Vigil SAE reconciliation onto a Kernel/Folio.Ecrf projection port and drop the unused legacy `folio.*` tables once Tier-3 convergence is scheduled (Epic #4719).

## 6. Implementation & Verification

- **Affected Repositories / Services:** `products/folio/Cadence.Products.Folio`, `products/folio/Cadence.Products.Folio.Contracts`, `products/folio/Cadence.Products.Folio.Ecrf`, `products/vigil/Cadence.Products.Vigil`, `docs/openapi/`, `apps/web/src/api/generated/platform.ts`, `docs/parity/parity-ledger.json`, `docs/parity/amb-disposition-register.json`.
- **Verification Plan:**
  - `dotnet build Cadence.sln`, `tests/architecture/Cadence.Architecture.Tests.csproj`, `tests/Cadence.ArchitectureTests/Cadence.ArchitectureTests.csproj`.
  - Live PostgreSQL integration tests in `ExecutionFormReviewAndEditChecksHostPostgresTests` and `FolioESourcePostgresTests`.
  - `node scripts/generate-adr-register.mjs`, `node scripts/generate-parity-views.mjs --dry-run`, `pnpm cadence sync-openapi-spec`, `pnpm cadence generate-doc-index`, `pnpm -r typecheck`, `pnpm frontend:policy`, `pnpm frontend:bundle`.
