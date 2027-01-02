# ADR-SECURITY-20270102-beacon-coordinator-liveness-fallback-staging-and-paired-context: Beacon Coordinator Liveness Fallback Staging, Paired Participant Context, and HTTP Liveness Hardening

- **ID:** ADR-SECURITY-20270102-beacon-coordinator-liveness-fallback-staging-and-paired-context
- **Status:** Accepted
- **Date:** 2027-01-02
- **Last-Revised:** 2027-01-02
- **Category:** security
- **Scope:** Beacon
- **GxP-Impact:** 21 CFR Part 11, ICH E6(R3), Blinding/RLS, Data Integrity
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-SECURITY-20261214-beacon-in-deployment-http-liveness-evaluator-and-server-derived-participant-scope-hydration, ADR-SECURITY-20261128-bind-scope-claims-and-image-verification-in-biometric-liveness-tokens
- **Enforced-By:** products/beacon/tests/Cadence.Products.Beacon.UnitTests/BeaconLivenessFallbackHardeningTests.cs, products/beacon/tests/Cadence.Products.Beacon.IntegrationTests/BeaconLivenessAndContextIntegrationTests.cs, apps/subject-portal/tests/coordinator_liveness_fallback.test.js, apps/web/tests/components/canvas/ParticipantLivenessFallback.spec.ts
- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

`ADR-SECURITY-20261214-beacon-in-deployment-http-liveness-evaluator-and-server-derived-participant-scope-hydration` introduced an in-deployment HTTP biometric liveness evaluator, a staff-initiated coordinator fallback endpoint, and server-derived participant context hydration. However, four security and GxP integrity gaps remained in the end-to-end Beacon eConsent workflow (`PRD-BEAC-001`, `PRD-SYS-001`):

1. The staff coordinator fallback endpoint did not enforce a 21 CFR Part 11 step-up electronic signature (`X-Sig-Token`), did not persist single-use encrypted fallback attestations server-side for participant claiming, and did not emit `liveness_jti` on the fallback audit trail for 1:1 correlation with `CAPTURE_CONSENT`.
2. Participants had no DB-free BFF claim endpoint or Subject Portal Step 3 control to retrieve a coordinator-issued fallback verification without exposing raw tokens to staff UI or client storage.
3. `BeaconEligibilityGate.ResolveParticipantContextScopesAsync` fell back to scanning tenant-wide `ConsentTemplates` when a participant lacked enrollment rows, failed to resolve non-GUID `SiteCode` values deterministically, and returned flat study/site arrays that could mispair multi-study assignments.
4. `HttpBeaconBiometricLivenessEvaluator` allowed plaintext `http://` endpoints outside Development/Test, did not cap upstream response sizes at 64 KiB, and did not fail closed on `"REJECTED"`, `"UNAVAILABLE"`, or unrecognized non-empty `status` values when `is_live: true`.

## 2. Decision Drivers & Constraints

- **Driver 1 (21 CFR Part 11 Attribution & Single-Use Staging):** Coordinator liveness overrides must require step-up electronic signature (`beacon.consent.liveness_fallback`), bind `liveness_jti` across `LIVENESS_COORDINATOR_FALLBACK_ISSUED`, `LIVENESS_COORDINATOR_FALLBACK_CLAIMED`, and `CAPTURE_CONSENT` audit records, and stage encrypted single-use 15-minute payloads inside schema `beacon` with forced PostgreSQL tenant RLS (`K-SCOPE-1`, `K-TRUTH-1`).
- **Driver 2 (DB-Free Public Edge Isolation):** `Cadence.Beacon.Portal` must remain database-free (`PLAT-UNIQUE-003`), acting strictly as a stateless authenticated proxy for participant fallback claims and context hydration while keeping raw liveness tokens out of staff UI, logs, and browser storage.
- **Driver 3 (Fail-Closed Scope & Evaluator Perimeter):** Participant context resolution must never leak un-enrolled tenant studies, must return paired `(study_id, site_id)` assignments, and the HTTP liveness evaluator must enforce HTTPS outside Development/Test, bound response reads to 64 KiB, and fail closed on rejected or unknown statuses.

## 3. Options Considered

### Option 1: Server-Side Encrypted Staging Table with Forced RLS, Paired Assignments, and Fail-Closed Evaluator (Selected)

- **Overview:** Add `beacon.beacon_coordinator_liveness_fallbacks` (`BeaconCoordinatorLivenessFallback`, `IGxPAuditable`) with forced tenant RLS to store AES-256-GCM + HKDF-SHA256 encrypted fallback tokens with scope-bound AAD (`tenant|study|site|participant|jti`), enforce `.RequireGxPProductSignature("beacon.consent.liveness_fallback", ...)` on issuance, expose stateless BFF/internal single-use claim endpoints, emit paired `study_assignments` from `BeaconEligibilityGate` without tenant-wide template fallback scans, and harden `HttpBeaconBiometricLivenessEvaluator` with startup HTTPS validation, 64 KiB bounded stream reads, and strict status checks.
- **Pros:**
  - Keeps raw fallback tokens encrypted at rest, single-use, and invisible to staff UI and persistent browser storage.
  - Preserves `Cadence.Beacon.Portal` as a stateless DB-free edge while giving participants a one-tap WCAG 2.2 AA claim control.
  - Eliminates cross-study tenant leaks and guarantees deterministic `(study_id, site_id)` pairing and fail-closed liveness verdicts.
- **Cons:**
  - Adds a dedicated `beacon.beacon_coordinator_liveness_fallbacks` table and EF Core migration in schema `beacon`.

### Option 2: Return Raw Fallback Token to Staff Workspace for Manual Out-of-Band Transfer

- **Overview:** Keep the coordinator fallback stateless by displaying the issued liveness JWT to the study coordinator to read or message to the participant.
- **Pros:**
  - Avoids adding a persistence table and migration in schema `beacon`.
- **Cons:**
  - Exposes bearer attestation tokens in staff DOM, screens, and ad-hoc channels, prevents atomic supersession and single-use claim auditing, and degrades participant accessibility.

## 4. Decision Outcome

- **Chosen Option:** Option 1
- **Justification:** Option 1 satisfies 21 CFR Part 11 step-up signature attribution, 1:1 `liveness_jti` Merkle audit correlation, PostgreSQL forced tenant RLS, DB-free portal edge isolation, zero tenant study leakage, and fail-closed HTTP liveness evaluation without exposing raw attestation tokens.

## 5. Consequences & Trade-offs

- **Positive Impact:** Coordinator overrides are cryptographically attested, encrypted at rest with scope-bound AAD, atomically single-use, and auditable end-to-end; participants receive exact `(study_id, site_id)` pairs and a one-tap fallback claim; HTTP liveness evaluation fails closed on plaintext non-dev URLs, oversized payloads, and non-verified statuses.
- **Negative Impact / Technical Debt:** Operators deploying non-Development/non-Test environments must configure an `https://` in-deployment liveness endpoint or startup validation will fail fast.
- **Mitigation Strategy:** Allow loopback/in-deployment `http://` strictly in Development/Test environments, document `beacon.beacon_coordinator_liveness_fallbacks` in `docs/schema/beacon.md`, and enforce all invariants in unit, PostgreSQL 18 integration, architecture, and frontend test suites.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `platform/core/Cadence.Core.GxP`, `products/beacon/Cadence.Products.Beacon`, `products/beacon/Cadence.Products.Beacon.Contracts`, `products/beacon/Cadence.Beacon.Edge.Contracts`, `products/beacon/portal`, `apps/subject-portal`, `apps/web`, `docs/schema/beacon.md`.
- **Verification Plan:** Validated by `BeaconLivenessFallbackHardeningTests`, `BeaconLivenessAndContextIntegrationTests` on PostgreSQL 18, `tests/architecture/Cadence.Architecture.Tests.csproj`, `apps/subject-portal/tests/coordinator_liveness_fallback.test.js`, `apps/web/tests/components/canvas/ParticipantLivenessFallback.spec.ts`, `node scripts/generate-adr-register.mjs --dry-run`, and CI quality gates (`adrs`, `security`, `schema-doc`, `frontend:policy`, `frontend:bundle`).
