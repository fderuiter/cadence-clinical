# ADR-FRONTEND-20261201-retire-msw-for-in-process-fetch-router: Retire MSW for In-Process Fetch Router

- **Status:** Accepted
- **Date:** 2026-12-01
- **Authors:** @fderuiter
- **Deciders:** @fderuiter
- **Requirements:** PRD-SYS-001, PRD-SEC-001

---

## 1. Context & Problem Statement

Static demo builds and frontend Vitest suites across `apps/web` and `apps/subject-portal` previously relied on Mock Service Worker (`msw`), introducing four structural costs:

1. **Public Demo Bundle & Lockfile Weight (`PRD-SYS-001`):** Demo builds emitted 466.45 KiB of `msw`, `@mswjs/interceptors`, and `tough-cookie` vendor code across `apps/web` and `apps/subject-portal`, while `pnpm-workspace.yaml` retained `msw` with `allowBuilds` enabled alongside 29 exclusive transitive lockfile packages and three multi-version family splits (`string-width`, `type-fest`, `yargs-parser`).
2. **Service Worker Eviction & Multiplexing Workarounds (`ADR-2546`, `PRD-SEC-001`):** Because browsers permit only one active Service Worker per subpath scope, `apps/subject-portal/public/sw.js` had to multiplex `?msw=1` via `importScripts("./mockServiceWorker.js")`, preserve `msw:*` Cache Storage buckets, and ship two checked-in `public/mockServiceWorker.js` scripts (35,751 bytes) alongside `scripts/vite-strip-mock-worker.mjs` to strip them from production bundles.
3. **Redundant In-Process Fallback & Global Test Overhead:** All 278 mock routes across `apps/web` and `apps/subject-portal` already executed against standard `fetch` `Request`/`Response` primitives and `packages/ui/mockGateway.js` (`ui/testing`), with zero `XMLHttpRequest` callers in application source code. Meanwhile, `apps/subject-portal/tests/setup.js` started `msw/node` globally even though almost every Vitest suite mocked `fetch` directly.

## 2. Decision Drivers & Constraints

- **Zero Runtime & Non-Demo Leakage (`ADR-2537`, `ADR-2538`):** Router primitives must live exclusively under `packages/ui/mockGateway.js` (`ui/testing`), remaining completely absent from `packages/ui/index.js` and `packages/demo-fixtures/src/mocks.js` so standard production builds (`pnpm build`) emit zero mock router or demo handler bytes.
- **Fail-Closed Demo Isolation & Audit Header Fidelity (`PRD-SYS-001`, `PRD-SEC-001`):** In-process routing must preserve `501 DEMO_UNMOCKED_ENDPOINT`, `503 DEMO_OFF_ORIGIN_BLOCKED`, `400 INVALID_PATH_PREFIX`, `401 REAUTHENTICATION_REQUIRED`, `403` Subject RBAC, `X-Gateway-Signature` HMAC verification, Bearer + demo persona header injection, and single-once RFC 8187 `X-Change-Reason` encoding (`installAuthorizedFetch` / `dispatchApi`).
- **Standalone Offline PWA Shell Caching:** `apps/subject-portal/public/sw.js` must cache subpath shell assets directly under `/subject-portal/` and `/cadence-clinical/subject-portal/` without Service Worker multiplexing or `mockServiceWorker.js`.

## 3. Options Considered

### Option 1: Zero-Dependency In-Process `fetch` Router in `ui/testing` and Full `msw` Retirement (Selected)

- **Overview:** Extend `packages/ui/mockGateway.js` (`ui/testing`) with zero-dependency `http`, `HttpResponse`, `passthrough`, `isPassthroughResponse`, `matchMockRoutePattern`, `getResponse`, `installMockFetchRouter`, and `setupMockServer` helpers supporting HTTP method matching, `*` wildcards, decoded `:param` segments, direct `handler.run({ request })` invocation, and `undefined` policy fallthrough. Migrate all 16 handler modules and opt-in Vitest suites to `"ui/testing"`, layer `installMockFetchRouter` cleanly beneath `installAuthorizedFetch` in `apps/web/src/mocks/browser.js` and `dispatchApi` in `apps/subject-portal/src/mocks/browser.js`, remove `?msw=1` multiplexing from `apps/subject-portal/public/sw.js`, delete both `public/mockServiceWorker.js` scripts and `scripts/vite-strip-mock-worker.mjs`, remove `msw` from workspace manifests and `pnpm-lock.yaml`, and enforce `msw` retirement in `DependencyValidatorService` and `PublicBundleValidatorService`.
- **Pros:**
  - Eliminates 466.45 KiB of bundled `msw` vendor code, 35,751 bytes of checked-in worker scripts, 29 exclusive lockfile packages, and three multi-version lockfile splits.
  - Restores single-purpose offline PWA shell caching in `apps/subject-portal/public/sw.js` with zero Service Worker scope contention.
  - Preserves deterministic `Request`/`Response` semantics across browser demos and Vitest `setupMockServer` suites with zero external dependencies.
- **Cons:**
  - In-process `fetch` wrapping intercepts `fetch()` only (not `XMLHttpRequest` or raw `<img>` tags), requiring API traffic to flow through `fetch`-based clients.

### Option 2: Retain `msw` in `devDependencies` for Vitest Only and Ship Custom In-Process Demo Adapter

- **Overview:** Remove `msw/browser` and `mockServiceWorker.js` from demo builds while keeping `msw/node` for Vitest specs.
- **Pros:**
  - Smaller test diff across existing `msw/node` specs.
- **Cons:**
  - Retains `msw`, `@mswjs/interceptors`, `allowBuilds`, and all 29 transitive packages in `pnpm-lock.yaml` while maintaining two divergent route-matching runtimes between Vitest and browser demo builds.

## 4. Decision Outcome

- **Chosen Option:** Option 1
- **Justification:** Every clinical client in `apps/web` and `apps/subject-portal` dispatches HTTP calls exclusively via `fetch`, and all 278 mock routes use standard `Request`/`Response` APIs. Consolidating browser demo routing and Vitest `setupMockServer` interception on a single zero-dependency `fetch` router in `ui/testing` satisfies `PRD-SYS-001` and `PRD-SEC-001` while eliminating `msw` from both public bundles and the dependency graph. This supersedes the `msw` Service Worker registration and `?msw=1` multiplexing mechanics in [ADR-2538](../2026-11-22-share-demo-runtime-and-msw-worker-factories.md) and [ADR-2546](../2026-11-19-isolate-static-demo-builds-with-stateful-msw-handlers.md) while keeping their `ui/testing` isolation boundary and fail-closed demo handler contracts intact.

## 5. Consequences & Trade-offs

- **Positive Impact:** Demo bundles drop all `msw` chunks; `apps/subject-portal/public/sw.js` registers directly in both production and demo builds for offline shell reloads; `apps/subject-portal/tests/setup.js` avoids global server startup overhead; `PublicBundleValidatorService` detects standalone demo bundles via `DEMO_UNMOCKED_ENDPOINT` and blocks `mockServiceWorker.js`/`msw` contamination; and `DependencyValidatorService` rejects reintroduced `msw` or `@mswjs/interceptors` dependencies.
- **Negative Impact / Technical Debt:** Legacy `VITE_ENABLE_MSW` environment flag naming is retained for local opt-in script compatibility alongside `VITE_DEMO_MODE`.
- **Mitigation Strategy:** `custom-vue/no-raw-gateway-fetch`, `PublicBundleValidatorServiceTests`, `ContainerImagePinTests`, Vitest isolation suites, and Playwright staged subpath E2E specs verify fail-closed routing, tree-shaking, and offline PWA shell caching continuously.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `packages/ui`, `apps/web`, `apps/subject-portal`, `scripts/stage-portal-demos.js`, `packages/tooling_core`, `packages/cli`, `eslint.config.mjs`, `pnpm-workspace.yaml`, `pnpm-lock.yaml`, `baselines/dependencies/pnpm-multi-version-families.baseline.txt`, `tests/Cadence.UnitTests`.
- **Verification Plan:** Verified via `pnpm --filter ui build && pnpm --filter ui test`, `pnpm --filter subject-portal test`, `pnpm --filter web test`, staged Playwright subpath suites (`staged-demo-subpath.spec.ts`, `staged-subpath.spec.js`), `dotnet test tests/Cadence.UnitTests/Cadence.UnitTests.csproj`, `pnpm cadence check dependencies`, `pnpm cadence check duplication`, and `pnpm cadence check public-bundle`.
