# ADR-FRONTEND-20261201-isolate-public-boot-shell-and-typed-ui-subpaths: Isolate public boot shell and typed UI subpaths

- **Status:** Accepted
- **Date:** 2026-12-01
- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

Unauthenticated visits to `/cadence-clinical/login` and public entry routes previously mounted the full authenticated `AppShellHeader`, workspace command palette wiring, onboarding checklist summary store, notification store, entitlements OpenAPI client (`openapi-fetch`), focus-trap helpers, and floating-geometry primitives during cold boot. In addition, cold-boot modules in `apps/web` and `apps/subject-portal` imported lightweight session, caller-scope, focus-trap stack, entity-peek, and floating helpers through the root `"ui"` barrel, coupling unauthenticated entry chunks to the 29-component shared UI graph and requiring fragile path-regex `manualChunks` workarounds in `apps/web/vite.config.js` (PRD-SYS-001).

## 2. Decision Drivers & Constraints

- **Sub-190 kB Unauthenticated Cold-Boot Payload:** Production `apps/web` initial scripts (including `theme-bootstrap.js`) must stay below `190_000` B raw and strictly within decimal `250_000` B raw and `90_000` B gzip ceilings.
- **Zero Unauthenticated Workspace/API Contamination:** Unauthenticated boot chunks and `/cadence-clinical/login` must load zero bytes of authenticated workspace chrome, `useFocusTrap.js`, `floatingGeometry.js`, `openapi-fetch`, `palette.ts` / `paletteScope.ts`, `onboardingSummary.js`, `api/kernel/entitlements.ts`, or `stores/notifications.js`.
- **Seamless Post-Login Shell Upgrade:** Signing in must upgrade the shell in-place to authenticated workspace chrome without remounting `<router-view />`, without resetting `--shell-header-height` sticky offsets, without breaking LIFO `Escape` focus restoration across governance drawers and menus, and while invoking `authStore.loadEntitlements()`.
- **Explicit Typed `packages/ui` Subpaths:** Lightweight runtime utilities shared across `apps/web` and `apps/subject-portal` must resolve through explicit typed subpath exports rather than root `"ui"` barrel side paths or bundler regex workarounds.

## 3. Options Considered

### Option 1: Public Boot Shell Split + Lazy Post-Auth Chrome/Store Loading + Typed `packages/ui` Subpaths (Selected)

- **Overview:** Render a minimal inline public `<header>` inside `AppShell.vue` when `authStore.isAuthenticated` is `false` while keeping `<main id="main-content"><slot /></main>` mounted in a stable outer `.app-shell` container. Dynamically load `AuthenticatedWorkspaceTopChrome.vue`, `AuthenticatedWorkspaceOverlays.vue`, `useEntityPeekDrawer`, `api/kernel/entitlements`, and `stores/notifications` only after authentication or persona switching. Expose explicit typed subpaths (`ui/theme`, `ui/session`, `ui/caller-scope`, `ui/focus-trap-stack`, `ui/entity-peek`, and `ui/floating`) across `packages/ui/package.json`, `.d.ts` declarations, `apps/web/tsconfig.json`, and `createUiWorkspaceAliases()`.
- **Pros:**
  - Cuts `apps/web` cold-boot JS closure (including `theme-bootstrap.js`) to ~`188 kB` raw / ~`68.3 kB` gzip with zero workspace, `openapi-fetch`, focus-trap, or palette modules on `/login`.
  - Upgrades from public header to authenticated workspace chrome in-place without remounting `<router-view />` or resetting `--shell-header-height`.
  - Eliminates `packages/ui/(session|callerScope).js` manual-chunk regex workarounds while preserving all 29 root `ui` components for authenticated views.
- **Cons:**
  - Introduces a split between passive boot-safe state (`onboardingPassiveState.js`, `ui/focus-trap-stack`, `ui/session`) and lazy authenticated workspace modules (`authenticatedWorkspaceChrome.js`).

### Option 2: Retain Unified `AppShellHeader` and Rely on Manual Rollup Chunk Splitting

- **Overview:** Keep `AppShellHeader`, `useEntityPeekDrawer`, and root `"ui"` imports in `AppShell.vue` and `App.vue`, attempting to split chunks solely via Rollup `manualChunks` rules.
- **Cons:**
  - Static imports in `AppShell.vue`, `auth.js`, and `"ui"` still force the browser to modulepreload and execute every statically referenced chunk on `/login`, leaving `useFocusTrap`, `floatingGeometry`, `openapi-fetch`, and workspace header logic on the critical path.

## 4. Decision Outcome

- **Chosen Option:** Option 1
- **Justification:** Splitting the unauthenticated public boot header from lazy authenticated workspace chrome and pairing it with explicit typed `packages/ui` subpaths eliminates unnecessary cold-boot JavaScript at the module-graph level while preserving WCAG 2.2 AA landmarks, sticky header geometry, LIFO focus management, and synchronous `#app` mounting.

## 5. Consequences & Trade-offs

- **Positive Impact:** Unauthenticated `/cadence-clinical/login` cold boot drops under `190 kB` raw JS (`~68.3 kB` gzip), authenticated routes retain full clinical shell capabilities without `<router-view />` remounts, and both Vitest (`cold_boot_bundle.spec.ts`, `ui_consumer_reachability.test.js`) and `cadence check public-bundle` (`PublicBundleValidatorService`) enforce decimal `250_000` B raw / `90_000` B gzip budgets and chunk isolation.
- **Negative Impact / Technical Debt:** Cold-boot modules (`main.js`, `App.vue`, `AppShell.vue`, `auth.js`, `LoginView.vue`) must import shared primitives from `ui/*` subpaths rather than the root `"ui"` barrel.
- **Mitigation Strategy:** `packages/ui/tests/ui_consumer_reachability.test.js`, `apps/web/tests/cold_boot_bundle.spec.ts`, `apps/web/tests/components/AppShell.spec.js`, and `PublicBundleValidatorServiceTests` fail closed if root barrel imports or forbidden workspace chunks re-enter the cold-boot graph.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `packages/ui` (`package.json`, `index.js`, `index.d.ts`, `session.js`, `theme.d.ts`, `session.d.ts`, `caller-scope.d.ts`, `focus-trap-stack.d.ts`, `entity-peek.d.ts`, `floating.d.ts`, `src/utils/focusTrapStack.js`, `src/utils/draftSourceRegistry.js`), `scripts/vite-strip-demo-fixtures.mjs`, `apps/web` (`App.vue`, `AppShell.vue`, `src/components/shell/*`, `src/stores/auth.js`, `src/views/LoginView.vue`, `vite.config.js`, `tsconfig.json`), `apps/subject-portal` (`src/bootstrap/initialize.js`, `src/api/client.js`, `src/features/auth.js`), and `packages/tooling_core` (`PublicBundleValidatorService`).
- **Verification Plan:** Verified via `packages/ui/tests/ui_consumer_reachability.test.js`, `packages/ui/tests/design_system_harmony.test.js`, `apps/web/tests/cold_boot_bundle.spec.ts`, `apps/web/tests/components/AppShell.spec.js`, `apps/web/tests/views/GovernanceBannerLifoFocus.spec.ts`, `apps/web/tests/router_rbac.test.js`, `apps/web/tests/api/chunkSplitAndBoot.spec.ts`, `PublicBundleValidatorServiceTests`, `cadence check adrs`, and headless Chromium verification of `/cadence-clinical/login` and post-login shell upgrade.
