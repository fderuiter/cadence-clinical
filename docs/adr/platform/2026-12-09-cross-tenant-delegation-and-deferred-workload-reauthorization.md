# ADR-PLATFORM-20261209-cross-tenant-delegation-and-deferred-workload-reauthorization: Cross-Tenant Delegation and Deferred Workload Reauthorization

- **ID:** ADR-PLATFORM-20261209-cross-tenant-delegation-and-deferred-workload-reauthorization
- **Date:** 2026-12-09
- **Last-Revised:** 2026-12-09
- **Status:** Accepted
- **Category:** platform
- **Scope:** Cross-Cutting
- **GxP-Impact:** Blinding/RLS, Data Integrity, 21 CFR Part 11
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-2455, ADR-2548
- **Enforced-By:** tests/Cadence.UnitTests/Kernel/CrossTenantDelegationTests.cs, tests/Cadence.UnitTests/Kernel/KernelTenantIsolationEnforcementTests.cs
- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

`CORE-FEAT-729`, `PLAT-FEAT-702`, and `PLAT-AMB-702` (supporting clinical tenant isolation and audited access control under `PRD-SYS-001`) require explicit architectural decisions on:

1. Whether sponsor/partner tenant linkage confers implicit operational authority across tenants.
2. Whether queued or deferred workloads (such as asynchronous clinical exports) may continue executing or disclosing prepared artifacts after the requesting principal's grant has been revoked.

## 2. Decision Drivers & Constraints

- **Zero Privilege Spillover:** Partner tenant linkage must never imply operational capability; every cross-tenant action requires an explicit, scoped, revocable delegation.
- **Current-Scope Enforcement:** Queued snapshot grants conflict with live revocation and blinding controls (`PRD-SYS-001`); authority must be evaluated against live grants at execution and disclosure time using `IClock`.
- **Uniform Existence Protection:** Denied or revoked cross-tenant and out-of-scope requests must disclose zero restricted metadata or bytes.

## 3. Options Considered

### Option 1: Implicit tenant-link capability inheritance with submission-time grant snapshots

- **Pros:** Fewer authorization checks during worker execution and artifact download.
- **Cons:** Allows lateral privilege spillover across linked tenants and leaks restricted export bytes after actor grant revocation, violating `CORE-FEAT-729` and `PLAT-FEAT-702`.

### Option 2: Explicit revocable `CrossTenantDelegation` + execution & retrieval reauthorization (Selected)

- **Pros:** Guarantees zero implicit spillover from tenant linkage and zero bytes disclosed after revocation while preserving bitemporal `IClock` semantics.
- **Cons:** Requires live authorization checks at both deferred export execution and artifact retrieval boundaries.

## 4. Decision Outcome

1. **Tenant Linkage vs. Explicit Cross-Tenant Delegation (`CORE-FEAT-729`):**
   - A `TenantLink` between `SourceTenantId` and `TargetTenantId` establishes trust topology only and grants **zero** operations by itself.
   - Cross-tenant execution requires an explicit `CrossTenantDelegation` bound to `(DelegationId, SourceTenantId, TargetTenantId, Delegate, ParentGrantId, AllowedCapabilities, TargetScope, ValidFrom, ValidTo, RevokedAt)`.
   - `ICrossTenantDelegationEvaluator` permits an operation only when the intersection of (a) an active, unrevoked `CrossTenantDelegation` at `IClock.UtcNow`, (b) the delegator's active parent grant chain in `TargetTenantId` with `WithGrantOption`, (c) capability and `TargetScope` coverage of the resource's `ScopePath`, and (d) `K-AUTH-4` blinding rules all hold.
   - Revoking either the parent grant or the cross-tenant delegation immediately blocks all subsequent calls with uniform `grant.active` denial and zero restricted metadata disclosed.
2. **Deferred Workload Execution & Delivery Reauthorization (`PLAT-AMB-702`, `PLAT-FEAT-702`):**
   - Snapshot-time grants are **never** sufficient to authorize deferred export execution or artifact delivery.
   - `IDeferredExportAuthorizationGate` reauthorizes the recorded principal (or an explicitly approved delegated workload bound to an active `CrossTenantDelegation` / grant chain) at **both** worker execution time and result retrieval/delivery time against live grants and `INodeVisibility` at `IClock.UtcNow`.
   - If the principal's grant (or covering delegation) was revoked before execution, the worker aborts and produces zero export bytes. If revoked after preparation and before retrieval, the retrieval boundary refuses delivery and discloses zero restricted bytes.

## 5. Consequences & Trade-offs

- **Positive Impact:** Eliminates cross-tenant spillover and post-revocation export leakage while maintaining strict `IClock` bitemporal semantics and PostgreSQL RLS isolation.
- **Trade-off:** Deferred export pipelines must persist the requesting principal and optional source tenant ID so reauthorization can run cleanly at both execution and retrieval boundaries.

## 6. Implementation & Verification

- **Cross-Tenant Delegation:** `packages/kernel/src/Cadence.Kernel.Abstractions/Authorization/CrossTenantDelegation.cs`, `packages/kernel/src/Cadence.Kernel.Application/Authorization/CrossTenantDelegationEvaluator.cs`.
- **Deferred Export Reauthorization:** `packages/kernel/src/Cadence.Kernel.Application/Exports/DeferredExportAuthorizationGate.cs`, `packages/kernel/src/Cadence.Kernel.Api/KernelExportEndpoints.cs`.
- **Verification:** Verified by `tests/Cadence.UnitTests/Kernel/CrossTenantDelegationTests.cs` and `tests/Cadence.UnitTests/Kernel/KernelTenantIsolationEnforcementTests.cs`.
