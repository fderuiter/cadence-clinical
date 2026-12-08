# ADR-PLATFORM-20261201-non-commercial-capability-dispositions: Non-Commercial Capability Dispositions

- **ID:** ADR-PLATFORM-20261201-non-commercial-capability-dispositions
- **Date:** 2026-12-01
- **Last-Revised:** 2026-12-08
- **Status:** Accepted
- **Category:** platform
- **Scope:** Cross-Cutting
- **GxP-Impact:** Data Integrity
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-PLATFORM-20261201-product-taxonomy-and-branding
- **Enforced-By:** tests/architecture/ModuleBoundaryTests.cs, tests/architecture/LegacyRatchetTests.cs
- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

[ADR-PLATFORM-20261201-product-taxonomy-and-branding](2026-12-01-product-taxonomy-and-branding.md) and the
[product matrix](../../product-matrix.md) lock the Cadence Clinical 2+8 product taxonomy (`Cadence Core` +
`Cadence Workspace` plus eight commercial products: `Blueprint`, `Folio`, `Atlas`, `Beacon`, `Assure`,
`Allocate`, `Vigil`, `Lens`). As Phase 4 introduces `Cadence.Core.GxP`, `Cadence.Platform.Host`,
`Cadence.Beacon.Portal`, and the first-wave product shells under `products/`, three migration-era services
outside the 2+8 commercial map require explicit architectural dispositions so no shadow commercial products
are created:

1. `apps/fileshare/` — general ad-hoc file sharing beyond clinical essential document storage.
2. `apps/payments/` — site and participant financial disbursements and stipends.
3. `apps/interop/` — Statistical Computing Environment (SCE) beyond eSource and ePRO intake.

## 2. Decision Drivers & Constraints

- **Locked 2+8 Commercial Scope:** Zero new commercial products may be added outside the 2+8 taxonomy;
  delivery capacity remains 85% Tier 1, 15% Tier 2, and 0% Tier 3.
- **Zero Cross-Schema Joins & Clean Boundaries:** Product shells under `products/` may depend only on
  `Cadence.Core.*` and sibling `Cadence.Products.*.Contracts` assemblies. Audit logging follows `PRD-SYS-001`.
- **Backward Compatibility Until Cutover:** Existing legacy services remain operational until real-host
  and real-PostgreSQL regression evidence passes.

## 3. Options Considered

### Option 1: Promote Non-Commercial Services Into New Commercial Products

- **Overview:** Create additional product folders under `products/` for general file sharing, finance, and SCE.
- **Pros:** Preserves 1:1 mapping with legacy microservice directories.
- **Cons:** Violates the locked 2+8 taxonomy, fragments Tier 1 delivery capacity, and creates unowned GxP surfaces.

### Option 2: Record Explicit Non-Commercial Dispositions and Narrow Ports (Selected)

- **Overview:** Fold clinical-essential capabilities behind typed product ports and freeze remaining
  non-commercial capabilities without creating new commercial products.
- **Pros:** Honors the locked 2+8 map, isolates Atlas document storage behind `IAtlasEssentialDocumentStoragePort`,
  and keeps Phase 5 execution decomposition focused on `Folio`, `Allocate`, `Lens`, and `Vigil`.
- **Cons:** Requires maintaining compatibility bridges for legacy callers until partner/retirement cutover.

## 4. Decision Outcome

- **Chosen Option:** Option 2.
- **Disposition 1 (`apps/fileshare/`):** Essential clinical document storage belongs with **Cadence Atlas**
  behind the typed `IAtlasEssentialDocumentStoragePort` contract. Remaining ad-hoc general file-sharing
  endpoints are frozen as non-commercial compatibility scope scheduled for retirement after Atlas cutover;
  no new commercial product is created.
- **Disposition 2 (`apps/payments/`):** Site and participant finance/stipend workflows remain frozen in
  compatibility mode with zero new commercial product ownership or Tier 1 pilot scope, pending external
  ERP/payment-partner integration disposition.
- **Disposition 3 (`apps/interop/`):** Clinical eSource intake routes to **Cadence Folio** and ePRO intake
  routes to **Cadence Beacon** during Phase 5 decomposition (Phase 5D-1 migrates durable ePRO tables to
  `products/beacon/` under schema `beacon` with forced tenant RLS and drops the legacy `epro_*` tables from
  `InteropDbContext`); the Statistical Computing Environment (SCE)
  remains frozen under non-commercial/Tier 3 scientific tooling constraints with zero new commercial product.

## 5. Consequences & Trade-offs

- **Positive Impact:** Product boundaries stay strictly aligned with `docs/product-matrix.md`; Atlas owns
  essential clinical documents cleanly without direct coupling to `Cadence.Apps.Fileshare`.
- **Negative Impact / Technical Debt:** Legacy `apps/fileshare/`, `apps/payments/`, and `apps/interop/`
  remain in `LegacyRatchetTests` budgets until Phase 5/6 retirement.
- **Mitigation Strategy:** `ModuleBoundaryTests` and `LegacyRatchetTests` prevent any new coupling or
  unratcheted bypasses from entering `platform/` or `products/`.

## 6. Implementation & Verification

- **Affected Services:** `products/atlas/`, `apps/fileshare/`, `apps/payments/`, `apps/interop/`,
  `platform/core/Cadence.Core.GxP/`, `platform/host/Cadence.Platform.Host/`.
- **Verification Plan:** Enforced automatically by `tests/architecture/ModuleBoundaryTests.cs`,
  `tests/architecture/LegacyRatchetTests.cs`, and `tests/architecture/AdrGovernanceTests.cs`.
