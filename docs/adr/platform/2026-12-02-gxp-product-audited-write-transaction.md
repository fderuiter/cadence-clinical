# ADR-PLATFORM-20261202-gxp-product-audited-write-transaction: GxP Product Audited Write Transaction

- **ID:** ADR-PLATFORM-20261202-gxp-product-audited-write-transaction
- **Date:** 2026-12-02
- **Last-Revised:** 2026-12-04
- **Status:** Accepted
- **Category:** platform
- **Scope:** Lens, Vigil
- **GxP-Impact:** 21 CFR Part 11, Data Integrity
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-2600, ADR-PLATFORM-20261201-product-taxonomy-and-branding, ADR-PLATFORM-20261204-folio-ecrf-kernel-module-boundary
- **Enforced-By:** tests/Cadence.ArchitectureTests/Architecture/DirectStateWriteSentinelTests.cs, tests/architecture/LegacyRatchetTests.cs, tests/architecture/GxpComplianceTests.cs
- **Deciders:** Cadence Clinical

---

## 1. Context & Problem Statement

Phase 5B extracts Cadence Lens and Cadence Vigil into `products/`. They are the
first product modules to write durable rows to their own PostgreSQL schemas
(`lens`, `vigil`) through `GxPModuleDbContext`. The Phase 4 spine requires zero
direct `RequirePermission`, `SaveChanges*`, and `CommitAsync` calls across
`platform/` and `products/`. The direct-state-write sentinel lets only the kernel
command pipeline types named by [ADR-2600](../2026-10-19-modules-write-through-the-kernel-command-path.md)
call `SaveChanges*`.

`GxPModuleDbContext` derives from `DbContext`, not from
`Cadence.Kernel.Modules.ModuleDbContext`. Product writes therefore cannot enlist
in `KernelCommandTransaction` yet. A product module still needs one audited,
retry-safe way to persist a staged change set.

## 2. Decision Drivers & Constraints

- **Single write site:** Each audited product write goes through one reviewable
  call site. Product code only stages tracked changes.
- **Audit and tenancy:** Writes pass the GxP audit interceptor, tenant binding,
  forced tenant RLS, and optimistic concurrency in one transaction. This serves
  standard audit logging (PRD-SYS-001) and site isolation (PRD-SYS-004).
- **Ratchets:** The shrink-only direct-state-write baseline must not grow, and
  `platform/` and `products/` stay at `0 / 0 / 0`.
- **Phase sequencing:** Folio and Allocate move to durable persistence in Phase 5C.
  The full kernel pipeline rebase must not block Phase 5B.

## 3. Options Considered

### Option 1: Rebase product contexts onto the kernel command pipeline

- **Overview:** Derive `GxPModuleDbContext` from `ModuleDbContext` and send every
  product write through `IKernelCommandSender` and `KernelCommandTransaction`.
- **Pros:**
  - ✅ Uses the exact ADR-2600 write path.
- **Cons:**
  - ❌ Changes all eight product modules and the Platform Host kernel wiring in
    one phase.

### Option 2: One named audited write transaction (Selected)

- **Overview:** `Cadence.Database.GxPProductWriteTransaction.PersistAuditedChangesAsync`
  runs the staging delegate, saves, and commits it through
  `CadenceTransactions.ExecuteInTransactionAsync`. Product modules reach it only
  through `GxPProductPostgres.ExecuteGxPProductWriteAsync`. The sentinel exempts
  exactly this type.
- **Pros:**
  - ✅ Keeps one auditable write site, and the baseline does not grow.
  - ✅ The Phase 5C Folio and Allocate cutover reuses this path.
- **Cons:**
  - ❌ Product writes stay outside the kernel idempotency ledger until a kernel
    pipeline rebase.

### Option 3: Add a baseline entry

- **Overview:** Record the helper call site in `direct-state-writes.baseline.txt`.
- **Cons:**
  - ❌ Grows a list that may only shrink.

## 4. Decision Outcome

- **Chosen Option:** Option 2
- **Justification:** It keeps one reviewable write site for product modules and
  preserves every ratchet. Phase 5B ships without changing the kernel command
  pipeline. Adding any other type to the sentinel's permitted set requires a new
  accepted ADR.

## 5. Consequences & Trade-offs

- **Positive Impact:** Lens and Vigil persist audited, tenant-scoped rows through
  one transaction helper. Any other new `SaveChanges*` call still fails CI.
- **Negative Impact / Technical Debt:** Product writes do not record kernel
  idempotency records or kernel activity rows.
- **Mitigation Strategy:** Lens writes and Vigil CEC determinations check
  `IGxPClinicalWriteLock` against the kernel's in-force lock before they stage
  changes. When no kernel address is configured, the default lock reports the
  scope as not writable. Vigil safety-case intake, SAE reconciliation, and CEC
  dossier registration do not check the lock yet. Their post-lock behavior is
  an open clinical decision. Revisit the kernel pipeline rebase in Phase 5C,
  when Folio and Allocate become durable.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `packages/database` (`GxPProductWriteTransaction`),
  `platform/core/Cadence.Core.GxP` (`GxPProductPostgres`), `products/lens`,
  `products/vigil`, `Cadence.Platform.Host`.
- **Verification Plan:** `DirectStateWriteSentinelTests` permits only the named
  type. `LegacyRatchetTests` and `GxpComplianceTests` keep `platform/` and `products/`
  at zero direct writes. The Lens and Vigil live-PostgreSQL tests prove forced
  tenant RLS and audited persistence in Linux CI.
