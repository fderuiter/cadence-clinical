# Cadence Folio

| Attribute         | Value                                                                                                                                |
| ----------------- | ------------------------------------------------------------------------------------------------------------------------------------ |
| **Tier**          | Tier 1 (Electronic Data Capture, eCRF, Queries & SDV)                                                                                |
| **Visual Accent** | Clinical Cobalt (`#1D4ED8` / `--accent-folio`)                                                                                       |
| **Schema**        | `folio` (PostgreSQL, forced tenant RLS on all tables)                                                                                |
| **Staff API**     | `/api/v1/folio` (hosted in `Cadence.Platform.Host`)                                                                                  |
| **Contracts**     | `products/folio/Cadence.Products.Folio.Contracts`                                                                                    |
| **Module**        | `products/folio/Cadence.Products.Folio`                                                                                              |
| **eCRF Module**   | `products/folio/Cadence.Products.Folio.Ecrf` (kernel module, schema `execution`, `/api/v1/execution/forms` in `Cadence.Kernel.Host`) |

## Mission & Boundaries

Cadence Folio owns Electronic Data Capture (EDC) workflows: eCRF form entry and observation capture, deterministic edit-check execution, data query lifecycle (raise, answer, close), Source Data Verification (SDV), 21 CFR Part 11 eSource attestation, and subject enrollment lifecycle synchronization into Cadence Core.

Per **K-TRUTH-1** and **K-SCOPE-1**, Cadence Core owns canonical participant identity, enrollment disposition, and audit chain integrity. Folio persists only Folio capture workflow records in schema `folio` using strongly typed kernel identifiers (`ClinicalTenantId`, `ClinicalStudyId`, `ClinicalSiteId`, `ClinicalParticipantId`) and never joins across schemas.

### Blinding & Allocate Isolation

Cadence Folio has **zero** dependency on `Cadence.Products.Allocate` and **zero** access to schema `allocate.*`. Treatment arm assignments and randomization schedules remain strictly isolated under the dedicated `allocate` PostgreSQL role and RLS boundary (K-AUTH-4, K-XS-1).

## Vertical Slices

1. **Forms (`Forms/FolioFormService.cs`):** Opens participant eCRF forms, records clinical observations with optimistic concurrency (`VersionIndex`), and binds investigator 21 CFR Part 11 e-signatures via `IGxPESignatureService`.
2. **Edit Checks (`EditChecks/FolioEditCheckService.cs`):** Executes deterministic range/completeness edit-check rules against captured form observations and records Merkle-audited findings.
3. **Queries (`Queries/FolioQueryService.cs`):** Manages discrepancy queries through `Open -> Answered -> Closed` transitions with mandatory non-system actor attribution and reason for change.
4. **SDV (`Sdv/FolioSdvService.cs`):** Records monitor Source Data Verification attestations against specific form revisions (`FormVersionIndex`).
5. **eSource (`ESource/FolioESourceService.cs`):** Attests direct electronic source records with SHA-256 payload digests and Part 11 e-signatures.
6. **Subjects & Core Enrollment Sync (`Subjects/FolioEnrollmentSyncService.cs`, `1f920117`):** Synchronizes participant screening and lifecycle status transitions (`Screening -> Enrolled | ScreenFailed | Withdrawn`, `Enrolled -> Randomized | Active | Withdrawn`, `Active -> Completed | Withdrawn`) through Core's `IGxPEnrollmentService` so `ASSURE.SCREENING_ENROLLMENTS` and Kernel `ScreeningEnrollment` lock-readiness blockers clear deterministically before Final Database Lock.
7. **Medical Coding Synonyms (`Coding/SynonymImportService.cs`, Phase 5C-2):** Persists `SynonymRule` and `BulkSynonymImportJob` records in schema `folio` (`FolioDbContext`) and exposes preflight validation, bulk import, rule listing, job status, and audited deactivation under `/api/v1/folio/coding/synonyms/*`.

## Kernel eCRF Module (`Cadence.Products.Folio.Ecrf`)

Phase 5C-1 retired `apps/execution/module/` and moved it, unchanged in behavior, into `products/folio/Cadence.Products.Folio.Ecrf/` ([ADR-PLATFORM-20261204-folio-ecrf-kernel-module-boundary](../../docs/adr/platform/2026-12-04-folio-ecrf-kernel-module-boundary.md)). It owns eCRF form instances, bitemporal form queries and their messages, aging digests, CRA SDV modification alerts, form signatures and the consumed single-use step-up token store.

- **Kernel command path:** `ExecutionModuleDbContext : ModuleDbContext` is the module's `AddModuleCommandStore` store, so form saves and query steps commit in `KernelCommandTransaction` with their kernel assertions (ADR-2600, ADR-2622).
- **Schema:** Tables stay in schema `execution` under the module's six existing migrations. The generated migration SQL is identical to the pre-move SQL. Convergence into schema `folio` is deferred until the kernel pipeline rebase.
- **Routes:** `/api/v1/execution/forms` in the `execution_forms` OpenAPI document, composed by `FolioEcrfModule.AddCadenceFolioEcrfModule` / `MapFolioEcrfModule` in `Cadence.Kernel.Host`.
- **Boundary:** It is the only product assembly allowed to reference `Cadence.Database` and `Cadence.Security`. No other assembly may reference it.

## Security & Persistence Controls

- **Fail-Closed Authorization:** All `/api/v1/folio/*` routes require authentication (`RequireAuthorization()`) and explicit GxP capability checks (`RequireGxPCapability(...)`).
- **Schema & Tenant Isolation:** `FolioDbContext` inherits `GxPModuleDbContext` targeting schema `folio`. Every domain entity implements `IGxPAuditable`, maps `tenant_id` (`NOT NULL`), enforces optimistic concurrency via `VersionIndex`, uses `DeleteBehavior.Restrict`, and enables forced PostgreSQL RLS via `GxPTenantRlsSql.EnableForTenantColumn("folio", ...)` on `audit_log_entries` and all domain tables.
