# ADR-FRONTEND-20261201-retire-msw-with-in-process-fetch-router: Retire MSW with an In-Process Fetch Router

- **ID:** ADR-FRONTEND-20261201-retire-msw-with-in-process-fetch-router
- **Date:** 2026-12-01
- **Last-Revised:** 2026-12-01
- **Status:** Accepted
- **Category:** frontend
- **Scope:** Workspace, Beacon
- **GxP-Impact:** None
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-2537, ADR-2538, ADR-2546
- **Enforced-By:** packages/ui/tests/mockGateway.test.js
- **Authors:** @fderuiter
- **Deciders:** @fderuiter
- **Requirements:** PRD-SYS-001

---

## 1. Context & Problem Statement

Public co-hosted demo builds (`apps/web` under `/cadence-clinical/demo/` and `apps/subject-portal` under `/cadence-clinical/subject-portal/`) and frontend Vitest suites previously relied on `msw` (`Mock Service Worker`) for synthetic API routing:

1. **Demo Bundle & Lockfile Weight (`PRD-SYS-001`):** Demo builds bundled ~466.45 KiB of `msw`, `@mswjs/interceptors`, and `tough-cookie` runtime code across both SPAs, while `pnpm-workspace.yaml` retained `msw` with `allowBuilds` enabled, pulling 29 exclusive packages and three multi-version splits (`string-width`, `type-fest`, `yargs-parser`) into `pnpm-lock.yaml`.
2. **Service Worker Multiplexing Complexity (`ADR-2546`):** Because a browser allows only one active Service Worker per scope, `apps/subject-portal` had to multiplex offline PWA shell caching (`public/sw.js`) and `public/mockServiceWorker.js` via `sw.js?msw=1`, `importScripts("./mockServiceWorker.js")`, `event.stopImmediatePropagation()`, and `msw:` Cache Storage exemptions, while both apps carried 35,751 bytes of checked-in `mockServiceWorker.js` scripts stripped from production builds via `scripts/vite-strip-mock-worker.mjs`.
3. **Redundant Interception Layer (`ADR-2538`):** Neither `apps/web` nor `apps/subject-portal` uses `XMLHttpRequest`, and `packages/ui/mockGateway.js` already implemented gateway path stripping, Subject RBAC, step-up HMAC signature verification, and fail-closed demo boundary evaluation (`501 DEMO_UNMOCKED_ENDPOINT`, `503 DEMO_OFF_ORIGIN_BLOCKED`) with zero `msw` dependencies. Meanwhile, `apps/subject-portal/tests/setup.js` started `setupServer` from `msw/node` globally across 246 Vitest files even though almost all suites stubbed `fetch` directly.

## 2. Decision Drivers & Constraints

- **Zero Production Mock Router Leakage (`PRD-SYS-001`, `ADR-2538`):** Router helpers must remain isolated in `packages/ui/mockGateway.js` (`ui/testing`) and excluded from `packages/ui/index.js` and `packages/demo-fixtures/src/mocks.js` so standard production builds tree-shake 100% of mock routing code and demo handlers.
- **Fail-Closed Demo Isolation (`ADR-2546`):** Demo builds must continue to return `400 INVALID_PATH_PREFIX`, `401 REAUTHENTICATION_REQUIRED`, `403` Subject RBAC errors, `501 DEMO_UNMOCKED_ENDPOINT`, and `503 DEMO_OFF_ORIGIN_BLOCKED` while preserving outgoing `Authorization`, RFC 8187 `X-Change-Reason`, and demo-persona header injection.
- **Standalone Offline PWA Caching:** `apps/subject-portal/public/sw.js` must serve and cache offline shell assets under `/subject-portal/` and `/cadence-clinical/subject-portal/` without query-string worker multiplexing or `msw:` cache exemptions.
- **Fail-Closed Dependency Governance (`ADR-2537`):** Workspace dependency validation (`cadence check dependencies`) must prevent `msw` from re-entering `pnpm-workspace.yaml` or any workspace `package.json`.

## 3. Options Considered

### Option 1: Replace `msw` with a Zero-Dependency In-Process Fetch Router in `ui/testing` (Selected)

- **Overview:** Implement `http`, `HttpResponse`, `passthrough`, `isPassthroughResponse`, `getResponse`, `installMockFetchRouter`, `setupMockServer`, and `createMockGatewayStarter` in `packages/ui/mockGateway.js` (`ui/testing`). Support HTTP method matching, `*` wildcards, URI-decoded `:param` captures, `handler.run({ request })` with non-destructive `request.clone()` body preservation across policy fallthrough handlers returning `undefined`, and inner-transport attachment beneath `installAuthorizedFetch` (`apps/web/src/api/authorization.js`). Migrate all 16 mock handler modules and Vitest specs from `msw` / `msw/node` to `ui/testing`, drop global server startup from `apps/subject-portal/tests/setup.js`, simplify `apps/subject-portal/public/sw.js` to a standalone PWA cache worker, delete both `public/mockServiceWorker.js` scripts and `scripts/vite-strip-mock-worker.mjs`, update `PublicBundleValidatorService` standalone demo detection to inspect emitted `DEMO_UNMOCKED_ENDPOINT` chunks, and forbid `msw` in `DependencyValidatorService`.
- **Pros:**
  - Eliminates ~466.45 KiB of vendor JS across demo bundles, removes 35,751 bytes of checked-in worker scripts, and prunes 29 exclusive lockfile packages plus three multi-version splits.
  - Restores standalone PWA Service Worker registration (`sw.js`) in `apps/subject-portal` across both demo and production builds without scope collisions or `?msw=1` multiplexing.
  - Preserves existing `http.*` / `HttpResponse` handler authoring ergonomics, `handler.run({ request })` unit tests, header injection order, fail-closed `501`/`503` isolation, and zero-byte production tree-shaking.
- **Cons:**
  - In-process routing intercepts `fetch` only and does not intercept `XMLHttpRequest` or browser navigation requests (neither of which is used for Cadence gateway calls).

### Option 2: Retain `msw` for Vitest Node Suites Only and Keep Custom Fetch Wrappers in Browser Demos

- **Overview:** Remove `msw/browser` and `mockServiceWorker.js` from Vite builds while retaining `msw` in `devDependencies` for `msw/node` Vitest specs.
- **Pros:**
  - Saves browser demo bundle bytes without touching seven `msw/node` test files.
- **Cons:**
  - Retains `msw`, `@mswjs/interceptors`, `allowBuilds`, and all 29 transitive packages in `pnpm-lock.yaml`, and forces mock handler modules to either stay coupled to `msw` or maintain dual abstractions.

## 4. Decision Outcome

- **Chosen Option:** Option 1
- **Justification:** Providing a small, zero-dependency `fetch` router in `ui/testing` satisfies every route pattern (`*`, `:param`, policy `undefined` fallthrough, `passthrough()`, binary/JSON/XML responses) used across all 278 mock routes while retiring `msw` completely from demo bundles, PWA Service Workers, and workspace lockfiles.

## 5. Consequences & Trade-offs

- **Positive Impact:** Demo cold-boot and lazy mock chunks shrink substantially; `pnpm install` runs with zero `msw` build scripts and three fewer multi-version package families; `apps/subject-portal/public/sw.js` operates as a clean single-purpose offline shell worker; and Vitest suites start without global `msw/node` server overhead unless explicitly opted in via `setupMockServer`.
- **Negative Impact / Technical Debt:** Future frontend code must continue issuing API calls exclusively via `fetch` (`client.ts` / `dispatchApi`) rather than `XMLHttpRequest`.
- **Mitigation Strategy:** `custom-vue/no-raw-gateway-fetch`, `packages/ui/tests/mockGateway.test.js`, `cold_boot_bundle.spec.ts`, `cadence check dependencies`, and `cadence check public-bundle` enforce `fetch` transport usage, zero-byte production tree-shaking, standalone demo contamination checks, and permanent `msw` retirement.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `packages/ui`, `apps/web`, `apps/subject-portal`, `scripts/`, `packages/tooling_core`, `packages/cli`, `tests/Cadence.UnitTests`, `pnpm-workspace.yaml`, `pnpm-lock.yaml`, `baselines/dependencies/`, `docs/adr/frontend/`.
- **Verification Plan:** Verified via `pnpm --filter ui test`, `pnpm --filter subject-portal test`, `pnpm --filter web test`, Playwright subpath specs (`staged-demo-subpath.spec.ts`, `staged-subpath.spec.js`), `dotnet test` (`ContainerImagePinTests`, `PublicBundleValidatorServiceTests`, `QualityGateRegistryTests`), and `pnpm cadence check` (`dependencies`, `duplication`, `public-bundle`, `adrs`).
