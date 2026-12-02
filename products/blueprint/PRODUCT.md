# Cadence Blueprint

| Attribute         | Value                                                     |
| ----------------- | --------------------------------------------------------- |
| **Tier**          | Tier 1 (Core Clinical Pilot Scope)                        |
| **Visual Accent** | Indigo (`#4F46E5` / `--accent-blueprint`)                 |
| **Schema**        | `blueprint` (PostgreSQL, forced tenant RLS on all tables) |
| **Staff API**     | `/api/v1/blueprint` (hosted in `Cadence.Platform.Host`)   |
| **Contracts**     | `products/blueprint/Cadence.Products.Blueprint.Contracts` |
| **Module**        | `products/blueprint/Cadence.Products.Blueprint`           |

## Mission & Boundaries

Cadence Blueprint owns protocol authoring, version-pinned CDISC USDM / DDF compilation, Schedule of Activities (SoA) build artifacts, protocol amendment blast-radius analysis, and edit-check regression verification.

Per **K-TRUTH-1** and **K-SCOPE-1**, Cadence Core owns canonical study registrations, protocol lineage, and clinical evidence truth. Blueprint persists only Blueprint compilation builds and amendment impact assessments in schema `blueprint` using strongly typed kernel identifiers (`ClinicalTenantId`, `ClinicalStudyId`) and never duplicates canonical entities or performs cross-schema SQL joins.

## Core Capabilities

1. **Deterministic Version-Pinned USDM Compilation:** Compiles version-pinned protocol payloads into immutable `BlueprintCompilationArtifact` records with deterministic SHA-256 build fingerprints (`BuildFingerprint`). Replaying identical protocol inputs produces bit-for-bit identical output and fingerprints.
2. **Amendment Blast-Radius Analysis:** Evaluates protocol amendments between baseline and target protocol versions, identifying affected visits, affected forms, and affected edit checks while guaranteeing `PreservesPriorEvidence = true` so historical clinical evidence remains untouched.
3. **Edit-Check Regression Evaluation:** Re-runs edit-check regression cases against amended rule sets, surfacing regressed rule identifiers (`RegressedRuleIds`) before amendment promotion.
4. **21 CFR Part 11 Provenance & Audit:** Every compilation build and amendment impact assessment is recorded with authenticated actor attribution, injected `IGxPClock` UTC timestamp, mandatory reason for change, and Merkle-chained `IGxPMerkleAuditService` entries.

## Security & Persistence Controls

- **Fail-Closed Authorization:** All `/api/v1/blueprint/*` endpoints require authentication (`RequireAuthorization()`) and explicit GxP capability checks (`RequireGxPCapability(...)`).
- **Schema & Tenant Isolation:** `BlueprintDbContext` inherits `GxPModuleDbContext` targeting schema `blueprint`. Every entity implements `IGxPAuditable`, maps `tenant_id` (`NOT NULL`), enforces optimistic concurrency via `VersionIndex`, uses `DeleteBehavior.Restrict`, and enables forced PostgreSQL RLS via `GxPTenantRlsSql.EnableForTenantColumn(...)` on `audit_log_entries` and all domain tables.

## Legacy Compatibility Bridge

- **`apps/designer/`**: Transitional legacy standalone USDM designer service. New Blueprint compilation and amendment regression capabilities land in `products/blueprint/`; legacy Designer endpoints retain bridge compatibility during Phase 4 migration.
