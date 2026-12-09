<div align="center">
  <img src="docs/assets/cadence-social-preview.jpeg" alt="Cadence Clinical — Clinical Trial Operating System" width="100%" />

  <h1>Cadence Clinical</h1>

  <p><strong>The Clinical Trial Operating System.</strong></p>
  <p>Unifying protocol design, electronic data capture, site operations, eTMF, participant eConsent/eCOA, and inspection readiness on one immutable, 21 CFR Part 11-native clinical kernel.</p>

  <p>
    <a href="https://github.com/fderuiter/cadence-clinical/actions/workflows/ci.yml"><img src="https://img.shields.io/github/actions/workflow/status/fderuiter/cadence-clinical/ci.yml?branch=main&style=for-the-badge&label=CI&color=0F766E&labelColor=1E293B" alt="CI Status" /></a> <!-- deid-ignore -->
    <a href="https://dotnet.microsoft.com/"><img src="https://img.shields.io/badge/.NET-11%20%7C%20C%23%2015-4338CA?style=for-the-badge&labelColor=1E293B" alt=".NET 11 | C# 15" /></a> <!-- deid-ignore -->
    <a href="https://www.postgresql.org/"><img src="https://img.shields.io/badge/PostgreSQL-18%20RLS-1D4ED8?style=for-the-badge&labelColor=1E293B" alt="PostgreSQL 18 RLS" /></a> <!-- deid-ignore -->
    <a href="https://vuejs.org/"><img src="https://img.shields.io/badge/Vue%203-Vite-047857?style=for-the-badge&labelColor=1E293B" alt="Vue 3 + Vite" /></a> <!-- deid-ignore -->
    <a href="docs/SDLC/SDLC_Documentation_Suite.md"><img src="https://img.shields.io/badge/21%20CFR%20Part%2011-ICH%20E6(R3)-854D0E?style=for-the-badge&labelColor=1E293B" alt="21 CFR Part 11 · ICH E6(R3)" /></a> <!-- deid-ignore -->
    <a href="LICENSE"><img src="https://img.shields.io/badge/License-Proprietary-475569?style=for-the-badge&labelColor=1E293B" alt="License: Proprietary" /></a> <!-- deid-ignore -->
  </p>

  <p>
    <a href="#mission">Mission</a> &middot;
    <a href="#platform-suite">Platform Suite</a> &middot;
    <a href="#architecture">Architecture</a> &middot;
    <a href="#gxp--security">GxP &amp; Security</a> &middot;
    <a href="#quick-start">Quick Start</a> &middot;
    <a href="#documentation">Documentation</a>
  </p>
</div>

> [!IMPORTANT]
> **Pre-release evaluation platform.** Cadence Clinical is in active development and is not yet validated for live patient trials. Local containers, identity realms, and seed data are synthetic. Explore the [documentation portal](https://fderuiter.github.io/cadence-clinical/), [interactive staff demo](https://fderuiter.github.io/cadence-clinical/demo/), and [participant portal demo](https://fderuiter.github.io/cadence-clinical/subject-portal/) directly in your browser, or see [SUPPORT.md](SUPPORT.md) for pilot and commercial inquiries.

---

<a id="mission"></a>

## Mission

Clinical trials still stall because sponsors and CROs wire together six to ten disconnected legacy vendors — separate EDC, CTMS, eTMF, eConsent, RTSM, and safety silos — bridged by manual reconciliation, brittle CSV exports, and months-long study builds. Cadence Clinical replaces that patchwork with one unified clinical operating system where regulatory compliance is enforced by the runtime rather than assembled in spreadsheets before an FDA inspection.

### Platform Design Targets

| Clinical Workflow                    | Legacy Fragmented Stack                                   | Cadence Clinical Target                                                         |
| ------------------------------------ | --------------------------------------------------------- | ------------------------------------------------------------------------------- |
| **New Study Build**                  | Weeks of manual form, visit, and edit-check configuration | **`< 15 minutes`** compiled directly from canonical CDISC USDM protocol models  |
| **Protocol Amendments**              | Manual cross-system impact reviews across vendor silos    | **`< 60 seconds`** deterministic blast-radius and edit-check regression dry-run |
| **Site Delegation (DoA) Revocation** | Delayed support tickets across separate portals           | **`< 1 second`** real-time authority revocation across the entire platform      |
| **Participant Onboarding**           | Multi-login paper or static PDF consent friction          | **`< 4 minutes`** offline-resilient, comprehension-gated mobile/tablet eConsent |
| **Site Staff Experience**            | Five or more logins and disjointed browser tabs           | **`1` login**, **`1` universal Subject / Site / Protocol slide-over drawer**    |
| **Regulatory Inspection**            | Weeks reconciling audit trails and binder exports         | **One-click** signed, hash-chained CSA PDF/A Inspection Evidence Binder         |

### The Unified Clinical Lifecycle

Every clinical workflow operates over a single bitemporal clinical spine (**K-TRUTH-1**): products own their operational workflows while `Cadence Core` owns canonical clinical truth, authority, and provenance.

```mermaid
flowchart LR
  BP["Cadence Blueprint<br/>USDM Protocol &amp; Amendments"]
  AT["Cadence Atlas<br/>Site Greenlight, DoA &amp; eTMF"]
  BC["Cadence Beacon<br/>Participant eConsent &amp; eCOA"]
  FO["Cadence Folio<br/>eCRF Entry, Queries &amp; SDV"]
  AS["Cadence Assure<br/>Lock Readiness &amp; Binder"]
  CO["Cadence Core<br/>Bitemporal USDM, Authority &amp; Part 11 Merkle Audit Spine"]

  BP --> AT --> BC --> FO --> AS
  BP -.-> CO
  AT -.-> CO
  BC -.-> CO
  FO -.-> CO
  AS -.-> CO
```

---

<a id="platform-suite"></a>

## The 2+8 Product Suite

Cadence Clinical is structured around two shared foundation layers and eight modular clinical products (defined normatively in [docs/product-matrix.md](docs/product-matrix.md)).

### Platform Foundation (Always Included)

- **Cadence Core** — Canonical CDISC USDM protocol graph, study/site/participant registry, bitemporal history, forced tenant and site Row-Level Security, 21 CFR Part 11 e-signatures, and SHA-256 hash-chained Merkle audit trail.
- **Cadence Workspace** — Unified clinical staff SPA (`Vue 3 + Vite`), universal `Cmd+K` navigation, shared clinical tables, universal Subject/Site/Protocol slide-over drawers, and human-in-the-loop governed AI proposal review.

### Commercial Product Suite

| Product               | Pillar                                | Tier                              | Clinical Scope                                                                                                      | Charter                                     |
| --------------------- | ------------------------------------- | --------------------------------- | ------------------------------------------------------------------------------------------------------------------- | ------------------------------------------- |
| **Cadence Blueprint** | Protocol &amp; Study Design           | Flagship Wedge                    | Executable USDM/DDF study compiler, amendment blast-radius simulation, edit-check regression                        | [PRODUCT.md](products/blueprint/PRODUCT.md) |
| **Cadence Folio**     | Site Operations &amp; Trial Conduct   | Flagship Wedge                    | Electronic data capture (eCRF), query resolution, SDV/SDR workflows, eSource intake                                 | [PRODUCT.md](products/folio/PRODUCT.md)     |
| **Cadence Atlas**     | Site Operations &amp; Trial Conduct   | Flagship Wedge                    | Site greenlight gates, live `< 1s` DoA-to-RBAC authority, risk-based monitoring, eTMF/eISF                          | [PRODUCT.md](products/atlas/PRODUCT.md)     |
| **Cadence Beacon**    | Participant Engagement &amp; Evidence | Flagship Wedge                    | Multilingual eConsent, comprehension checks, biometric liveness, offline mobile/tablet eCOA/ePRO, re-consent        | [PRODUCT.md](products/beacon/PRODUCT.md)    |
| **Cadence Assure**    | Quality &amp; Inspection Readiness    | Inspection &amp; Quality          | ICH E6(R3) critical-to-quality dashboards, CAPA, live database lock-readiness, CSA PDF/A + Merkle Inspection Binder | [PRODUCT.md](products/assure/PRODUCT.md)    |
| **Cadence Allocate**  | Site Operations &amp; Trial Conduct   | Specialized Extension (API-First) | Randomization, investigational supply custody, and PostgreSQL role-isolated unblinding                              | [PRODUCT.md](products/allocate/PRODUCT.md)  |
| **Cadence Vigil**     | Participant Engagement &amp; Evidence | Specialized Extension (API-First) | Safety case intake, SAE reconciliation, E2B(R3) reporting, and clinical event committees                            | [PRODUCT.md](products/vigil/PRODUCT.md)     |
| **Cadence Lens**      | Participant Engagement &amp; Evidence | Specialized Extension (API-First) | Central labs, reference ranges, medical imaging de-identification, and scientific device evidence                   | [PRODUCT.md](products/lens/PRODUCT.md)      |

> Specialized Extensions (`Allocate`, `Vigil`, `Lens`) run as hard-isolated, API-first backend modules with dedicated database schemas and strict blinding boundaries.

---

<a id="architecture"></a>

## Architecture &amp; Zero-Trust Isolation

Cadence Clinical runs as a modular monolith orchestrated by **.NET Aspire** across three isolated runtime hosts, keeping operational complexity low while enforcing strict perimeter boundaries between staff operations, regulated persistence, and public participant traffic.

```mermaid
flowchart TB
  subgraph Clients["Web &amp; Mobile Clients"]
    WEB["Cadence.Workspace.Web<br/>Staff SPA (Vue 3 + Vite)"]
    PORTAL_UI["Participant PWA<br/>Mobile / Tablet eConsent &amp; eCOA"]
  end

  subgraph Edge["Isolated Public Participant Edge"]
    BEACON_EDGE["Cadence.Beacon.Portal<br/>Physically Isolated, DB-Free Edge<br/>Dedicated Auth &amp; Rate-Limit Perimeter"]
  end

  subgraph Platform["Core Platform Host (.NET 11 Modular Monolith)"]
    HOST["Cadence.Platform.Host<br/>Signed Gateway Identity &amp; CallerScope"]
    CORE["Cadence Core<br/>Kernel Command Pipeline, Authority &amp; Merkle Audit"]
    MODS["Product Vertical Slices<br/>Blueprint | Folio | Atlas | Beacon | Assure | Allocate | Vigil | Lens"]
    HOST --> CORE
    HOST --> MODS
    MODS --> CORE
  end

  subgraph Data["PostgreSQL 18 — Schema-per-Product &amp; Forced Tenant RLS"]
    PG_CORE[("core schema<br/>Bitemporal Truth &amp; Audit")]
    PG_PROD[("product schemas<br/>Zero Cross-Schema Joins")]
    PG_ALLOC[("allocate schema<br/>RESTRICTIVE Blinding Role Barrier")]
  end

  WEB --> HOST
  PORTAL_UI --> BEACON_EDGE
  BEACON_EDGE -->|"Narrow Scoped Contract"| HOST
  CORE --> PG_CORE
  MODS --> PG_PROD
  MODS -.->|"Dedicated Role Only"| PG_ALLOC
```

---

<a id="gxp--security"></a>

## Compliance &amp; Engineering Moat

| Pillar                                           | Architectural Guarantee                                                                                                                                                                                                                                                                                                                                 |
| ------------------------------------------------ | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| **21 CFR Part 11 &amp; ALCOA+ by Construction**  | Atomic hash-chained Merkle audit logs commit inside the same transaction as regulated clinical writes. Single-use, replay-proof e-signatures bind verified signer identity, intent, and `IClock` timestamp to exact record revisions. Living GxP specifications live in [docs/SDLC/](docs/SDLC/SDLC_Documentation_Suite.md).                            |
| **Cryptographic &amp; Database-Level Isolation** | Forced PostgreSQL 18 tenant Row-Level Security applies to every domain and audit table under the runtime role. Cross-schema SQL joins are prohibited, `Allocate` treatment arms sit behind a `RESTRICTIVE` non-bypass PostgreSQL role barrier, and `Cadence.Beacon.Portal` deploys as a DB-free public edge with zero shared staff auth or sessions.    |
| **Executable Architecture Governance**           | Solution-wide architecture test suites enforce module boundaries, zero-regression authority and persistence ratchets, banned wall-clock time APIs (`IClock` only), a machine-verified Architecture Decision Register ([docs/adr/README.md](docs/adr/README.md)), and strict frontend design-system and bundle-budget policies ([DESIGN.md](DESIGN.md)). |
| **Governed, Human-in-the-Loop AI**               | The clinical AI runtime runs scoped workflows with server-attested evaluations, clickable source citations, and zero silent clinical mutations. Every proposed clinical record change requires explicit human review and Part 11 electronic sign-off before execution.                                                                                  |

---

<a id="quick-start"></a>

## 60-Second Quick Start

### Prerequisites

- **.NET 11 SDK** (pinned in [`global.json`](global.json))
- **Node.js 22+ &amp; pnpm** (pinned in [`package.json`](package.json))
- **Docker** (for local PostgreSQL 18 and Keycloak containers)

See [docs/LOCAL_DEV_ENVIRONMENT.md](docs/LOCAL_DEV_ENVIRONMENT.md) for machine bootstrap details or run `make setup` to provision the full local toolchain non-interactively.

### Running the services

```bash
# 1. Install workspace dependencies and restore the .NET 11 solution
pnpm install --frozen-lockfile && dotnet restore Cadence.sln

# 2. Boot the local platform (PostgreSQL 18, Keycloak, Aspire hosts, and web clients)
pnpm cadence dev

# 3. Verify solution build and architecture invariants
dotnet build Cadence.sln && dotnet test tests/architecture/Cadence.Architecture.Tests.csproj
```

Services fail closed at startup without configured secrets (`GATEWAY_SECRET`, `OIDC_AUTHORITY`, `ConnectionStrings__cadence`, and `AUDIT_LOG_SECRET_KEY`). Local development templates live in [`.env.example`](.env.example), and full configuration references live in [docs/ENVIRONMENT_VARIABLES.md](docs/ENVIRONMENT_VARIABLES.md). To run via Docker Compose instead of `.NET Aspire`, use `docker compose -f docker/docker-compose.yml up -d --build`.

<details>
<summary><strong>Developer &amp; Verification Commands</strong></summary>

| Task                                                   | Command                                                                        |
| ------------------------------------------------------ | ------------------------------------------------------------------------------ |
| Full .NET solution build (warnings as errors)          | `dotnet build Cadence.sln`                                                     |
| Module architecture &amp; ADR governance tests         | `dotnet test tests/architecture/Cadence.Architecture.Tests.csproj`             |
| Solution architecture sentinels                        | `dotnet test tests/Cadence.ArchitectureTests/Cadence.ArchitectureTests.csproj` |
| .NET unit test suite                                   | `dotnet test tests/Cadence.UnitTests/Cadence.UnitTests.csproj`                 |
| Frontend typecheck, policy ratchet &amp; bundle budget | `pnpm -r typecheck && pnpm frontend:policy && pnpm frontend:bundle`            |
| Frontend unit test suite                               | `pnpm test`                                                                    |
| All Cadence CLI quality gates                          | `pnpm cadence check`                                                           |
| OpenAPI contract sync                                  | `pnpm cadence sync-openapi-spec`                                               |
| ADR register regeneration &amp; validation             | `node scripts/generate-adr-register.mjs && pnpm cadence check adrs`            |
| Requirement traceability check &amp; GxP preview       | `pnpm cadence check rtm && pnpm cadence gxp sync`                              |
| Local VitePress documentation portal                   | `pnpm docs:dev`                                                                |

Full CLI command reference: [docs/cli.md](docs/cli.md).

</details>

---

<a id="documentation"></a>

## Documentation

| Audience                                   | Starting Points                                                                                                                                                                                                            |
| ------------------------------------------ | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| **Clinical &amp; Product Leaders**         | [Product Matrix](docs/product-matrix.md) &middot; [Clinical Kernel Specification v0.2](docs/kernel/CLINICAL_KERNEL_SPECIFICATION.md) &middot; [Documentation Index](docs/DOCUMENTATION_INDEX.md)                           |
| **Platform &amp; Product Engineers**       | [Contributor &amp; Agent Guide](AGENTS.md) &middot; [Contributing Workflow](CONTRIBUTING.md) &middot; [Architecture Decision Register](docs/adr/README.md) &middot; [Local Dev Environment](docs/LOCAL_DEV_ENVIRONMENT.md) |
| **QA, Security &amp; Regulatory Auditors** | [SDLC &amp; GxP Validation Suite](docs/SDLC/SDLC_Documentation_Suite.md) &middot; [Security Policy](SECURITY.md) &middot; [Environment Variables](docs/ENVIRONMENT_VARIABLES.md)                                           |
| **UI &amp; Design System**                 | [Visual Contract (`DESIGN.md`)](DESIGN.md) &middot; [Frontend Constitution](docs/architecture/frontend-constitution.md) &middot; [Workspace IA Charter](docs/architecture/workspace-ia.md)                                 |

---

## Contributing

Development is currently maintainer-led. Share workflow feedback, clinical requirements, and product ideas in [GitHub Discussions](https://github.com/fderuiter/cadence-clinical/discussions) using synthetic examples only — never post real patient data or confidential study details.

- **Workflow &amp; Standards:** [CONTRIBUTING.md](CONTRIBUTING.md) &middot; [AGENTS.md](AGENTS.md)
- **Security Disclosures:** [SECURITY.md](SECURITY.md)
- **Pilots &amp; Commercial Inquiries:** [SUPPORT.md](SUPPORT.md)
- **License:** Proprietary — All rights reserved. See [LICENSE](LICENSE).
