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

1. **`Startup/` — Authoritative 6-Facet Site Greenlight & Activation Readiness:** Persists `AtlasSiteGreenlightRecord` in schema `atlas` (`AtlasDbContext`), verifies `EssentialDocumentsFiled` against persisted `SiteComplianceCache` / `AtlasEssentialDocumentRecord` and `StaffDelegated` against active `AtlasDoaAssignmentRecord` entries, enforces single-use 21 CFR Part 11 `X-Sig-Token` signing (`RequireGxPProductSignature("atlas.greenlight.certify", ...)`) on `POST /api/v1/atlas/startup/greenlight/certify`, issues an HMAC-SHA256 greenlight token sealed with `GATEWAY_SECRET`, and records immutable Merkle audit evidence via `IGxPMerkleAuditService`. `/api/v1/atlas/startup/*` and `/api/v1/atlas/sites/{siteId}/activate` are the sole authoritative Tier 1 Golden Path greenlight and activation gate.
2. **`Delegation/` — Live DoA-to-RBAC Governance (`< 1s` Propagation):** Persists `AtlasDoaAssignmentRecord` in schema `atlas` (`AtlasDbContext`) and retires the legacy `CtmsKernelTrustClient` HTTP indirection pattern in favor of direct in-process Core `IGxPAuthorityStore` and `IGxPAuthorityEvaluator` invocations. Every DoA grant and revocation binds a 21 CFR Part 11 electronic signature via `IGxPESignatureService`, commits to `IGxPAuthorityStore`, verifies effective RBAC state immediately, and measures `PropagationLatencyMs` (`< 1000ms`).
3. **`Monitoring/` — Risk-Based Monitoring Visits:** Persists `AtlasMonitoringVisitRecord` in schema `atlas` (`AtlasDbContext`), schedules monitoring visits, records visit completion reports and findings, and tracks supervisory review state with Merkle-chained audit records.
4. **`Documents/` — eTMF/eISF Essential Document Filing:** Persists `AtlasEssentialDocumentRecord` metadata in schema `atlas` (`AtlasDbContext`) and stores/retrieves regulatory essential document payloads behind the narrow `IAtlasEssentialDocumentStoragePort` contract per `ADR-PLATFORM-20261201-non-commercial-capability-dispositions` (`docs/adr/platform/2026-12-01-non-commercial-capability-dispositions.md`), with zero direct coupling to legacy `apps/fileshare/`.
5. **`Compliance/` — Unified Site Activation Gate & eTMF Webhooks (Phase 5C-2):** Persists `SiteComplianceCache` and bitemporal `SiteActivationPeriod` records in schema `atlas` (`AtlasDbContext`), receives signed completeness webhooks at `/api/v1/atlas/webhooks/etmf` and `/batch`, and enforces BOTH `SiteComplianceCache.IsComplete` AND a persisted, Part 11 certified `AtlasSiteGreenlightRecord` (with valid HMAC greenlight token) at `POST /api/v1/atlas/sites/{siteId}/activate`, returning HTTP `422 Unprocessable Entity` with structured unfulfilled-facet diagnostics when blocked.

## Blinding & Allocation Isolation

- **Zero Allocate Coupling:** `Cadence.Products.Atlas` and `Cadence.Products.Atlas.Contracts` have zero project or assembly references to `Cadence.Products.Allocate*`.
- **Runtime Role Denial:** Atlas endpoints and delegation workflows explicitly reject any `allocate.*` capability token (including `allocate.treatment_arm.read`) and deny treatment-arm visibility for Atlas runtime roles (`cra`, `ctm`, `site_coordinator`, `atlas_*`).

## Legacy Compatibility Bridge

- **`apps/ctms/` (`StartupGreenlightEndpoints`)**: **Deprecated transitional compatibility routes.** Legacy CTMS greenlight endpoints (`/api/v1/ctms/startup/*`) are retained temporarily for Phase 4 unit test compatibility only and are superseded by Cadence Atlas (`/api/v1/atlas/startup/*` and `/api/v1/atlas/sites/{siteId}/activate`) as the sole authoritative Tier 1 Golden Path site greenlight and activation gate.
- **`apps/fileshare/`**: Non-commercial general ad-hoc file-sharing service frozen per `ADR-PLATFORM-20261201-non-commercial-capability-dispositions`; essential clinical document storage is owned by Cadence Atlas via `IAtlasEssentialDocumentStoragePort`.
