# ADR-SECURITY-20270101-workspace-http-security-boundary-sri-and-contribution-admission: Workspace HTTP Security Boundary, Build-Time SRI, and Sealed Contribution Admission (WORK-ADR-703)

- **ID:** ADR-SECURITY-20270101-workspace-http-security-boundary-sri-and-contribution-admission
- **Date:** 2027-01-01
- **Last-Revised:** 2027-01-01
- **Status:** Accepted
- **Category:** security
- **Scope:** Workspace
- **GxP-Impact:** 21 CFR Part 11, Data Integrity
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** ADR-2498
- **Related-ADRs:** ADR-2498, ADR-2455, ADR-2548, ADR-SECURITY-20261214-kernel-mediated-durable-authority-session-and-revocation-control-plane
- **Enforced-By:** tests/Cadence.UnitTests/Packages/WorkspaceHttpSecurityHeadersTests.cs, apps/web/tests/vite_csp_profiles.test.js, apps/web/tests/destination_registry_work_feat_701.spec.ts, apps/web/tests/router_rbac.test.js, apps/web/tests/assure_quality_cockpit_live.spec.ts
- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

Under `PRD-SYS-001`, `WORK-NFR-701`, `WORK-NFR-715`, and `WORK-AMB-706` (`WORK-ADR-703`), Cadence Workspace previously relied on a client-side `<meta http-equiv="Content-Security-Policy">` tag (which cannot enforce `frame-ancestors 'none'`) and permitted `style-src 'self' 'unsafe-inline'` in production builds. In addition, the Workspace had four security boundary gaps:

1. **Missing HTTP Response Security Headers (`WORK-NFR-715`):** Neither `apps/gateway` nor `Cadence.Platform.Host` emitted HTTP `Content-Security-Policy` (with `frame-ancestors 'none'`), `X-Frame-Options: DENY`, `X-Content-Type-Options: nosniff`, `Referrer-Policy: strict-origin-when-cross-origin`, or `Permissions-Policy`.
2. **Unverified Static Assets & Runtime Contribution Admission (`WORK-NFR-715`, `WORK-AMB-706`):** Production `apps/web/dist/index.html` did not emit `sha384` Subresource Integrity (`integrity` + `crossorigin="anonymous"`) digests on scripts (including `theme-bootstrap.js`) and stylesheets, and `workspaceDestinationRegistry.register(...)` accepted arbitrary runtime declarations without verifying origin or build-time admission digests.
3. **Coarse-Grained UI Action Gating & Unguarded Staff Routes (`WORK-NFR-701`):** `useAssureQualityScope.ts` used a single role heuristic (`canMutateStudy`) instead of granular backend capability checks, and 8 staff routes plus 3 product switcher definitions lacked non-empty `requiredRoles`.
4. **Disconnected Live Revocation (`WORK-NFR-701`):** `workspaceDestinationRegistry.revokeGrant` and `openDestination` were not wired to HTTP `403` transport responses, focus/OIDC-refresh revalidation, or `router.beforeEach` async transitions.

## 2. Decision Drivers & Constraints

- **Single Shared HTTP Security Boundary:** All Cadence ASP.NET Core web hosts (`apps/gateway`, `Cadence.Platform.Host`, and standalone services) already call `UseCadenceWebDefaults()`. Emitting HTTP security headers in `Cadence.Telemetry` enforces uniform headers across every host without modifying individual `Program.cs` files.
- **Zero `'unsafe-inline'` in Production:** Production HTTP CSP and `<meta>` CSP MUST emit `script-src 'self'` and `style-src 'self'`, restricting `style-src 'self' 'unsafe-inline'` strictly to Development HMR (`IsDevelopment()` / `!isProduction`).
- **Cryptographic Asset & Contribution Integrity:** Every emitted `<script src>` (including `theme-bootstrap.js`) and `<link rel="stylesheet|modulepreload">` in `apps/web/dist/index.html` MUST carry a build-time `sha384` SRI digest with `crossorigin="anonymous"`. Dynamically imported route chunks and lazy CSS loaded later through Vite's runtime preload helper are not stamped with SRI attributes in this phase and rely on same-origin `script-src 'self'` and `style-src 'self'` CSP enforcement. Production destination admission MUST be sealed to canonical `"self"` declarations whose integrity digest matches the build-time manifest.
- **Fail-Closed Authorization & Live Revocation:** Granular Assure capabilities MUST be evaluated via TanStack Query against `POST /api/v1/core/authority/evaluate` (never cached in Pinia), defaulting to `false` while pending, errored, or missing scope. Explicit HTTP `403` scope/authority revocation signals (e.g., `K.Authority.Revoked`, `K.Scope.Revoked`, `K.Session.Revoked`) and failed active-scope capability re-checks MUST propagate into `workspaceDestinationRegistry.revokeGrant`, immediately redirecting active views with an `aria-live="polite"` announcement; ordinary permission refusals (such as `FOLIO.SCOPE_DENIED`) MUST NOT revoke the user's workspace scope, and passing scope re-checks or OIDC token refreshes MUST clear prior scope revocations.

## 3. Options Considered

### Option 1: Shared `UseCadenceWebDefaults` HTTP Security Headers + Build-Time `sha384` SRI + Sealed Admission Manifest (Selected)

- **Overview:** Implement `CadenceSecurityHeaders` inside `Cadence.Telemetry` wired into `UseCadenceWebDefaults` (configured via `CADENCE_CSP_OIDC_ORIGIN`), remove `'unsafe-inline'` from production `style-src` in `scripts/vite-hoist-csp.mjs`, inject `sha384` SRI in `apps/web/vite.config.js` `writeBundle`, seal `workspaceDestinationRegistry` against `SEALED_ADMISSION_MANIFEST`, and wire granular TanStack Query capabilities plus live `403`/focus revocation sync across `apps/web`.
- **Pros:**
  - Enforces `frame-ancestors 'none'` and all five HTTP security headers uniformly across Gateway and `Platform.Host` from a single location.
  - Provides deterministic, zero-runtime-overhead `sha384` integrity verification for all static scripts and stylesheets, including synchronous `theme-bootstrap.js`.
  - Closes `WORK-NFR-701` (6/6), `WORK-NFR-715` (4/4), and `WORK-AMB-706` (`WORK-ADR-703`) without widening Pinia state or breaking Subject Portal isolation.
- **Cons:**
  - Dynamic third-party runtime destination plugins are rejected in production until a future signed remote-bundle admission protocol is ratified.

### Option 2: Per-Host Reverse Proxy Headers & Dynamic Runtime Plugin Loading

- **Overview:** Defer HTTP security headers to external ingress configuration and permit runtime destination registration with advisory checks.
- **Pros:**
  - Allows ad-hoc runtime plugin injection.
- **Cons:**
  - Violates defense-in-depth at the application deployment boundary and leaves `WORK-NFR-715` and `WORK-AMB-706` unqualified in self-hosted and container deployments.

## 4. Decision Outcome

- **Chosen Option:** Option 1
- **Justification:** Option 1 provides verifiable, in-application enforcement of HTTP security headers, strict production CSP, build-time `sha384` SRI, sealed `"self"` contribution admission, granular fail-closed UI capabilities, and live `403` revocation sync, resolving `WORK-ADR-703` (`WORK-AMB-706`) and advancing `WORK-NFR-701` and `WORK-NFR-715` to verified completeness.

## 5. Consequences & Trade-offs

- **Positive:** Clickjacking (`frame-ancestors 'none'`, `X-Frame-Options: DENY`), MIME sniffing (`nosniff`), inline style/script injection, tampered static bundles, unauthorized runtime destination registration, and stale privileged buttons are blocked fail-closed.
- **Trade-offs / Operational:** Deployments using an external OIDC provider origin configure `CADENCE_CSP_OIDC_ORIGIN` (validated at startup; malformed values fail fast) alongside `VITE_KEYCLOAK_URL`. Dynamic third-party runtime destination plugins are rejected in production until a signed remote-bundle admission protocol is ratified.
- **GxP / 21 CFR Part 11:** Preserves `IClock` determinism, stateless gateway boundaries, and fail-closed electronic signature and mutation gating.

## 6. Implementation & Verification

- **Backend:** `packages/telemetry/src/CadenceSecurityHeaders.cs`, `CadenceHttpHardening.cs`, `CadenceTelemetryExtensions.cs`, `platform/host/Cadence.Platform.Host/CoreEndpoints.cs`, `docs/env/hosting.json`.
- **Frontend & Build:** `scripts/vite-hoist-csp.mjs`, `apps/web/vite.config.js`, `apps/web/index.html`, `apps/web/src/router/*`, `apps/web/src/api/revocationBridge.ts`, `apps/web/src/composables/useAppShellRevocationSync.ts`, `apps/web/src/components/quality/*`.
- **Automated Verification:** `tests/Cadence.UnitTests/Packages/WorkspaceHttpSecurityHeadersTests.cs`, `apps/web/tests/vite_csp_profiles.test.js`, `apps/web/tests/destination_registry_work_feat_701.spec.ts`, `apps/web/tests/router_rbac.test.js`, `apps/web/tests/assure_quality_cockpit_live.spec.ts`, `pnpm frontend:policy`, `pnpm frontend:bundle`, and `pnpm cadence check adrs`.
