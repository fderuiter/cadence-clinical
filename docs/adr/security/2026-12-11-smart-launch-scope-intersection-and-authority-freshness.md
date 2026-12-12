# ADR-SECURITY-20261211-smart-launch-scope-intersection-and-authority-freshness: HMAC-Signed SMART Launch Context, Cross-Host 1-Second Authority Freshness, Privileged Session Ceilings, and Zero-Disclosure Scope Intersection

- **ID:** ADR-SECURITY-20261211-smart-launch-scope-intersection-and-authority-freshness
- **Date:** 2026-12-11
- **Last-Revised:** 2026-12-11
- **Status:** Accepted
- **Category:** security
- **Scope:** Cross-Cutting
- **GxP-Impact:** 21 CFR Part 11, Data Integrity
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-2455, ADR-2515, ADR-2516, ADR-SECURITY-20261130-bind-smart-signing-keys-to-tenant-and-ehr-endpoints-to-study-and-site-scope
- **Enforced-By:** tests/Cadence.UnitTests/Gateway/GatewaySmartLaunchAndSessionPolicyTests.cs, tests/Cadence.UnitTests/Interop/SmartLaunchScopeIntersectionTests.cs, tests/Cadence.IntegrationTests/Interop/SmartLaunchAndAuthorityFreshnessPostgresTests.cs, tests/Cadence.IntegrationTests/Kernel/KernelAuthorityFreshnessPostgresTests.cs
- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

Under `PRD-SYS-001`, `PRD-ESR-002`, and Cadence Clinical's delegated SMART on FHIR and authorization freshness contracts (`CORE-FEAT-731`, `PLAT-FEAT-701`), three security gaps remained across the gateway-to-service trust boundary:

1. **Delegated SMART on FHIR Launch Scope Intersection:** While the API gateway forwarded OIDC user identity, roles, tenant, study, and site scope under HMAC-SHA256, it did not forward SMART launch and session claims (`iss`, `client_id`/`azp`, `scope`/`scp`, `patient`/`launch_patient`, `auth_time`, `amr`, `sid`/`jti`, `authority_checked_at`). Downstream eSource routes in `apps/interop` therefore could not intersect patient-bound SMART scopes with caller grants or suppress existence signals for out-of-scope subjects.
2. **Cross-Host 1-Second Revocation & Authority Freshness Bound:** Token-only or long-TTL cached authorization decisions allow a revoked investigator or coordinator to continue reading or exporting regulated clinical data past the 1-second revocation deadline, or to silently succeed when the Clinical Kernel authority service is unreachable.
3. **Privileged Session Ceilings & Refresh-Token Family Revocation:** Access token lifetime ceilings (5 minutes), privileged session ceilings (MFA requirement, 15-minute inactivity cut-off, 8-hour absolute ceiling), and refresh-token rotation (24-hour max lifetime with reuse-triggered full-family revocation) must be deterministically enforced via `IClock` across the gateway edge.

## 2. Decision Drivers & Constraints

- **Fail-Closed Zero-Existence-Signal Boundary:** Any delegated SMART caller requesting an out-of-scope subject or missing required SMART scopes (`patient/Observation.read`/`write`, or `patient/*` without a bound `patient` claim) must receive an identical `404 Not Found` response whether the target record exists or not, revealing zero restricted fields, counts, or identifiers.
- **Strict 1-Second Freshness Bound:** Protected operations must verify current Kernel grant state within 1 second (`IClock`), failing closed (`503 Service Unavailable`) whenever currency cannot be confirmed and denying immediately (`403`/`401`) for any known revocation.
- **HMAC-SHA256 Backward Compatibility:** Extending `GatewayIdentity` and `HmacSigner` with SMART launch and session headers must omit unset optional fields from the canonical signing payload so existing non-SMART callers remain byte-for-byte compatible while any forged or tampered SMART header is cryptographically rejected (`401`).
- **2+8 Architectural Boundary:** The internal Kernel freshness probe (`GET /api/v1/kernel/authority/freshness`) must be restricted to `TrustOperators.GatewayAuthorityProbe` (`svc:gateway-authority`) and excluded from public OpenAPI contracts (`.ExcludeFromDescription()`).

## 3. Options Considered

### Option 1: Per-Service Direct OIDC Token Introspection

- **Overview:** Forward raw OIDC bearer tokens to every downstream service and let each service introspect the IdP and query Kernel grants directly.
- **Pros:**
  - ✅ No new gateway HMAC headers required.
- **Cons:**
  - ❌ Violates the single-ingress gateway trust boundary (`ADR-2515`), duplicates OIDC and session-policy logic across every host, and multiplies IdP/Kernel fan-out latency.

### Option 2: Gateway HMAC-Signed SMART Launch Context, Dedicated Kernel Freshness Probe, and Edge Session/Refresh Enforcement (Selected)

- **Overview:** Extend `GatewayIdentity`, `HmacSigner`, `GatewayAuthenticationHandler`, and `Principal` with strongly-typed `SmartLaunchContext` headers (`X-Auth-Issuer`, `X-Client-Id`, `X-Smart-Scopes`, `X-Smart-Patient`, `X-Auth-Time`, `X-Auth-Amr`, `X-Session-Id`, `X-Authority-Checked-At`). Expose `GET /api/v1/kernel/authority/freshness` in `Cadence.Kernel.Api` restricted to `svc:gateway-authority`, queried by `GatewayAuthorityFreshnessService` with a strict 1-second timeout and `< 1s` freshness ceiling. Enforce 5-minute access token ceilings, privileged MFA / 15-minute inactivity / 8-hour absolute ceilings, and refresh-token rotation with reuse-triggered full-family revocation in `apps/gateway`. Enforce SMART patient launch scope intersection and zero-disclosure `404` / stale-authority `503` checks across `apps/interop` eSource routes and Kernel study export streaming.
- **Pros:**
  - ✅ Preserves the single-ingress HMAC trust architecture with zero downstream IdP coupling.
  - ✅ Guarantees 1-second cross-host revocation propagation and fail-closed stale-authority behavior via `IClock`.
  - ✅ Eliminates existence leaks for out-of-scope subjects and scopes on all eSource read, list, ingest, poll, query, provenance, and reconciliation endpoints.
  - ✅ Maintains 100% backward compatibility for non-SMART callers and existing OpenAPI schemas.
- **Cons:**
  - ❌ Adds a lightweight internal HTTP freshness probe per uncached (< 1s) gateway request on protected routes.

## 4. Decision Outcome

- **Chosen Option:** Option 2
- **Justification:** Option 2 enforces every `CORE-FEAT-731` and `PLAT-FEAT-701` invariant at the canonical gateway, kernel, and interop boundaries while preserving HMAC-SHA256 tamper resistance, deterministic `IClock` testability, and zero OpenAPI drift.

## 5. Consequences & Trade-offs

- **Positive Impact:** Delegated SMART on FHIR launches are strictly intersected with bound patient context and resource scopes with zero existence signal; revoked grants (including study-scoped grants) and reused refresh tokens terminate access within 1 second across hosts; privileged sessions always fail closed on missing MFA, `auth_time`, or `iat`/`exp` claims and enforce 15-minute inactivity and 8-hour absolute ceilings; stale or unreachable authority fails closed with a 500 ms positive cache TTL and 250 ms cross-host NTP skew tolerance.
- **Known Limitations & Technical Debt:**
  - **Process-local gateway session/revocation state (multi-replica & restart boundary):** `InMemorySessionActivityTracker`, `RefreshTokenFamilyService` refresh families/tokens, and `GatewayAuthorityFreshnessService` local session/actor revocation maps currently live in gateway process memory. In a multi-replica gateway deployment or across gateway restarts, a session logout or refresh-family revocation on one host is not replicated to other gateway hosts (the Kernel probe checks durable grant state, not gateway-local session IDs). Before scaling the API gateway horizontally in production, these stores must be backed by a shared persisted store (e.g., PostgreSQL or Redis) and revocation/reuse events must be written to a durable 21 CFR Part 11 audit trail (in addition to the structured `ILogger` security events emitted today).
  - **Refresh endpoint not yet live:** `IRefreshTokenFamilyService` implements the rotation, 24-hour ceiling, and reuse-revocation policy engine, but OIDC login issuance and access-token minting remain delegated to Keycloak; `POST /api/v1/auth/refresh` is excluded from public OpenAPI and returns `501 Not Implemented` (`REFRESH_ENDPOINT_NOT_LIVE`) until IdP broker wiring is completed.
  - **Opt-in all-tenant-routes freshness:** `GATEWAY_AUTHORITY_FRESHNESS_ENABLED` defaults to `false` so non-grant-backed tenant routes are not unexpectedly denied with `403`, while delegated SMART contexts, eSource routes, and Kernel study export routes always enforce 1-second study-scoped Kernel authority freshness.
- **Mitigation Strategy:** Real PostgreSQL 18 integration tests (`SmartLaunchAndAuthorityFreshnessPostgresTests`, `KernelAuthorityFreshnessPostgresTests`) and unit tests (`GatewaySmartLaunchAndSessionPolicyTests`, `SmartLaunchScopeIntersectionTests`) continuously verify every ceiling, tamper rejection, zero-disclosure boundary, and 1-second revocation deadline in CI.

## 6. Implementation & Verification

- **Affected Repositories / Services:**
  - `packages/kernel/src/Cadence.Kernel.Abstractions/Tenancy/CommercialModels.cs`
  - `packages/kernel/src/Cadence.Kernel.Api/KernelAuthorityFreshnessEndpoints.cs`, `KernelTrustEndpoints.cs`, `KernelExportEndpoints.cs`
  - `packages/security/src/Authentication/SmartLaunchContext.cs`, `GatewayIdentity.cs`, `HmacSigner.cs`, `GatewayAuthenticationHandler.cs`, `ProductFamilyGuardMiddleware.cs`
  - `packages/security/src/Rbac/Principal.cs`, `CallerScope.cs`, `ClinicalScopeGuard.cs`
  - `apps/gateway/src/GatewayAuthorityFreshnessService.cs`, `GatewaySessionPolicyMiddleware.cs`, `RefreshTokenFamilyService.cs`, `RefreshTokenEndpoints.cs`, `GatewayIdentityForwarding.cs`, `Program.cs`
  - `apps/interop/src/Application/Services/SmartLaunchScopeEvaluator.cs`, `EsourceIngestionService.cs`, `EsourceReconciliationService.cs`, `EsourceQueryAndProvenanceHelper.cs`
  - `apps/interop/src/Endpoints/EsourceEndpoints.cs`
- **Verification Plan:**
  - Unit tests: `GatewaySmartLaunchAndSessionPolicyTests`, `SmartLaunchScopeIntersectionTests`.
  - Real PostgreSQL 18 integration tests: `SmartLaunchAndAuthorityFreshnessPostgresTests`, `KernelAuthorityFreshnessPostgresTests`, `EsourceReconciliationPostgresTests`.
  - Governance & architecture gates: `AdrGovernanceTests`, `ParityLedgerGovernanceTests`, `CleanRoomBaselineIntegrityTests`, `LegacyRatchetTests`, `Cadence.ArchitectureTests`.
