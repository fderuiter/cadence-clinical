# Cadence Atlas

| Attribute           | Value                                                          |
| ------------------- | -------------------------------------------------------------- |
| **Tier**            | Tier 1 (Core Clinical Pilot Scope)                             |
| **Visual Accent**   | Teal (`#0D9488` / `--accent-atlas`)                            |
| **Schema**          | `atlas` (PostgreSQL, forced tenant RLS on every table)         |
| **API Prefix**      | `/api/v1/atlas` (hosted in `Cadence.Platform.Host`)            |
| **Contracts**       | `products/atlas/Cadence.Products.Atlas.Contracts`              |
| **Module**          | `products/atlas/Cadence.Products.Atlas`                        |
| **Disposition ADR** | `ADR-PLATFORM-20261201-non-commercial-capability-dispositions` |

## Mission & Boundaries

Cadence Atlas owns clinical site operations and trial master file workflows: site startup greenlight readiness, live Delegation of Authority (DoA) governance, risk-based monitoring visit execution, and eTMF/eISF essential document filing.

Per **K-TRUTH-1** and **K-SCOPE-1**, Cadence Core owns canonical study, site, person, and role definitions alongside clinical audit truth. Atlas persists only Atlas workflow records in schema `atlas` using typed kernel identifiers (`ClinicalTenantId`, `ClinicalStudyId`, `ClinicalSiteId`) and never duplicates canonical entities or joins across schemas.

## Vertical Slices

1. **`Startup/` — Site Greenlight & Activation Readiness:** Evaluates 6-facet startup readiness checklists over Core contracts and certifies site activation with immutable Merkle audit evidence via `IGxPMerkleAuditService`.
2. **`Delegation/` — Live DoA-to-RBAC Governance (`< 1s` Propagation):** Retires the legacy `CtmsKernelTrustClient` HTTP indirection pattern in favor of direct in-process Core `IGxPAuthorityStore` and `IGxPAuthorityEvaluator` invocations. Every DoA grant and revocation binds a 21 CFR Part 11 electronic signature via `IGxPESignatureService`, commits to `IGxPAuthorityStore`, verifies effective RBAC state immediately, and measures `PropagationLatencyMs` (`< 1000ms`).
3. **`Monitoring/` — Risk-Based Monitoring Visits:** Schedules monitoring visits, records visit completion reports and findings, and tracks supervisory review state with Merkle-chained audit records.
4. **`Documents/` — eTMF/eISF Essential Document Filing:** Stores and retrieves regulatory essential documents behind the narrow `IAtlasEssentialDocumentStoragePort` contract per `ADR-PLATFORM-20261201-non-commercial-capability-dispositions` (`docs/adr/platform/2026-12-01-non-commercial-capability-dispositions.md`), with zero direct coupling to legacy `apps/fileshare/`.
5. **`Compliance/` — Site Activation Compliance & eTMF Webhooks (Phase 5C-2):** Persists `SiteComplianceCache` and bitemporal `SiteActivationPeriod` records in schema `atlas` (`AtlasDbContext`), receives signed completeness webhooks at `/api/v1/atlas/webhooks/etmf` and `/batch`, and gates site activation and compliance queries at `/api/v1/atlas/sites/{siteId}/activate` and `/compliance-status`.

## Blinding & Allocation Isolation

- **Zero Allocate Coupling:** `Cadence.Products.Atlas` and `Cadence.Products.Atlas.Contracts` have zero project or assembly references to `Cadence.Products.Allocate*`.
- **Runtime Role Denial:** Atlas endpoints and delegation workflows explicitly reject any `allocate.*` capability token (including `allocate.treatment_arm.read`) and deny treatment-arm visibility for Atlas runtime roles (`cra`, `ctm`, `site_coordinator`, `atlas_*`).

## Legacy Compatibility Bridge

- **`apps/ctms/`**: Transitional legacy CTMS service. Endpoint authorization calls have been paid down to `RequireDynamicCapability(...)` while preserving existing CTMS unit test compatibility during Phase 4 cutover.
- **`apps/fileshare/`**: Non-commercial general ad-hoc file-sharing service frozen per `ADR-PLATFORM-20261201-non-commercial-capability-dispositions`; essential clinical document storage is owned by Cadence Atlas via `IAtlasEssentialDocumentStoragePort`.
