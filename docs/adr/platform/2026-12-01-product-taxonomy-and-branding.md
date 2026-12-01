# ADR-PLATFORM-20261201-product-taxonomy-and-branding: Product Taxonomy and Branding

- **Status:** Accepted
- **ID:** ADR-PLATFORM-20261201-product-taxonomy-and-branding
- **Date:** 2026-12-01
- **Last-Revised:** 2026-12-01
- **Category:** platform
- **Scope:** Cross-Cutting
- **GxP-Impact:** 21 CFR Part 11, ICH E6(R3), USDM/DDF, Blinding/RLS, Data Integrity
- **Supersedes:** ADR-016, ADR-046, ADR-051, ADR-053, ADR-055, ADR-060, ADR-100, ADR-2161, ADR-2169, ADR-2171, ADR-2177, ADR-2179, ADR-2180, ADR-2181, ADR-2182, ADR-2183, ADR-2191, ADR-2199, ADR-2213, ADR-2219, ADR-2227, ADR-2239, ADR-2271, ADR-2286, ADR-2318, ADR-2345, ADR-2346, ADR-2347, ADR-2350, ADR-2362, ADR-2370, ADR-2403, ADR-2407, ADR-2412, ADR-2426, ADR-2448, ADR-2451, ADR-2642, ADR-2643, ADR-KERNEL-20261128-consolidate-delegation-of-authority-onto-kernel-grants-and-unify-protocol-training-in-knowledge
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** None
- **Enforced-By:** tests/architecture/ModuleBoundaryTests.cs, tests/architecture/GxpComplianceTests.cs, tests/architecture/LegacyRatchetTests.cs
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
- Keep Phases 1–3 additive at the runtime boundary. Relocation begins in Phase 4.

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
Core provides `Cadence.Kernel.Time.IClock` as the canonical wall-clock abstraction.
Clinical code injects it for recorded time and uses `FakeClock` in tests. The
kernel specification governs clinical valid time separately.

## 5. Consequences & Trade-offs

- Core owns the canonical USDM protocol graph, registries, bi-temporal history,
  scope and authority, e-signatures, and hash-chained Merkle audit evidence.
- Workspace owns shared staff navigation, search, clinical tables, and detail
  drawers. Governed AI proposals require verifiable citations and human sign-off.
- Existing database schemas, service routes, and deployment entry points need
  compatibility during migration. Any exceptions are removed when evidence proves
  the replacement works in the real host and database.

## 6. Implementation & Verification

### Seven-phase master roadmap

| Phase                                                | Delivery and exit evidence                                                                                                                                                                                               | Live P1 closure                                                                   |
| ---------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ | --------------------------------------------------------------------------------- |
| 1. Foundation lock (complete)                        | Publish the taxonomy, .NET guardrails, `DESIGN.md`, domain charters, and Stitch Steer evidence in suggestion mode.                                                                                                       | Baseline and owners for all eight findings.                                       |
| 2. Institutional ADR governance                      | Reconcile the entire ADR corpus, publish the decision registry and active scope index, and run graph checks in CI. Preserve all existing runtime paths.                                                                  | —                                                                                 |
| 3. Frontend constitution                             | Define the Vue 3 and Vite architecture, executable guardrails, and shared clinical UI primitives.                                                                                                                        | —                                                                                 |
| 4. Modular monolith spine and first product shells   | Establish `Cadence.Core.GxP`, `Cadence.Platform.Host`, `Cadence.Beacon.Portal`, and the Blueprint, Atlas, Beacon, and Assure shells. Exercise scoped clinical mutations, authority, and participant perimeter isolation. | `b0cae243`, `e3cedc42`, `d8e860e5`                                                |
| 5. Execution decomposition                           | Move Folio, Allocate, Lens, and Vigil capabilities out of `apps/execution/`. Prove enrollment synchronization and the dedicated Allocate role and RLS with PostgreSQL.                                                   | `1f920117`                                                                        |
| 6. Governed AI, real-stack Aspire E2E, and Stitch v2 | Exercise registered tasks, server-owned evaluations, and signed, cited proposals. Retire MSW from real-stack acceptance journeys and cut Stitch over to the verified four-pillar context.                                | `a816c3ec`, `a52c7730`, `a03fb0f8`, `4987adaf`                                    |
| 7. Tier 1 golden path and inspection binder (v1.0)   | Demonstrate the end-to-end synthetic study, four-pillar Workspace, stress benchmarks, lock readiness, and the Assure Inspection Evidence Binder.                                                                         | Verify all eight closures and the scorecard before considering further Tier 3 UI. |

Phase 3 reserves `ADR-FRONTEND-20261201-vue-frontend-constitution` at
`docs/adr/frontend/2026-12-01-vue-frontend-constitution.md`.

The Executive Parity Scorecard requires version-pinned Blueprint compilation and
amendment regression evidence, Folio real-path eCRF to verification and correction,
Atlas greenlight and delegation-to-effective-authority latency below one second,
Beacon multilingual consent and recoverable offline eCOA, and Assure critical-to-quality,
lock-readiness, and inspection retrieval evidence. The domain charters define
cross-cutting acceptance evidence and controls.

Each P1 remains open until its named regression scenario passes on the intended
execution path. Preserve the source insight ID and evidence at closure.
