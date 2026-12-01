# ADR-108: Consolidated eClinical Services and Compliance Enhancements

- **ID:** ADR-108
- **Date:** 2026-07-29
- **Last-Revised:** 2026-12-01
- **Status:** Amended
- **Category:** 2026-07-29-consolidated-eclinical-services-and-compliance-enhancements.md
- **Scope:** Cross-Cutting
- **GxP-Impact:** None
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-PLATFORM-20261201-product-taxonomy-and-branding
- **Enforced-By:** Scheduled: Phase 4

> [!NOTE]
> **Amended (2026-12-01).** The [dated amendment](#amendment-2026-12-01) defines how to apply this decision.

- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

Fifteen distinct feature branches (PRs #782 through #796) introduced enhancements across Keycloak RBAC role mapping, multi-tenant global library isolation, legacy SPA runtime retirement, eTMF site-scoped document models, site-id schema inheritance, TSDV immutable enrollment sequences, batch sign-off token hardening, lab ranges CENTRAL invariants, eTMF ingestion service refactoring, bulk study archiving, Schedule of Activities soft retirement, SDTM SUPP-- record propagation, Vue Auditor Portal integration, eConsent comprehension checks, and notifications action-items queues. Consolidating these enhancements into `dev` requires formalizing their architectural integration under 21 CFR Part 11 and GxP standards (PRD-SYS-001).

## 2. Decision Drivers & Constraints

- Unified security & tenant isolation across Global Library and study instances.
- Deprecation of legacy browser-side header signing in favor of gateway-exclusive Bearer token authentication.
- Strict multi-site isolation for eTMF documents and clinical audit trails.
- Full requirements traceability and qualification report verification under GxP protocol.

## 3. Options Considered

### Option 1: Option A (Selected): Consolidate PRs #782 through #796 in a single topologically sequenced integration branch `feature/consolidate-prs-782-796`, resolving inter-PR conflicts, enforcing linting and GxP RTM generation.

- **Overview:** Option A (Selected): Consolidate PRs #782 through #796 in a single topologically sequenced integration branch `feature/consolidate-prs-782-796`, resolving inter-PR conflicts, enforcing linting and GxP RTM generation.
- _**Pros:**_
  - ✅ Satisfies architectural requirements
- _**Cons:**_
  - ❌ Requires implementation and maintenance overhead

### Option 2: Option B: Merge PRs individually without unified validation, risking inter-PR merge regressions and broken client boundaries.

- **Overview:** Option B: Merge PRs individually without unified validation, risking inter-PR merge regressions and broken client boundaries.
- _**Pros:**_
  - ✅ Satisfies architectural requirements
- _**Cons:**_
  - ❌ Requires implementation and maintenance overhead

## 4. Decision Outcome

- **Chosen Option:** Option A. Sequential topological integration ensures security foundations and legacy deprecations are established prior to feature service and UI integration.
- **Justification:** Selected as primary architectural approach.

## 5. Consequences & Trade-offs

- Positive: Single audit point for 15 PRs with 100% test pass rate, updated RTM traceability, and clean frontend/backend compilation.
- Negative: Multi-stage conflict resolution required for shared service modules.

## 6. Implementation & Verification

- Target files modified across `apps/`, `packages/`, `docs/`, and `tests/`.
- Verified using `pnpm run lint`, `pnpm run build`, `uv run ruff check .`, `uv run pytest`, and `uv run python scripts/sync_gxp.py`.

## Amendment (2026-12-01)

Retain cross-domain capability improvements only where the 2+8 product matrix assigns ownership. Apply the separate Beacon perimeter and Core clinical truth rules throughout.

See the [Product Taxonomy and Branding ADR](platform/2026-12-01-product-taxonomy-and-branding.md) for product ownership and migration gates. References to the earlier implementation document the original decision.
