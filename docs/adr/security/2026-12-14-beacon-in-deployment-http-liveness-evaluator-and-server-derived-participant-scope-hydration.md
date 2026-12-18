# ADR-SECURITY-20261214-beacon-in-deployment-http-liveness-evaluator-and-server-derived-participant-scope-hydration: Beacon In-Deployment HTTP Liveness Evaluator and Server-Derived Participant Scope Hydration

- **ID:** ADR-SECURITY-20261214-beacon-in-deployment-http-liveness-evaluator-and-server-derived-participant-scope-hydration
- **Status:** Accepted
- **Date:** 2026-12-14
- **Last-Revised:** 2026-12-14
- **Category:** security
- **Scope:** Beacon
- **GxP-Impact:** 21 CFR Part 11, ICH E6(R3), Data Integrity
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-SECURITY-20261128-bind-scope-claims-and-image-verification-in-biometric-liveness-tokens
- **Enforced-By:** products/beacon/tests/Cadence.Products.Beacon.UnitTests/HttpBeaconBiometricLivenessEvaluatorTests.cs, products/beacon/tests/Cadence.Products.Beacon.IntegrationTests/BeaconLivenessAndContextIntegrationTests.cs, packages/ui/tests/shared-portal-primitives.test.js, apps/subject-portal/tests/portal_econsent.test.js
- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

Cadence Beacon's participant eConsent flow requires verifiable biometric liveness attestation before capturing an electronic signature (`PRD-BEAC-001`, `PRD-SYS-001`). Previously, the default runtime evaluator was an unavailable stub, no staff-authorized fallback existed for participants unable to complete camera-based liveness, and `packages/ui/callerScope.js` / `apps/subject-portal` relied on a client-side `DEFAULT_FALLBACK_UUID` placeholder when participant JWT claims omitted canonical tenant, study, or site identifiers. Relying on hardcoded fallback UUIDs violates fail-closed participant scope isolation (`K-SCOPE-1`) and risks cross-scope consent capture failures.

## 2. Decision Drivers & Constraints

- **Driver 1 (In-Deployment Isolation & SSRF Safety):** Biometric liveness evaluation must stay within the deployment perimeter (loopback, RFC1918, link-local, unique-local IPv6, or internal `.svc`/`.local`/`.internal` hostnames), reject redirects and embedded credentials, avoid logging raw biometric frames, and fail closed when unconfigured or unreachable.
- **Driver 2 (21 CFR Part 11 & Accessibility):** Authorized site coordinators need an audited, capability-gated fallback to issue a single-use 15-minute scope-bound liveness attestation token (`mode=coordinator_fallback`) when camera liveness cannot be completed (`PRD-BEAC-001`).
- **Driver 3 (Server-Derived Canonical Scope):** `Cadence.Beacon.Portal` must remain database-free while hydrating canonical `TenantId`, `StudyId`, `SiteId`, and `ParticipantId` from the authoritative Beacon backend via `GET /api/v1/participant/context`, eliminating `DEFAULT_FALLBACK_UUID` from `packages/ui` and `apps/subject-portal`.

## 3. Options Considered

### Option 1: In-Deployment HTTP Liveness Evaluator, Staff Coordinator Fallback, and Server-Derived Scope Hydration (Selected)

- **Overview:** Provide `HttpBeaconBiometricLivenessEvaluator` with strict in-deployment SSRF guardrails and fail-closed defaults, add a staff-only `POST /api/v1/beacon/studies/{studyKey}/participants/{participantKey}/consent/liveness-fallback` endpoint that records a Merkle-chained GxP audit entry, expose `GET /api/v1/participant/context` (backed by `/internal/v1/beacon/participants/context`), and remove `DEFAULT_FALLBACK_UUID` from `packages/ui/callerScope.js` and `apps/subject-portal`.
- **Pros:**
  - Keeps biometric frame evaluation strictly inside the deployment network with zero raw frame retention.
  - Preserves `Cadence.Beacon.Portal`'s DB-free edge boundary while enforcing server-derived canonical GUID scope.
  - Provides an auditable, role-gated coordinator fallback without weakening participant perimeter checks.
- **Cons:**
  - Requires operators to configure `Beacon:BiometricLiveness:Endpoint` (or `Intelligence:BiometricLiveness:Endpoint`) in production environments and requires live portal sessions to hydrate scope before mutations.

### Option 2: External SaaS Liveness Provider and Client-Side Fallback UUIDs

- **Overview:** Call a third-party cloud liveness API directly from Beacon and retain `DEFAULT_FALLBACK_UUID` in `packages/ui/callerScope.js`.
- **Pros:**
  - Minimal initial configuration for external liveness evaluation.
- **Cons:**
  - Violates in-deployment biometric data residency, expands egress attack surface, and permits synthetic fallback UUIDs to leak into live clinical payloads.

## 4. Decision Outcome

- **Chosen Option:** Option 1
- **Justification:** Option 1 enforces fail-closed security and data-residency guarantees for biometric liveness, ensures every coordinator override is capability-gated and Merkle-audited, and removes synthetic placeholder UUIDs from shared UI primitives (`packages/ui/callerScope.js`) and `apps/subject-portal`.

## 5. Consequences & Trade-offs

- **Positive Impact:** Live participant consent and ePRO flows always use server-verified canonical GUIDs (`TenantId`, `StudyId`, `SiteId`, `ParticipantId`), biometric liveness requests cannot egress to public hosts or follow redirects, and coordinator fallbacks produce tamper-evident audit records.
- **Negative Impact / Technical Debt:** Live participant sessions that cannot reach `GET /api/v1/participant/context` or lack canonical GUID assignments fail closed and cannot submit consent until scope is hydrated.
- **Mitigation Strategy:** Log a non-fatal startup warning when `Beacon:BiometricLiveness:Endpoint` is unset, surface clear participant guidance on scope hydration failures, and enforce all invariants via automated unit, integration, and frontend tests.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `platform/core/Cadence.Core.GxP`, `products/beacon/Cadence.Products.Beacon`, `products/beacon/Cadence.Products.Beacon.Contracts`, `products/beacon/Cadence.Beacon.Edge.Contracts`, `products/beacon/portal`, `packages/ui`, `apps/subject-portal`.
- **Verification Plan:** Validated by `HttpBeaconBiometricLivenessEvaluatorTests`, `BeaconLivenessAndContextIntegrationTests`, `BeaconPortalPerimeterTests`, `packages/ui/tests/shared-portal-primitives.test.js`, `apps/subject-portal/tests/portal_econsent.test.js`, and CI quality gates (`adrs`, `security`, `eslint`, `prettier`, `frontend:policy`).
