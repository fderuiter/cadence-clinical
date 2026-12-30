# ADR-SECURITY-20261230-workspace-identity-readiness-cross-tab-convergence-and-step-up-mfa: Workspace OIDC Readiness State Machine, Cross-Tab Gateway Convergence, and All-Role Step-Up MFA

- **ID:** ADR-SECURITY-20261230-workspace-identity-readiness-cross-tab-convergence-and-step-up-mfa
- **Date:** 2026-12-30
- **Last-Revised:** 2026-12-30
- **Status:** Accepted
- **Category:** security
- **Scope:** Workspace
- **GxP-Impact:** 21 CFR Part 11, Data Integrity
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-2256, ADR-2455, ADR-SECURITY-20261214-kernel-mediated-durable-authority-session-and-revocation-control-plane
- **Enforced-By:** tests/Cadence.UnitTests/Gateway/SignatureTokenEndpointTests.cs, packages/ui/tests/sessionCrossTabAndIdle.spec.js, apps/web/tests/workspace_identity_readiness_and_convergence.spec.ts, apps/web/tests/signature_stepup_mfa.spec.ts
- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

Following `ADR-SECURITY-20261214-kernel-mediated-durable-authority-session-and-revocation-control-plane` (PR `#6580`), the gateway and Kernel expose durable session activity tracking, refresh-token family rotation, back-channel logout (`POST /api/v1/auth/logout`, `POST /api/v1/auth/revoke`, `POST /api/v1/auth/refresh`), and fail-closed `<= 1s` authority freshness checks. However, four workspace-level gaps remained under `PRD-SYS-001`, `PRD-SYS-053`, `WORK-FEAT-711`, `WORK-NFR-702`, and `WORK-AMB-703`:

1. **Blocking Pre-Mount OIDC Bootstrap & Full-Page Reload Recovery (`WORK-FEAT-711`):** `apps/web/src/main.js` awaited `initKeycloakAuth()` before mounting Vue, leaving users on a blank screen when Keycloak was slow or unreachable. `LoginView.vue` collapsed initializing, challenge, and unavailable states and used `window.location.reload()` to retry.
2. **Cross-Tab Expiry, Revocation, and Unavailable Verification Semantics (`WORK-AMB-703`, `WORK-NFR-702`):** Multiple open Workspace tabs lacked a token-free convergence bus for logout, 15-minute privileged inactivity lockout, and server-side revocation/freshness failures, and `apps/web` did not invoke the `#6580` gateway control-plane endpoints or intercept all 11 RFC 9457 gateway session policy problem codes.
3. **Keycloak Realm Session Alignment (`WORK-NFR-702`):** `docker/cadence-realm.json` did not declare explicit `accessTokenLifespan`, `ssoSessionIdleTimeout`, and `ssoSessionMaxLifespan` bounds matching the gateway's 5-minute / 15-minute / 8-hour privileged session ceilings.
4. **All-Role 21 CFR Part 11 Step-Up MFA Assurance (`WORK-NFR-702`):** `SignatureTokenEndpoints.cs` and `ClinicalSignatureModal.vue` / `SignatureCaptureModal.vue` treated TOTP as optional and did not enforce verified step-up `acr`/`amr` and fresh `auth_time` across all permitted Part 11 signing roles in production assurance profiles.

## 2. Decision Drivers & Constraints

- **Fail-Closed Protected Routes & Non-Blocking Mount:** Protected routes MUST remain locked whenever OIDC readiness is not `"ready"`, while the SPA mounts immediately into `"initializing"` so users see accessible WCAG 2.2 AA readiness feedback and can recover via in-app `recheckReadiness()` without `window.location.reload()`.
- **Physical Subject Portal Isolation:** Cross-tab convergence MUST be opt-in and host-namespaced (`cadence-workspace-session` / `cadence-workspace-session:event`) so `apps/subject-portal` remains completely isolated.
- **Zero Secrets or PHI in Cross-Tab / Browser State:** Cross-tab convergence envelopes carry only `{ type, reason, originTabId, timestampUtc }` — never bearer tokens, refresh tokens, passwords, TOTP codes, or PHI.
- **Deterministic Clock & Stateless Gateway:** Step-up `auth_time` freshness MUST use `IClock` (never `DateTime.UtcNow`/`DateTimeOffset.UtcNow`) and preserve the DB-free gateway boundary.
- **All-Role 21 CFR Part 11 MFA Assurance:** In production assurance profiles (`GATEWAY_SIGNATURE_MFA_ENFORCEMENT`, defaulting to `!IsDevelopment()`), every permitted signing role (`CRA`, `CRC`, `Trial Coordinator`, `pharmacist`, `QA`, `Principal Investigator`, etc.) must supply a valid 6-digit TOTP code and present verified step-up MFA (`amr`/`acr`) with fresh `auth_time` (`<= 5 minutes`).

## 3. Decision

1. **Typed OIDC Readiness State Machine & Non-Blocking SPA Mount (`WORK-FEAT-711`):**
   - `apps/web/src/main.js` sets `identityReadiness = "initializing"`, starts cross-tab convergence, and mounts Vue immediately before awaiting `initKeycloakAuth`.
   - `apps/web/src/auth/bootstrap.js` and `apps/web/src/stores/auth.js` expose the typed readiness state machine (`initializing | challenge | unavailable | rechecking | ready`) and register an in-app `recheckReadiness()` callback.
   - `apps/web/src/router/guards.ts` blocks all `requiresAuth` routes while `identityReadiness !== "ready"`.
   - `apps/web/src/views/LoginView.vue` renders distinct WCAG 2.2 AA states (`initializing`/`rechecking`, `unavailable` with in-app `recheckReadiness()`, `challenge`, `ready`) plus a calm `role="status"` cross-tab/idle session-ended banner.

2. **Host-Namespaced Cross-Tab Convergence, 15-Minute Idle Monitor & Gateway Control-Plane Wiring (`WORK-AMB-703`, `WORK-NFR-702`):**
   - `packages/ui/session.js` provides `createCrossTabSessionBus` (`BroadcastChannel` with `localStorage` `storage` event fallback, strictly token-free envelope, host-namespaced to `cadence-workspace-session`) and `createPrivilegedIdleMonitor` (`900_000 ms` / 15-minute privileged idle timeout).
   - `apps/web/src/auth/gatewayAuthClient.js` and `apps/web/src/api/authorization.js` wire `POST /api/v1/auth/logout`, `POST /api/v1/auth/revoke`, and `POST /api/v1/auth/refresh`, and intercept all 11 gateway RFC 9457 session/authority problem codes (`SESSION_INACTIVITY_TIMEOUT`, `SESSION_ABSOLUTE_CEILING_EXCEEDED`, `PRIVILEGED_MFA_REQUIRED`, `PRIVILEGED_AUTH_TIME_REQUIRED`, `PRIVILEGED_SESSION_ID_REQUIRED`, `PRIVILEGED_REAUTH_REQUIRED`, `ACCESS_TOKEN_EXPIRED`, `ACCESS_TOKEN_LIFETIME_EXCEEDED`, `K.Authority.Revoked`, `K.Authority.FreshnessUnavailable`, `K.Authority.SessionControlUnavailable`).
   - Terminal revocations, logout, and idle timeout clear local session state, call `POST /api/v1/auth/logout` (with `/revoke` fallback), and broadcast a token-free convergence event so sibling tabs lock immediately. Transient authority outages (`K.Authority.FreshnessUnavailable`, `K.Authority.SessionControlUnavailable`) transition readiness to `"unavailable"` fail-closed until `recheckReadiness()` succeeds.

3. **Keycloak Realm Ceiling Alignment (`WORK-NFR-702`):**
   - `docker/cadence-realm.json` sets `accessTokenLifespan: 300`, `ssoSessionIdleTimeout: 900`, and `ssoSessionMaxLifespan: 28800`.

4. **All-Role 21 CFR Part 11 Step-Up MFA Assurance (`WORK-NFR-702`):**
   - `KeycloakCredentialVerifier.cs` parses `acr`, `amr`, and `auth_time`/`iat` from the verified IdP token response.
   - `SignatureTokenEndpoints.cs` binds `GatewaySignatureAssuranceOptions` (`GATEWAY_SIGNATURE_MFA_ENFORCEMENT`, default `!IsDevelopment()`) and enforces 6-digit TOTP, verified step-up `amr`/`acr` (`403 SIGNATURE_MFA_REQUIRED`), and `IClock`-checked `auth_time` freshness within 5 minutes (`401 SIGNATURE_STEPUP_STALE`) for all permitted Part 11 signing roles.
   - `ClinicalSignatureModal.vue` and `SignatureCaptureModal.vue` enforce required 6-digit TOTP input and surface clear error guidance when production assurance is active.

## 4. Consequences

- **Positive:** Eliminates blank-screen IdP hangs, resolves `WORK-AMB-703` with deterministic cross-tab convergence and fail-closed unavailable verification semantics, aligns Keycloak and gateway session ceilings, and closes all-role 21 CFR Part 11 step-up MFA gaps.
- **Trade-offs:** Production signing workflows require an enrolled TOTP authenticator for every permitted signing role; local Development environments preserve optional TOTP unless `GATEWAY_SIGNATURE_MFA_ENFORCEMENT=true` is set.
