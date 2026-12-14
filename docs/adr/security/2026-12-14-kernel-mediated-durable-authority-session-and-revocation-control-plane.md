# ADR-SECURITY-20261214-kernel-mediated-durable-authority-session-and-revocation-control-plane: Kernel-Mediated Durable Authority, Session, and Revocation Control Plane

- **ID:** ADR-SECURITY-20261214-kernel-mediated-durable-authority-session-and-revocation-control-plane
- **Date:** 2026-12-14
- **Last-Revised:** 2026-12-14
- **Status:** Accepted
- **Category:** security
- **Scope:** Cross-Cutting
- **GxP-Impact:** 21 CFR Part 11, Data Integrity
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** ADR-SECURITY-20261211-smart-launch-scope-intersection-and-authority-freshness
- **Related-ADRs:** ADR-2455, ADR-2515, ADR-2516, ADR-PLATFORM-20261210-per-schema-typed-merkle-audit-and-multi-schema-verifier, ADR-SECURITY-20261211-smart-launch-scope-intersection-and-authority-freshness
- **Enforced-By:** tests/Cadence.UnitTests/Core/CoreAuthorityFreshnessTests.cs, tests/Cadence.UnitTests/Gateway/GatewayDurableControlPlaneTests.cs, tests/Cadence.UnitTests/Packages/MigrationUnitTests.cs, tests/Cadence.IntegrationTests/PlatformHost/CoreDurableAuthorityPostgresTests.cs, tests/Cadence.IntegrationTests/Kernel/KernelDurableSessionControlPlanePostgresTests.cs, tests/Cadence.IntegrationTests/Kernel/KernelAuthorityFreshnessPostgresTests.cs
- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

`ADR-SECURITY-20261211-smart-launch-scope-intersection-and-authority-freshness` established HMAC-signed SMART launch context headers, the `GET /api/v1/kernel/authority/freshness` probe, and gateway edge session/refresh ceilings. However, under `PRD-SYS-001`, `CORE-NFR-703` (_Identity — Privileged human sessions_), and multi-replica / host-restart GxP resilience requirements, five durability and enforcement gaps remained:

1. **In-Memory Authority & Enrollment State in `Cadence.Core.GxP`:** `InMemoryGxPAuthorityStore` and `InMemoryGxPEnrollmentService` held Delegation of Authority capability grants/revocations and gap-free study enrollment sequences exclusively in process memory (`ConcurrentDictionary`), losing state on `Cadence.Platform.Host` restart or across replicas.
2. **Missing 1-Second Freshness Guard in `DefaultGxPAuthorityEvaluator`:** `DefaultGxPAuthorityEvaluator.IsAuthorizedAsync` did not enforce the `<= 1s` freshness bound on `X-Authority-Checked-At` via `IGxPClock` or consult durable Kernel actor/session revocations.
3. **In-Memory Session Activity, Refresh Families, and Revocation Maps in `apps/gateway`:** `InMemorySessionActivityTracker`, `RefreshTokenFamilyService`, and `GatewayAuthorityFreshnessService` maintained per-replica in-memory maps, allowing cross-replica drift, losing revocations across restarts, and leaving `POST /api/v1/auth/refresh` as a `501 Not Implemented` stub.
4. **Opt-In Rather Than Default-On Freshness Enforcement:** Privileged human sessions on tenant routes did not enforce `<= 1s` freshness by default unless `EnforceAllTenantRoutes` was explicitly toggled.
5. **Missing Cross-Host Privileged Logout Propagation:** No `POST /api/v1/auth/logout` endpoint existed to atomically clear session activity, revoke durable refresh-token families, persist a tamper-evident 21 CFR Part 11 revocation in the Kernel, and issue back-channel OIDC logout/revocation.

## 2. Decision Drivers & Constraints

- **Stateless DB-Free Gateway Boundary (`ADR-2515`):** `apps/gateway` MUST NOT take any dependency on `Cadence.Database` or `Npgsql`; all durable state is mediated through internal HMAC-signed Kernel HTTP control-plane endpoints restricted to `svc:gateway-authority` and excluded from public OpenAPI.
- **Strict 2+8 Schema Isolation & Forced Tenant RLS:** `core` schema owns `CoreAuthorityDbContext` (`core.authority_grants`, `core.enrollments`, `core.study_enrollment_sequences`, `core.authority_audit_log_entries`), and `kernel` schema owns `kernel.session_activity`, `kernel.authority_revocations`, `kernel.refresh_token_families`, and `kernel.refresh_token_records`. Every table enforces forced PostgreSQL Tenant RLS (`ENABLE` + `FORCE ROW LEVEL SECURITY`) with zero cross-schema SQL joins.
- **21 CFR Part 11 Tamper-Evident Auditability:** Every revocation, replay detection, and logout mutation appends a hash-chained audit entry in `kernel.audit_entries`; every Core enrollment transition appends a Merkle-chained entry in `core.audit_log_entries` verifiable by `IGxPDurableAuditVerifier`.
- **Fail-Closed <= 1-Second Freshness & Zero Secret Leakage:** All positive freshness caches are capped at `<= 500ms`; HTTP control-plane timeouts are `<= 1s`; any Kernel outage or stale/future-skewed `X-Authority-Checked-At` fails closed (`503`/`403`); raw refresh tokens are never persisted or sent to the Kernel (SHA-256 hashes only).

## 3. Options Considered

### Option 1: Direct Redis / PostgreSQL Access from `apps/gateway`

- **Overview:** Connect `apps/gateway` directly to PostgreSQL or a shared Redis cache for session activity, refresh families, and revocations.
- **Pros:**
  - ✅ Eliminates one internal HTTP hop per uncached control-plane write.
- **Cons:**
  - ❌ Violates the DB-free gateway architectural invariant (`K-XS-1`, `ADR-2515`), bypasses Kernel Tenant RLS and 21 CFR Part 11 audit chaining, and splits revocation truth across two stores.

### Option 2: Kernel-Mediated Durable Authority, Session, and Revocation Control Plane (Selected)

- **Overview:**
  1. Persist `Cadence.Core.GxP` grants/revocations and gap-free enrollment sequences in `CoreAuthorityDbContext` (`core` schema, forced Tenant RLS, `IGxPAuditable`, dedicated `__EFMigrationsHistory_CoreAuthority`) via `PostgresGxPAuthorityStore` and `PostgresGxPEnrollmentService`, wired in `Cadence.Platform.Host` through `AddCoreGxPDurableAuthority(configuration)`.
  2. Enforce fail-closed `<= 1s` `X-Authority-Checked-At` freshness (max 250ms future clock skew) via `IGxPClock` and durable `IKernelAuthorityControlPlane.CheckRevocationAsync` inside `DefaultGxPAuthorityEvaluator.IsAuthorizedAsync`.
  3. Add durable `kernel` schema tables (`session_activity`, `authority_revocations`, `refresh_token_families`, `refresh_token_records`) with forced Tenant RLS and internal `svc:gateway-authority`-restricted endpoints in `Cadence.Kernel.Api` (`KernelAuthorityControlEndpoints`), enriching `GET /api/v1/kernel/authority/freshness` with durable revocation status.
  4. Replace in-memory gateway state with stateless typed HTTP clients (`KernelSessionActivityTracker`, `KernelRefreshTokenFamilyService`, `GatewayAuthorityFreshnessService` with `<= 1s` timeout, `<= 500ms` positive cache TTL, fail-closed `503`), enabling default-on `<= 1s` freshness enforcement for privileged human sessions across tenant routes (retaining narrow bootstrap exceptions only for `/api/v1/signatures`, `/api/v1/auth/signature-verification`, and `/api/v1/kernel/onboarding/trial`).
  5. Wire live OIDC refresh brokering (`POST /api/v1/auth/refresh` via `OidcSessionBroker`) and cross-host privileged logout propagation (`POST /api/v1/auth/logout`) alongside `POST /api/v1/auth/revoke`.
- **Pros:**
  - ✅ Preserves a 100% DB-free stateless gateway and strict 2+8 schema boundaries.
  - ✅ Survives host restarts and horizontal scaling with zero revocation or sequence loss.
  - ✅ Anchors every revocation, replay detection, and logout in PostgreSQL Tenant RLS and 21 CFR Part 11 Merkle audit chains.
- **Cons:**
  - ❌ Adds sub-millisecond internal HTTP calls between gateway and Kernel on uncached freshness checks and refresh/logout operations.

## 4. Decision Outcome

- **Chosen Option:** Option 2
- **Justification:** Option 2 satisfies all `CORE-NFR-703` assertions (privileged MFA, 15-minute idle ceiling, 8-hour absolute ceiling, `<= 1s` cross-host revocation and logout propagation, durable refresh-token rotation with reuse-triggered full-family revocation, and durable Core authority/enrollment persistence) while keeping `apps/gateway` strictly DB-free and passing all architecture and live PostgreSQL 18 integration gates.

## 5. Consequences & Trade-offs

- **Positive Impact:** `CORE-NFR-703` graduates from `Partial` (`0/4`) to `Implemented` (`4/4`, `Verified-Complete`). Multi-host restarts preserve Core grants, revocations, gap-free study enrollment numbers, session activity watermarks, refresh-token families, and 21 CFR Part 11 audit chains.
- **Negative Impact / Technical Debt:** Adds sub-millisecond internal HTTP calls between `apps/gateway` and `Cadence.Kernel.Api` on uncached freshness checks and refresh/logout mutations, and requires deployments running `Cadence.Platform.Host` and `Cadence.Kernel.Host` to apply `CoreAuthorityDbContext` (`20261214183940_InitialCoreAuthoritySchema`) and `KernelDbContext` (`20261214180640_AddDurableAuthorityControlPlane`) migrations during rollout.
- **Mitigation Strategy:** Positive freshness results are bounded to `<= 500ms` cache TTLs, internal HTTP calls are capped at `<= 1s` timeouts with fail-closed `503` semantics, and refresh-token rotation supports a deterministic 5-second retry grace window to absorb gateway timeouts after Kernel commit without false reuse revocations.

## 6. Implementation & Verification

- **Affected Repositories / Services:**
  - `platform/core/Cadence.Core.GxP` (`CoreAuthorityDbContext`, `PostgresGxPAuthorityStore`, `PostgresGxPEnrollmentService`, `DefaultGxPAuthorityEvaluator`, `GxPProductPostgres`)
  - `platform/host/Cadence.Platform.Host` (`Program.cs`)
  - `packages/kernel/src/Cadence.Kernel.Abstractions`, `Cadence.Kernel.Persistence`, `Cadence.Kernel.Api` (`IKernelAuthorityControlPlane`, `KernelAuthorityControlPlane`, `KernelAuthorityControlEndpoints`, `KernelAuthorityFreshnessEndpoints`)
  - `apps/gateway` (`KernelSessionActivityTracker`, `KernelRefreshTokenFamilyService`, `GatewayAuthorityFreshnessService`, `GatewaySessionPolicyMiddleware`, `OidcSessionBroker`, `RefreshTokenEndpoints`, `Program.cs`)
- **Verification Plan:**
  - Unit tests: `CoreAuthorityFreshnessTests`, `GatewayDurableControlPlaneTests`, `GatewaySmartLaunchAndSessionPolicyTests`, `MigrationUnitTests`.
  - Architecture & ratchet gates: `Cadence.ArchitectureTests`, `Cadence.Architecture.Tests`.
  - Live PostgreSQL 18 integration tests: `CoreDurableAuthorityPostgresTests`, `KernelDurableSessionControlPlanePostgresTests`, `KernelAuthorityFreshnessPostgresTests`, `PerSchemaMerkleAuditPostgresTests`.
