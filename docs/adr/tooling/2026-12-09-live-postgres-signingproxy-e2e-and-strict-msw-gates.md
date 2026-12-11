# ADR-TOOLING-20261209-live-postgres-signingproxy-e2e-and-strict-msw-gates: Live Postgres SigningProxy E2E and Strict MSW Gates

- **ID:** ADR-TOOLING-20261209-live-postgres-signingproxy-e2e-and-strict-msw-gates
- **Status:** Accepted
- **Date:** 2026-12-09
- **Last-Revised:** 2026-12-10
- **Category:** tooling
- **Scope:** Cross-Cutting
- **GxP-Impact:** 21 CFR Part 11, Data Integrity
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** None
- **Enforced-By:** packages/tooling_core/src/Services/MswContractParityValidatorService.cs, tests/Cadence.E2ETests/Journeys/LiveStackBrowserE2ETests.cs
- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

Browser workflow E2E tests previously booted `apps/web` with `--mode demo` and MSW even when `DEMO_MODE=false` was set in CI, while MSW handlers mounted route-specific handlers before the fail-closed gateway guard, omitted signed endpoints from `SIGNED_ENDPOINT_CONTRACTS`, and synthesized `"Recorded in demo session"` when `X-Change-Reason` was missing. This masked real HTTP/serialization, PostgreSQL persistence, RBAC, and 21 CFR Part 11 e-signature defects (PRD-SYS-050).

## 2. Decision Drivers & Constraints

- **Driver 1:** Browser E2E qualification (`PRD-SYS-050`) must execute against live .NET hosts backed by PostgreSQL 18 without MSW or `page.route` `/api/v1/*` stubs, within the existing 45-minute `accessibility-e2e` job budget.
- **Driver 2:** Static GitHub Pages demos and MSW-backed demo suites must fail closed on missing gateway identity, RBAC, 10-character `X-Change-Reason`, and `X-Sig-Token` headers across all signed endpoints in `docs/SDLC/Signature_Token_Cryptographic_Contract.md`, without reintroducing demo fixtures into non-demo production bundles.

## 3. Options Considered

### Option 1: Pair Live Postgres + Multi-Host SigningProxy E2E with Strict Fail-Closed MSW Gates (Selected)

- **Overview:** Promote `LiveStackSigningProxy` into `Cadence.TestSupport` with `ServiceTopology` longest-prefix routing, persona switching (`/__e2e__/persona`), and real HS256 `X-Sig-Token` issuance (`SigTokenIssuer`); honor `DEMO_MODE=false` in Playwright with a non-demo Vite build and strict `liveTest` fixture; mount fail-closed pre-handler MSW guards before route handlers; remove synthetic reason fallbacks; and register the static `msw-parity` CLI quality gate.
- **Pros:**
  - Satisfies requirement PRD-SYS-050 with real PostgreSQL 18 persistence and zero MSW/Keycloak dependency in CI.
  - Enforces fail-closed parity between MSW handlers, `docs/openapi`, and `docs/SDLC/Signature_Token_Cryptographic_Contract.md`.
- **Cons:**
  - Requires maintaining `apps/web/src/mocks/demo-only-routes.json` for intentionally demo-only routes.

### Option 2: Boot Full Keycloak + Aspire AppHost in CI

- **Overview:** Launch Keycloak and every product container in `accessibility-e2e`.
- **Pros:**
  - Exercises OIDC redirects directly.
- **Cons:**
  - Exceeds CI memory/time budgets and introduces external container flake without improving API/persistence coverage over `LiveStackSigningProxy`.

## 4. Decision Outcome

- **Chosen Option:** Option 1
- **Justification:** Chosen because it delivers real-stack browser-to-PostgreSQL 18 verification for PRD-SYS-050 inside the existing CI budget while preventing MSW drift via a registered `msw-parity` quality gate.

## 5. Consequences & Trade-offs

- **Positive Impact:** Non-demo E2E suites verify real .NET hosts, HMAC v2 headers, HS256 step-up tokens, and PostgreSQL persistence; demo MSW suites fail closed on missing headers and track contract drift automatically.
- **Negative Impact / Technical Debt:** New demo-only MSW routes must be explicitly quarantined in `apps/web/src/mocks/demo-only-routes.json` until backed by OpenAPI operations.
- **Mitigation Strategy:** `cadence check msw-parity` runs in `dotnet-quality` and fails closed on unquarantined or stale routes, missing signed contracts, guard ordering regressions, or synthetic reason fallbacks.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `packages/ui`, `apps/web`, `apps/subject-portal`, `tests/Cadence.TestSupport`, `tests/Cadence.IntegrationTests`, `tests/Cadence.E2ETests`, `packages/tooling_core`, `packages/cli`, `.github/workflows/ci.yml`.
- **Signed Contract Parity Maintenance (2026-12-10):** Synchronized `POST /api/v1/kernel/studies/{studyRef}/withdraw` (`CORE-FEAT-706`) into `SIGNED_ENDPOINT_CONTRACTS` in `packages/ui/mockGateway.js`, `ARCHITECTURE.md`, and `docs/SDLC/Signature_Token_Cryptographic_Contract.md`.
- **Verification Plan:** Verified by `MswContractParityValidatorServiceTests`, `QualityGateRegistryTests`, `LocalCiPlanTests`, `packages/ui/tests/mockGateway.test.js`, `apps/web/tests/msw_mock_gateway.test.js`, `apps/subject-portal/tests/msw_mock_gateway.test.js`, `KernelObservationHostPostgresTests`, and `LiveStackBrowserE2ETests`.
