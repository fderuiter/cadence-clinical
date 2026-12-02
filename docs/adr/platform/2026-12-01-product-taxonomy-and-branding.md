# ADR-PLATFORM-20261201-product-taxonomy-and-branding: Product Taxonomy and Branding

- **Status:** Accepted
- **Date:** 2026-12-01
- **Deciders:** Cadence Clinical

## 1. Context & Problem Statement

Cadence Clinical needs a single product and delivery contract while the existing
services converge on the Clinical Kernel. The [kernel specification](../../kernel/CLINICAL_KERNEL_SPECIFICATION.md)
governs clinical truth and invariants. This decision governs packaging, target
topology, priorities, and migration ownership.

## 2. Decision Drivers & Constraints

- Protect one authoritative record, tenant isolation, and verifiable clinical evidence.
  Standard audit logging follows PRD-SYS-001.
- Deliver Tier 1 pilot evidence before expanding the commercial breadth.
- Preserve Vue 3, Vite, and the shared UI during the migration.
- Keep Phase 1 additive at the runtime boundary. Relocation begins in Phase 2.

## 3. Options Considered

1. Keep commercial products aligned to individual existing services. This minimizes
   naming changes but ties the buyer's experience to transitional deployment seams.
2. Adopt a two-component foundation and eight commercial products. This establishes
   stable ownership and a unified experience while requiring a staged migration.

## 4. Decision Outcome

Adopt option 2. **Cadence Core** and **Cadence Workspace** are always included.
The [product matrix](../../product-matrix.md) is the canonical inventory of names,
ownership, accents, schemas, routes, and destination paths.

| Lifecycle pillar                               | Products                                       |
| ---------------------------------------------- | ---------------------------------------------- |
| Protocol and study design                      | Cadence Blueprint                              |
| Site operations and trial conduct              | Cadence Atlas, Cadence Folio, Cadence Allocate |
| Participant engagement and evidence collection | Cadence Beacon, Cadence Vigil, Cadence Lens    |
| Quality and inspection readiness               | Cadence Assure                                 |

Delivery capacity is allocated 85% to Tier 1 (Blueprint, Folio, Atlas, Beacon),
15% to Tier 2 (Assure), and 0% to Tier 3 (Allocate, Vigil, Lens). Tier 3 contracts
are frozen and new Tier 3 UI is gated on Tier 1 external pilot readiness.

The three Aspire deployment hosts are `Cadence.Platform.Host` for Core and the
product modules, `Cadence.Workspace.Web` for the Vue/Vite staff SPA, and the
physically isolated public edge `Cadence.Beacon.Portal` for the Vue/Vite participant
experience. The Phase 1 frontend locations are `apps/web`, `apps/subject-portal`,
and `packages/ui`. The phased destination is a vertical-slice layout under
`platform/` and `products/`.

PostgreSQL uses one schema per product and prohibits cross-schema SQL joins.
Modules compose through authorized kernel contracts and public product contracts.
Allocate uses a dedicated PostgreSQL role and mandatory row-level security. The
Folio, Atlas, and Workspace roles receive neither grants to treatment arms nor
membership in a role that can read them. The public Beacon host uses independent
deployment and identities and a narrow participant contract to reach the platform.

## 5. Consequences & Trade-offs

- Core owns the canonical USDM protocol graph, registries, bi-temporal history,
  scope and authority, e-signatures, and hash-chained Merkle audit evidence.
- Workspace owns shared staff navigation, search, clinical tables, and detail
  drawers. Governed AI proposals require verifiable citations and human sign-off.
- Existing database schemas, service routes, and deployment entry points need
  compatibility during migration. Any exceptions are removed when evidence proves
  the replacement works in the real host and database.

## 6. Implementation & Verification

| Phase                              | Delivery and exit evidence                                                                                                                                                                        | Live P1 closure                                                                                                                                            |
| ---------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ---------------------------------------------------------------------------------------------------------------------------------------------------------- |
| 1. Foundation lock                 | Adopt this decision, publish domain and visual contracts, execute architecture checks, and sync Stitch Steer evidence in suggestion mode.                                                         | Establish the baseline and owners for all eight findings.                                                                                                  |
| 2. Core and platform cutover       | Establish host and slice boundaries, shared command and audit path, tenant/site RLS, and restricted Allocate database roles. Exercise signed, scoped mutations and blinding with real PostgreSQL. | `d8e860e5` direct state writes and commits, `e3cedc42` static permission bindings. Ratchet legacy exceptions through Phase 3 as slices migrate.            |
| 3. Product and perimeter migration | Exercise Atlas greenlight and delegation, authoritative enrollment, signed changes, and physical Beacon perimeter isolation through the target hosts.                                             | `b0cae243` Atlas onboarding entitlements, `1f920117` enrollment status sync. Verify resolution of the final Phase 2 ratchet entries.                       |
| 4. Tier 1 and AI harness           | Execute real browser traces, registered and qualified tasks, server-owned evaluations, and signed, cited proposals. Cut over Stitch to the verified v2 context.                                   | `a816c3ec` mock-forced E2E, `a52c7730` unregistered Tier 1/2 tasks, `a03fb0f8` client-supplied evaluation runs, `4987adaf` hardcoded signing availability. |
| 5. Pilot and inspection evidence   | Demonstrate a reproducible end-to-end synthetic study, validated lock readiness, and an Assure evidence binder. Document the external pilot decision and scope.                                   | Verify closure evidence for all eight findings and the scorecard before considering further Tier 3 UI.                                                     |

The Executive Parity Scorecard requires version-pinned Blueprint compilation and
amendment regression evidence, Folio real-path eCRF to verification and correction,
Atlas greenlight and delegation-to-effective-authority latency below one second,
Beacon multilingual consent and recoverable offline eCOA, and Assure critical-to-quality,
lock-readiness, and inspection retrieval evidence. The domain charters define
cross-cutting acceptance evidence and controls.

Each P1 remains open until its named regression scenario passes on the intended
execution path. Preserve the source insight ID and evidence at closure.
