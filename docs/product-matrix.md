# Cadence Clinical product matrix

[Product Taxonomy and Branding ADR](adr/platform/2026-12-01-product-taxonomy-and-branding.md) locks the 2+8 taxonomy.
The [decision register](adr/README.md) maps active ADRs to these product scopes.
This matrix owns product names, approved responsibilities, accents, target database
schemas, route namespaces, and migration destinations. Each namespace below is a
target contract. The existing paths identify source ownership. Phase 1 keeps
current route handlers, schemas, frontend packages, and runtime entry points intact.

| Foundation        | Owner and scope                                                                                                                                                          | Accent                               | PostgreSQL schema                                    | Target route prefix                              | Source → destination                                                                                                                                           |
| ----------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------ | ------------------------------------ | ---------------------------------------------------- | ------------------------------------------------ | -------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Cadence Core      | Platform team. Canonical USDM protocol graph, study/site/participant registry, bi-temporal history, tenant/site RLS, Part 11 e-signatures and hash-chained Merkle audit. | Charcoal `#1E293B`                   | `core`                                               | `/api/v1/core`                                   | `packages/kernel/` → `platform/core/`; `apps/kernel-api/`, `apps/apphost/`, and gateway authentication from `apps/gateway/` → `platform/host/`                 |
| Cadence Workspace | Staff experience team. Unified Vue/Vite SPA, Cmd+K, shared clinical tables, Subject/Site/Protocol drawers, governed AI proposals.                                        | Crisp neutral with active app accent | `workspace` for staff preferences and workflow state | Staff shell `/`, shared APIs `/api/v1/workspace` | `apps/web/`, `packages/ui/`, `apps/intelligence/`, `apps/notifications/`, `apps/tickets/`, and staff-edge routing from `apps/gateway/` → `platform/workspace/` |

| Product           | Tier and pillar                                    | Owner and scope                                                                                                                              | Accent           | PostgreSQL schema                       | Target route prefix                                                                             | Source → destination                                                                                                                                                                                                |
| ----------------- | -------------------------------------------------- | -------------------------------------------------------------------------------------------------------------------------------------------- | ---------------- | --------------------------------------- | ----------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Cadence Blueprint | 1 · Protocol and study design                      | Study design. USDM/DDF compiler, amendment blast-radius and edit-check regression.                                                           | Indigo           | `blueprint`                             | `/blueprint`, `/api/v1/blueprint`                                                               | `apps/designer/`, study design content from `apps/knowledge/`, `packages/ddf/` → `products/blueprint/`                                                                                                              |
| Cadence Folio     | 1 · Site operations and trial conduct              | Electronic data capture. eCRF, query resolution, SDV/SDR, eSource intake.                                                                    | Cobalt           | `folio`; eCRF kernel module `execution` | `/folio`, `/api/v1/folio`; eCRF `/api/v1/execution/forms` (Kernel Host)                         | Forms, queries, and verification from `apps/execution/`; eSource from `apps/interop/` → `products/folio/`; eCRF kernel module `apps/execution/module/` → `products/folio/Cadence.Products.Folio.Ecrf/` (Phase 5C-1) |
| Cadence Atlas     | 1 · Site operations and trial conduct              | Site operations. Greenlight, live DoA-to-RBAC in under one second, risk-based monitoring visits, eTMF/eISF.                                  | Teal             | `atlas`                                 | `/atlas`, `/api/v1/atlas`                                                                       | `apps/ctms/`, `apps/org/`, `apps/etmf/`, `apps/eisf/`, site training/controlled SOPs from `apps/knowledge/`, site compliance from `apps/execution/` → `products/atlas/`                                             |
| Cadence Beacon    | 1 · Participant engagement and evidence collection | Participant experience. Multilingual eConsent, comprehension, biometric liveness, offline mobile/tablet, eCOA/ePRO and amendment re-consent. | Emerald          | `beacon`                                | Staff `/beacon`, `/api/v1/beacon`; participant origin `/` and scoped APIs `/api/v1/participant` | `apps/econsent/`, participant workflows from `apps/execution/`, ePRO from `apps/interop/` → `products/beacon/`; `apps/subject-portal/` → `products/beacon/portal/`                                                  |
| Cadence Assure    | 2 · Quality and inspection readiness               | Quality. ICH E6(R3) critical-to-quality, CAPA, live database lock-readiness, one-click PDF/A and Merkle Inspection Evidence Binder.          | Slate-Gold       | `assure`                                | `/assure`, `/api/v1/assure`                                                                     | `apps/quality/` and quality projections over kernel contracts → `products/assure/`                                                                                                                                  |
| Cadence Allocate  | 3 · Site operations and trial conduct              | RTSM. Randomization, investigational supply, custody, and restricted unblinding.                                                             | Amber reserved   | `allocate`                              | `/api/v1/allocate`                                                                              | Randomization, IP kits, device accountability, and custody in `apps/execution/` → `products/allocate/`                                                                                                              |
| Cadence Vigil     | 3 · Participant engagement and evidence collection | Safety. SAE reconciliation, safety reporting, and clinical event committees.                                                                 | Crimson reserved | `vigil`                                 | `/api/v1/vigil`                                                                                 | `apps/safety/` and event adjudication in `apps/execution/` → `products/vigil/`                                                                                                                                      |
| Cadence Lens      | 3 · Participant engagement and evidence collection | Scientific evidence. Labs, reference ranges, imaging, and scientific device data.                                                            | Violet reserved  | `lens`                                  | `/api/v1/lens`                                                                                  | `apps/imaging/`, labs and reference ranges in `apps/execution/`, device evidence in `apps/interop/` → `products/lens/`                                                                                              |

## Migration decision rules

- Target hosts are `Cadence.Platform.Host`, `Cadence.Workspace.Web`, and the
  physically isolated public `Cadence.Beacon.Portal`. Core and products are
  composed in the platform host. Staff and participant clients retain Vue and Vite.
- Shared clinical ownership stays in Core. Folio and Beacon consume canonical
  observation and enrollment contracts. Atlas administers delegation workflows and
  Core owns effective authority. Assure reports lock blockers and Core enforces locks.
- Product folders contain vertical slices. Product-owned schemas have independent
  grants and prohibit cross-schema SQL joins. Aggregate through authorized
  contracts, projections, and durable events. Roles for Folio, Atlas, and Workspace
  have no path to read Allocate treatment arms.
- File storage for essential documents from `apps/fileshare/` belongs with Atlas
  through the shared storage port. Any remaining general file-sharing capability,
  `apps/payments/` finance, and the statistical computing environment in
  `apps/interop/` require a disposition during the Phase 4 shell and Phase 5
  execution migration work. They carry no additional commercial ownership or pilot scope.
- Phase 5B composes all 8 product modules in `Cadence.Platform.Host`, including
  the Tier 3 Lens (`lens`) and Vigil (`vigil`) modules with no UI. Beacon owns
  ePRO offline replay. `apps/execution/` stays in service until the Phase 5C
  durable Folio and Allocate cutover. Phase 5D covers durable ePRO in
  `apps/interop/` and the remaining legacy imaging and safety ratchets.
- Phase 5C-1 retires `apps/execution/module/`. Its eCRF kernel module moves
  unchanged into `products/folio/Cadence.Products.Folio.Ecrf/` and keeps the
  `execution` schema and kernel command path
  ([ADR-PLATFORM-20261204](adr/platform/2026-12-04-folio-ecrf-kernel-module-boundary.md)).
  Phase 5C-2 retires `apps/execution/src/` and deletes `apps/execution/`,
  repointing consumers to `Cadence.Platform.Host` and canonical product routes.
- Preserve compatibility until named real-path checks pass. Expose human-readable
  product and workflow names in the UI. The 85% / 15% / 0% split governs work.
