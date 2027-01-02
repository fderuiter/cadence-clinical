# ADR-PLATFORM-20270102-kernel-account-stewardship-and-role-authority-boundary: Kernel Account Stewardship, Distinct Role Authority, and GxP Modification Attribution

- **ID:** ADR-PLATFORM-20270102-kernel-account-stewardship-and-role-authority-boundary
- **Date:** 2027-01-02
- **Last-Revised:** 2027-01-02
- **Status:** Accepted
- **Category:** platform
- **Scope:** Workspace, Core
- **GxP-Impact:** 21 CFR Part 11, Blinding/RLS, Data Integrity
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-2256, ADR-2455, ADR-2548, ADR-SECURITY-20261213-patient-identity-authorization-and-disclosure-contract
- **Enforced-By:** tests/Cadence.UnitTests/Kernel/Bc11AccessAndAccountabilityTests.cs, tests/Cadence.IntegrationTests/Kernel/KernelAccountStewardshipAndAttributionPostgresTests.cs
- **Authors:** @fderuiter
- **Deciders:** @fderuiter
- **Requirements:** PRD-SYS-001

---

## 1. Context & Problem Statement

BC-11 (`cadence-workspace/features/bc-11-access-and-accountability.md`) defines four P0 Workspace access and accountability contracts (`WORK-FEAT-767`, `WORK-FEAT-768`, `WORK-FEAT-769`, `WORK-FEAT-772`) and one open ambiguity (`WORK-AMB-721`) regarding whether delegated account creation, timed lockout evaluation, and delegated unlock are admitted inside the Cadence Kernel/Workspace boundary or managed solely by an external identity provider:

1. **Operation-specific role read vs. list gating (`WORK-FEAT-767`):** `GET /api/v1/kernel/roles` previously admitted broad trust readers without distinguishing single-role inspection (`role.read`) from tenant-wide enumeration (`role.list`), and lacked a `GET /api/v1/kernel/roles/{roleRef}` route.
2. **Delegated account creation and privilege ceiling (`WORK-FEAT-768`, `WORK-AMB-721`):** `AccountSecurityStewardshipService` existed only in-memory for lockout clearance (`WORK-FEAT-770`) and conditional updates (`WORK-FEAT-771`), without a persistent RLS-isolated store or atomic delegated account creation enforcing both a capability ceiling and explicit privileged-role authority.
3. **Deterministic timed lockout evaluation (`WORK-FEAT-769`, `WORK-AMB-721`):** Keycloak configures brute-force protection (`failureFactor = 5`, `waitIncrementSeconds = 60`, `maxFailureWaitSeconds = 900`), while `KeycloakCredentialVerifier` must remain non-leaky (`CredentialCheck.Rejected` on sign-in failure). Operators still need an explicit, capability-gated (`account.lockout.read`) status query that evaluates lockout expiry deterministically against `IClock`.
4. **Automatic creation and modification attribution (`WORK-FEAT-772`):** `IGxPAuditable` and `AggregateRootBase` carried `CreatedAt` and `CreatedBy` but lacked `ModifiedAt` and `ModifiedBy`, and `GxPAuditInterceptor` stamped creation metadata only on `AggregateRootBase` rather than all `IGxPAuditable` entities.

## 2. Decision Drivers & Constraints

- **Tenant isolation (ADR-2250, ADR-2548):** Any persistent account security table in `kernel` must carry `tenant_id` and `FORCE ROW LEVEL SECURITY` (`EnableTenantIsolation`).
- **Non-leaky authentication boundary (ADR-2256, `WORK-AMB-716`):** Authentication sign-in paths (`KeycloakCredentialVerifier`) must never disclose lockout status to unauthenticated callers; lockout inspection is admitted only on an authenticated, capability-gated operational endpoint.
- **Deterministic GxP time (`IClock`):** All lockout windows, expiry evaluations, and audit timestamps must derive exclusively from `IClock` (zero wall-clock calls).
- **Zero unmigrated product schema drift:** Adding `ModifiedAt` and `ModifiedBy` to `IGxPAuditable` and `AggregateRootBase` must not force immediate migrations across the 8 product schemas or legacy standalone apps.

## 3. Options Considered

### Option 1: Kernel-persisted account stewardship under forced Tenant RLS + opt-in modification attribution columns (Selected)

- **Overview:** Persist tenant-scoped account security state in `kernel.account_security_records` under `FORCE ROW LEVEL SECURITY`, expose `/api/v1/kernel/accounts` alongside `/api/v1/kernel/roles/{roleRef}` in `MapKernelTrust()`, gate role reads with distinct `role.read` / `role.list` capabilities, and add `[NotMapped]` `ModifiedAt`/`ModifiedBy` properties to `AggregateRootBase` (with default interface members on `IGxPAuditable`) mapped explicitly in `KernelDbContext` via `AuditColumns.Configure`.
- **Pros:**
  - Resolves `WORK-AMB-721` cleanly: delegated account creation, timed lockout, unlock, and conditional security-state updates are governed by the Kernel authority plane while Keycloak remains the credential/OIDC issuer.
  - Zero changes to `Platform.Host/Program.cs`, `GxPProductSignatures.cs`, or unmigrated product schemas.
  - Deterministic `IClock` evaluation enables repeatable lockout expiry and GxP audit verification without wall-clock sleeps.
- **Cons:**
  - Product DbContexts that want persisted `modified_at` / `modified_by` columns must opt in via `GxPModuleDbContext.MapModificationAttributionAnnotation` and a targeted migration.

### Option 2: Delegate all account stewardship exclusively to Keycloak Admin REST API

- **Pros:**
  - No new table in the `kernel` schema.
- **Cons:**
  - Cannot enforce Kernel bitemporal capability ceilings (`role.define`, `grant.issue`, `account.assign_privileged_role`) atomically inside a PostgreSQL transaction.
  - Introduces network-coupled state drift and breaks deterministic `IClock` testing for timed lockout expiry.

## 4. Decision Outcome

- **Chosen Option:** Option 1
- **Justification:** Option 1 satisfies 21 CFR Part 11 attribution, forced PostgreSQL Tenant RLS, atomic privilege-ceiling enforcement, and non-leaky credential verification without disturbing product migrations.

The governing contracts are:

1. **Role read vs. list (`WORK-FEAT-767`):** `GET /api/v1/kernel/roles/{roleRef}` requires `role.read` (or `role.list`); `GET /api/v1/kernel/roles` requires `role.list`. Missing authority returns `403 Forbidden` with zero role disclosure.
2. **Delegated account creation (`WORK-FEAT-768`, `WORK-AMB-721`):** `POST /api/v1/kernel/accounts` and `AccountSecurityStewardshipService.CreateDelegatedAccountAsync` require `account.create`, verify that every effective capability of the target role is within the caller's delegable ceiling, and require `account.assign_privileged_role` for high-privilege roles (`tenant.provision`, `grant.issue`, `role.define`, `account.assign_privileged_role`, `account.security_state.update`). Denied requests abort before persistence so no row exists in `kernel.account_security_records`. All persisted mutations (`CreateDelegatedAccountAsync`, `RecordLockoutAsync`, `ClearLockoutAsync`, `UpdateSecurityStateConditionallyAsync`) enforce optimistic concurrency (`WHERE security_revision = expected_revision`, returning `K.AccountSecurity.PreconditionFailed` / HTTP `409` on concurrent conflict) and append tamper-evident 21 CFR Part 11 Merkle audit entries to `kernel.audit_entries` (capturing actor, reason for change, and before/after snapshots) inside the same database transaction.
3. **Timed lockout evaluation (`WORK-FEAT-769`, `WORK-AMB-721`):** Keycloak remains the sole sign-in enforcement point via its realm brute-force protection (`docker/cadence-realm.json`: `failureFactor = 5`, `waitIncrementSeconds = 60`, `maxFailureWaitSeconds = 900`), and `KeycloakCredentialVerifier` continues returning `CredentialCheck.Rejected` without leaking lockout state. `kernel.account_security_records` mirrors operational lockout state for delegated stewardship (`WORK-FEAT-769`–`771`), defaulting to a `900`-second window, persisting `locked_until_utc`, and evaluating deterministically via `clock.UtcNow < LockedUntilUtc`. `GET /api/v1/kernel/accounts/{accountId}/lockout` requires `account.lockout.read`.
4. **GxP modification attribution (`WORK-FEAT-772`):** `IGxPAuditable` defines `ModifiedAt` and `ModifiedBy` (with default `null` getters for source compatibility); `AggregateRootBase` defines `[NotMapped]` `ModifiedAt`/`ModifiedBy` mapped in `KernelDbContext` via `AuditColumns.Configure` and ignored by default in `GxPModuleDbContext` unless opted in. Both `GxPAuditInterceptor` (for all `IGxPAuditable` entities) and `KernelAuditAndEventStager.Stamp` stamp authoritative `CreatedBy`/`CreatedAt` on insert and `ModifiedBy`/`ModifiedAt` on update before audit snapshot serialization, rejecting unauthenticated/empty actors prior to commit.

## 5. Consequences & Trade-offs

- **Positive Impact:** Closes `WORK-FEAT-767`, `WORK-FEAT-768`, `WORK-FEAT-769`, `WORK-FEAT-772`, and `WORK-AMB-721` with live PostgreSQL 18 forced-RLS proof while reinforcing `WORK-AMB-716`.
- **Negative Impact / Technical Debt:** Standalone product DbContexts inherit `ModifiedAt`/`ModifiedBy` on CLR objects immediately, but persist them to SQL columns only once each product schema adds its own migration and opts in.
- **Mitigation Strategy:** `GxPAuditInterceptor` writes `ModifiedAt`/`ModifiedBy` to both CLR properties and EF Core `PropertyEntry` whenever mapped, and always records the authoritative actor and timestamp in the Merkle-chained `AuditLogEntries` table.

## 6. Implementation & Verification

- **Affected Packages:** `Cadence.Core.Domain` (`IGxPAuditable`, `AggregateRootBase`), `Cadence.Core.GxP` (`GxPModuleDbContext`), `Cadence.Database` (`GxPAuditInterceptor`), `Cadence.Kernel.Abstractions` (`RoleCapabilities`, `IKernelTrustReader`), `Cadence.Kernel.Application` (`AccountSecurityStewardshipService`, `TrustCommandSlice`), `Cadence.Kernel.Persistence` (`KernelAccountSecurityEntities`, `KernelAccountSecurityStore`, `KernelAuditAndEventStager`, `AuditColumns`, migration `AddAccountSecurityRecordsAndAuditModificationColumns`), `Cadence.Kernel.Api` (`KernelTrustEndpoints`, `KernelAccountStewardshipEndpoints`).
- **Verification Plan:** `Bc11AccessAndAccountabilityTests` (unit) and `KernelAccountStewardshipAndAttributionPostgresTests` (live PostgreSQL 18 forced-RLS integration).
