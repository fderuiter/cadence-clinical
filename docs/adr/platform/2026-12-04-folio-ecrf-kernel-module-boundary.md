# ADR-PLATFORM-20261204-folio-ecrf-kernel-module-boundary: Folio eCRF Kernel Module Boundary

- **ID:** ADR-PLATFORM-20261204-folio-ecrf-kernel-module-boundary
- **Date:** 2026-12-04
- **Last-Revised:** 2026-12-04
- **Status:** Accepted
- **Category:** platform
- **Scope:** Folio
- **GxP-Impact:** 21 CFR Part 11, Data Integrity
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-2600, ADR-2601, ADR-2622, ADR-2515, ADR-PLATFORM-20261201-product-taxonomy-and-branding, ADR-PLATFORM-20261202-gxp-product-audited-write-transaction
- **Enforced-By:** tests/architecture/ModuleBoundaryTests.cs, tests/architecture/GxpComplianceTests.cs, tests/Cadence.ArchitectureTests/Architecture/PackageFileSizeSentinelTests.cs, tests/architecture/LegacyRatchetTests.cs
- **Authors:** @fderuiter
- **Deciders:** Cadence Clinical

---

## 1. Context & Problem Statement

Phase 5C-1 retires `apps/execution/module/` (`Cadence.Modules.Execution`). That
module holds Folio's eCRF forms, bitemporal form queries, aging digests, CRA SDV
alerts, and form signatures. It is a kernel module, hosted by
`Cadence.Kernel.Host` ([ADR-2601](../2026-10-19-one-composition-host-for-the-kernel-and-its-modules.md)).
It writes through the kernel command path
([ADR-2600](../2026-10-19-modules-write-through-the-kernel-command-path.md)):
`AddModuleCommandStore<TContext>` requires `TContext : ModuleDbContext`. Each form
save, and each query step with its mirrored kernel assertion, commits in one
`KernelCommandTransaction`
([ADR-2622](../2026-10-19-ecrf-forms-are-collection-instances-saved-in-one-command.md)).

Phase 5A Folio is a product module. `FolioDbContext` derives from
`GxPModuleDbContext`, which derives from `DbContext`, not from
`ModuleDbContext`.
[ADR-PLATFORM-20261202](2026-12-02-gxp-product-audited-write-transaction.md)
records that product contexts cannot enlist in `KernelCommandTransaction` yet. The
product boundary rule also limits `Cadence.Products.*` to `Cadence.Core.*` and
product `.Contracts`. The eCRF module needs `Cadence.Kernel.Abstractions`,
`Cadence.Kernel.Modules`, `Cadence.Database` (the durable single-use step-up token
store, [ADR-2515](../2026-10-15-step-up-tokens-are-single-use-across-instances-and-restarts.md)),
and `Cadence.Security`.

## 2. Decision Drivers & Constraints

- **Kernel atomicity:** eCRF and query writes stay in `KernelCommandTransaction`
  with the kernel Merkle audit chain, idempotency ledger, and activity rows. This
  serves standard audit logging (PRD-SYS-001), query state transitions
  (PRD-QRY-001), and site isolation (PRD-SYS-004).
- **No data movement:** The six `execution`-schema migrations and their history
  rows stay as they are. The relocation generates the same migration SQL.
- **Wire compatibility:** `/api/v1/execution/forms`, the `execution_forms` OpenAPI
  document, and command entitlement families stay unchanged.
- **Boundary rule (K-XS-2):** Products use the kernel's public abstractions and
  module SDK, never kernel internals or sibling product internals.

## 3. Options Considered

### Option 1: Rewrite onto `FolioDbContext` and `GxPProductWriteTransaction`

- **Overview:** Move the tables to schema `folio` and write through the product
  transaction helper.
- **Cons:**
  - ❌ Removes eCRF and query writes from `KernelCommandTransaction`.
  - ❌ Requires a live `execution` to `folio` data migration.

### Option 2: Rebase `GxPModuleDbContext` onto `ModuleDbContext` first

- **Overview:** Option 1 of ADR-PLATFORM-20261202.
- **Cons:**
  - ❌ Changes all eight product modules and Platform Host wiring before the
    retirement can proceed.

### Option 3: Relocate the module unchanged into a dedicated Folio assembly (Selected)

- **Overview:** Move `apps/execution/module/` to
  `products/folio/Cadence.Products.Folio.Ecrf/` with its `ModuleDbContext`
  contexts, kernel command store, `execution` schema, migrations, and routes.
  Allow every product to reference `Cadence.Kernel.Abstractions` and
  `Cadence.Kernel.Modules`. Allow `Cadence.Database` and `Cadence.Security` to
  `Cadence.Products.Folio.Ecrf` only.
- **Pros:**
  - ✅ Preserves kernel atomicity, data, migrations, and wire contracts.
  - ✅ Removes the last `apps/` kernel module from the legacy ratchet scope.
- **Cons:**
  - ❌ Folio keeps two persistence models until convergence.

## 4. Decision Outcome

- **Chosen Option:** Option 3
- **Justification:** It retires `apps/execution/module/` without weakening an
  ADR-2600 or ADR-2622 guarantee and without moving clinical data. The extra
  allowlist entries apply to one named assembly. Any other product that references
  `Cadence.Database`, `Cadence.Security`, kernel internals, or
  `Cadence.Products.Folio.Ecrf` still fails CI.

## 5. Consequences & Trade-offs

- **Positive Impact:** Folio owns its eCRF code under `products/folio/`. The
  500-line slice ceiling now scans every `platform/` and `products/` project.
- **Negative Impact / Technical Debt:** The Folio eCRF tables stay in schema
  `execution`, and their migration history stays there. `Cadence.Products.Folio`
  (`folio` schema, Platform Host) and `Cadence.Products.Folio.Ecrf` (`execution`
  schema, Kernel Host) remain separate assemblies.
- **Mitigation Strategy:** Converge in a later phase, after the deferred kernel
  pipeline rebase (ADR-PLATFORM-20261202, Option 1). At that point
  `GxPModuleDbContext` can derive from `ModuleDbContext`. Then add an audited
  `ALTER TABLE … SET SCHEMA folio` migration that preserves history, and merge the
  eCRF contexts into `FolioDbContext`. That work gets its own ADR. Epic #4719
  tracks the deferral.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `products/folio/Cadence.Products.Folio.Ecrf`,
  `apps/kernel-api` (`Cadence.Kernel.Host`), `packages/kernel`
  (`KernelCommandPipeline` command family namespace), `packages/tooling_core`
  (migrator, schema docs, persistence catalog), `docker/Dockerfile.dotnet`.
- **Verification Plan:** `ModuleBoundaryTests` covers the kernel SDK allowance and
  the single-assembly allowlist with positive and negative cases.
  `GxpComplianceTests` inspects the relocated contexts as target contexts.
  `PackageFileSizeSentinelTests` holds `products/` and `platform/` files to 500
  non-empty lines. `LegacyRatchetTests` drops the retired module's call sites.
  `dotnet ef migrations script` output is identical before and after the
  relocation. Live PostgreSQL eCRF, query, signature, and SDV tests run in Linux CI.
