# ADR-SECURITY-20261130-retire-gateway-tenant-readonly-shim: Retire Gateway IsTenantReadOnlyAsync Entitlement Cache Shim

- **ID:** ADR-SECURITY-20261130-retire-gateway-tenant-readonly-shim
- **Date:** 2026-11-30
- **Last-Revised:** 2026-12-01
- **Status:** Accepted
- **Category:** security
- **Scope:** Core
- **GxP-Impact:** Blinding/RLS
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** None
- **Enforced-By:** tests/Cadence.IntegrationTests/Security/StandaloneServiceScopeAuthorizationTests.cs

- **Authors:** @fderuiter
- **Deciders:** @fderuiter
- **Requirements:** PRD-SYS-001, PRD-SYS-004, PRD-SYS-192

---

## 1. Context & Problem Statement

Following `ADR-2605`, the API Gateway resolves and caches full workspace commercial posture (`TenantPosture`: `IsReadOnly`, `ProductFamilies`, and optional `Scoping` caps) via `ITenantEntitlementCache.GetPostureAsync` in `GatewayIdentityForwarding.UseTenantEntitlementPosture` and `GatewayIdentityForwarding.AddSignedIdentityTransform` (`apps/gateway/src/GatewayIdentityForwarding.cs`). Those middleware components attach HMAC-signed `X-Tenant-Read-Only`, `X-Tenant-Product-Families`, and `X-Tenant-Scoping` headers to proxied downstream requests and fail closed with `503 Service Unavailable` (`K.Commercial.EntitlementPostureUnavailable`) whenever the Clinical Kernel posture endpoint is unreachable or returns malformed data.

`ITenantEntitlementCache` and `GatewayTenantEntitlementCache` (`apps/gateway/src/GatewayTenantEntitlementCache.cs`) still carried an unreferenced `IsTenantReadOnlyAsync(string tenantCode, CancellationToken cancellationToken = default)` shim that called `GetPostureAsync` and discarded `ProductFamilies` and `Scoping`. Retaining a boolean-only posture method on the gateway entitlement cache interface risked future middleware callers checking read-only state in isolation while bypassing product-family and scoping-cap enforcement.

## 2. Decision Drivers & Constraints

- **Single Full-Posture Enforcement Surface (`ADR-2605`, `PRD-SYS-192`):** Gateway edge callers must resolve the complete `TenantPosture` snapshot (`IsReadOnly`, `ProductFamilies`, `Scoping`) in one fail-closed lookup rather than reading partial boolean slices.
- **Fail-Closed Commercial Posture (`PRD-SYS-001`, `PRD-SYS-004`):** `GetPostureAsync` must remain the sole lookup contract so upstream kernel failures consistently surface `GatewayEntitlementUnavailableException` and `503 Service Unavailable`.
- **Zero Dead Security Shims:** Unused security and tenancy shims in `apps/gateway/` increase review overhead and must be retired once all proxy transforms use `GetPostureAsync`.

## 3. Options Considered

### Option 1: Remove `IsTenantReadOnlyAsync` from `ITenantEntitlementCache` and `GatewayTenantEntitlementCache` (Selected)

- **Overview:** Delete `IsTenantReadOnlyAsync` from both `ITenantEntitlementCache` and `GatewayTenantEntitlementCache` in `apps/gateway/src/GatewayTenantEntitlementCache.cs`, leaving `GetPostureAsync`, `Evict`, and `EvictAll` as the complete cache contract.
- **Pros:**
  - Eliminates an unreferenced partial-posture wrapper from the gateway security boundary.
  - Ensures every gateway caller consumes the full `TenantPosture` record (`IsReadOnly`, `ProductFamilies`, `Scoping`) returned by `GetPostureAsync`.
  - Preserves existing fail-closed `503 Service Unavailable` behavior, 30-second `IClock` TTL caching, and commercial mutation cache eviction without runtime behavior changes.
- **Cons:**
  - Any hypothetical future caller needing only `IsReadOnly` must read `(await cache.GetPostureAsync(tenantCode, ct)).IsReadOnly` explicitly.

### Option 2: Retain `IsTenantReadOnlyAsync` as a Convenience Wrapper

- **Overview:** Keep `IsTenantReadOnlyAsync` on `ITenantEntitlementCache` and `GatewayTenantEntitlementCache` delegating to `GetPostureAsync`.
- **Pros:**
  - Requires no edits in `apps/gateway/`.
- **Cons:**
  - Leaves dead code on a security-critical gateway interface and invites partial posture checks that ignore `ProductFamilies` and `Scoping`.

## 4. Decision Outcome

- **Chosen Option:** Option 1
- **Justification:** Retiring `IsTenantReadOnlyAsync` aligns `ITenantEntitlementCache` strictly with `ADR-2605` by making `GetPostureAsync` the single gateway entitlement lookup method, preventing partial-posture misuse while removing dead code from `apps/gateway/`.

## 5. Consequences & Trade-offs

- **Positive Impact:** Simplifies `ITenantEntitlementCache` and `GatewayTenantEntitlementCache` to active methods only (`GetPostureAsync`, `Evict`, `EvictAll`) and guarantees that gateway entitlement lookups always return the complete `TenantPosture`.
- **Negative Impact / Technical Debt:** None; `IsTenantReadOnlyAsync` had zero production or test callers.
- **Mitigation Strategy:** Verified via repository-wide static and reflection search, gateway unit tests, architecture tests, and `cadence check` ADR gates.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `apps/gateway`, `docs/adr/security/`.
- **Verification Plan:** Build `Cadence.sln` with `TreatWarningsAsErrors`, execute `Cadence.ArchitectureTests` and `Cadence.UnitTests` (including gateway forwarding and entitlement posture tests), and run `cadence check adrs` and `cadence check doc-index`.
