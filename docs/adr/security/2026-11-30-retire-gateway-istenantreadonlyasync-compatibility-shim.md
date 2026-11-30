# ADR-SECURITY-20261130-retire-gateway-istenantreadonlyasync-compatibility-shim: Retire gateway IsTenantReadOnlyAsync compatibility shim

- **Status:** Accepted
- **Date:** 2026-11-30
- **Authors:** @fderuiter
- **Deciders:** @fderuiter
- **Requirements:** PRD-SYS-001 (21 CFR Part 11 fail-closed access controls and commercial posture enforcement)

---

## 1. Context & Problem Statement

`ADR-2605` replaced boolean-only workspace read-only checks at the YARP gateway edge with full commercial posture signing via `ITenantEntitlementCache.GetPostureAsync(string tenantCode, CancellationToken cancellationToken = default)`, which resolves `TenantPosture` (`IsReadOnly`, `ProductFamilies`, and optional `Scoping`) from `GET /api/v1/kernel/entitlements/posture` and signs `X-Tenant-Read-Only`, `X-Tenant-Product-Families`, and `X-Tenant-Scoping` onto every proxied request (`PRD-SYS-001`). During that cutover, `ITenantEntitlementCache.IsTenantReadOnlyAsync` (`apps/gateway/src/GatewayTenantEntitlementCache.cs`) was retained as a compatibility wrapper returning `(await GetPostureAsync(tenantCode, cancellationToken)).IsReadOnly`. Every gateway middleware and test consumer has since migrated to `GetPostureAsync`, leaving `IsTenantReadOnlyAsync` with zero callers across the codebase.

## 2. Decision Drivers & Constraints

- **Single Canonical Gateway Posture Contract (`ADR-2605`, `PRD-SYS-001`):** Gateway middleware and downstream header signing must resolve the complete `TenantPosture` snapshot once per request rather than maintaining parallel boolean-only shims that omit `ProductFamilies` and `Scoping`.
- **Fail-Closed Edge Security Hygiene:** Removing unreferenced methods on security-critical gateway interfaces eliminates dead surface area and prevents accidental reintroduction of partial posture checks that ignore product-family or scoping caps.
- **ADR Governance (`AdrValidatorService.ArchitecturalChanges`):** Changes under `apps/gateway/` require an explicit architectural decision record in `docs/adr/security/` documenting the contract change.

## 3. Options Considered

### Option 1: Remove `IsTenantReadOnlyAsync` from `ITenantEntitlementCache` and `GatewayTenantEntitlementCache` (Selected)

- **Overview:** Delete `ValueTask<bool> IsTenantReadOnlyAsync(string tenantCode, CancellationToken cancellationToken = default)` from `ITenantEntitlementCache` and its wrapper implementation on `GatewayTenantEntitlementCache`, keeping `GetPostureAsync`, `Evict`, and `EvictAll` as the sole cache contract.
- **Pros:**
  - ✅ Enforces `GetPostureAsync` as the single fail-closed posture resolution path at the gateway boundary (`ADR-2605`).
  - ✅ Removes dead interface and implementation surface in `Cadence.Apps.Gateway` with zero runtime or wire-contract impact.
- **Cons:**
  - ❌ Any hypothetical out-of-tree mock implementing `ITenantEntitlementCache` would need to drop the unused member (none exist in this monorepo).

### Option 2: Retain `IsTenantReadOnlyAsync` Indefinitely or Mark `[Obsolete]`

- **Overview:** Leave the wrapper on `ITenantEntitlementCache` or annotate it `[Obsolete]` under `<TreatWarningsAsErrors>true</TreatWarningsAsErrors>`.
- **Pros:**
  - ✅ Avoids touching `apps/gateway/src/GatewayTenantEntitlementCache.cs`.
- **Cons:**
  - ❌ Preserves dead security-edge surface area after all callers have already cut over to `GetPostureAsync`.

## 4. Decision Outcome

- **Chosen Option:** Option 1
- **Justification:** All gateway callers and tests already consume `ITenantEntitlementCache.GetPostureAsync`, so retiring `IsTenantReadOnlyAsync` completes the `ADR-2605` migration cleanly without altering HTTP endpoints, signed headers, caching TTLs, or fail-closed error semantics.

## 5. Consequences & Trade-offs

- **Positive Impact:** `ITenantEntitlementCache` exposes only active posture-resolution and cache-eviction operations (`GetPostureAsync`, `Evict`, `EvictAll`), preventing callers from bypassing product-family and scoping posture fields.
- **Negative Impact / Technical Debt:** None; no internal or external consumers invoke `IsTenantReadOnlyAsync`.
- **Mitigation Strategy:** Verify zero static or reflection references across `Cadence.sln` and run gateway, security, architecture, and ADR validation suites.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `apps/gateway/src/GatewayTenantEntitlementCache.cs`, `docs/adr/security/`.
- **Verification Plan:** Verified via `dotnet build Cadence.sln`, `Cadence.ArchitectureTests`, `Cadence.UnitTests`, and `pnpm cadence check adrs`.
