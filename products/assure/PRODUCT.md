# Cadence Assure

| Attribute         | Value                                                  |
| ----------------- | ------------------------------------------------------ |
| **Tier**          | Tier 2 (Quality, Lock Readiness & Inspection Scope)    |
| **Visual Accent** | Slate-Gold (`#B45309` / `--accent-assure`)             |
| **Schema**        | `assure` (PostgreSQL, forced tenant RLS on all tables) |
| **Staff API**     | `/api/v1/assure` (hosted in `Cadence.Platform.Host`)   |
| **Contracts**     | `products/assure/Cadence.Products.Assure.Contracts`    |
| **Module**        | `products/assure/Cadence.Products.Assure`              |

## Mission & Boundaries

Cadence Assure owns ICH E6(R3) Critical-to-Quality (CtQ) factor governance, Corrective and Preventive Action (CAPA) tracking linked to CtQ factors, live database lock-readiness scoring and blocker projection, Core study lock enforcement, and Merkle-verified regulatory inspection evidence binder assembly.

Per **K-TRUTH-1** and **K-SCOPE-1**, Cadence Core owns canonical study identity, clinical evidence truth, and audit chain integrity. Assure persists only Assure quality governance records in schema `assure` using strongly typed kernel identifiers (`ClinicalTenantId`, `ClinicalStudyId`) and never duplicates canonical entities or joins across schemas.

## Core Capabilities

1. **ICH E6(R3) Critical-to-Quality (CtQ) Factors:** Registers study-scoped CtQ factors with explicit risk tiers, tolerance thresholds, and Merkle-chained provenance.
2. **CAPA Governance Linked to CtQ:** Opens and resolves CAPA records bound directly to registered CtQ factors, preventing unresolved critical quality deviations from being bypassed prior to database lock.
3. **Live DB Lock-Readiness Scoring & Blockers:** Evaluates open queries, unsigned CRFs, unverified SDV items, and open critical CAPAs to compute `ReadinessScorePercent`, `IsLockReady`, and structured `LockBlockerItem` lists.
4. **Core Study Lock Enforcement (`LOCK_ACTIVE`):** Locks a lock-ready study with an e-signature bound via `IGxPESignatureService`; once locked, subsequent write attempts against that study are deterministically refused with error code `LOCK_ACTIVE`.
5. **Merkle-Verified Inspection Evidence Binder:** Assembles regulator-ready `InspectionEvidenceBinder` packages verified against `IGxPMerkleAuditService.VerifyChain(...)` and signed via `IGxPESignatureService`.

## Security & Persistence Controls

- **Fail-Closed Authorization:** All `/api/v1/assure/*` endpoints require authentication (`RequireAuthorization()`) and explicit GxP capability checks (`RequireGxPCapability(...)`).
- **Schema & Tenant Isolation:** `AssureDbContext` inherits `GxPModuleDbContext` targeting schema `assure`. Every entity implements `IGxPAuditable`, maps `tenant_id` (`NOT NULL`), enforces optimistic concurrency via `VersionIndex`, uses `DeleteBehavior.Restrict`, and enables forced PostgreSQL RLS via `GxPTenantRlsSql.EnableForTenantColumn(...)` on `audit_log_entries` and all domain tables.
