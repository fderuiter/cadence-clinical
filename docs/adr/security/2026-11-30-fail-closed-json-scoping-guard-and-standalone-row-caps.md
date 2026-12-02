# ADR-SECURITY-20261130-fail-closed-json-scoping-guard-and-standalone-row-caps: Fail-Closed JSON Scoping Guard and Standalone Row Caps

- **ID:** ADR-SECURITY-20261130-fail-closed-json-scoping-guard-and-standalone-row-caps
- **Date:** 2026-11-30
- **Last-Revised:** 2026-12-01
- **Status:** Amended
- **Category:** security
- **Scope:** Core
- **GxP-Impact:** Blinding/RLS
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-PLATFORM-20261201-product-taxonomy-and-branding
- **Enforced-By:** tests/Cadence.IntegrationTests/Database/StandaloneScopingRowCapsPostgresTests.cs

> [!NOTE]
> The 2026-12-01 amendment below governs target implementation. Earlier sections record the original decision and its implementation context.

- **Authors:** @fderuiter
- **Deciders:** @fderuiter
- **Requirements:** PRD-SYS-001, PRD-SYS-004, PRD-SYS-192

---

## 1. Context & Problem Statement

Contracted workspace subscriptions propagate HMAC-signed `TenantScopingCaps` (`X-Tenant-Scoping` via `GatewayHeaders.TenantScoping`) from the API gateway to all 20 backend surfaces while preserving `K-XS-2` (`ADR-2604`, `ADR-2605`) so standalone clinical services never query `kernel.subscription_periods` directly.

Four enforcement gaps remained in the defense-in-depth boundary:

1. **JSON payload inspection truncation and fail-open behavior:** `SubscriptionScopingGuardMiddleware` capped JSON inspection at 64 KiB (`MaxInspectedJsonBytes = 65_536`), only examined top-level JSON object properties, and returned `null` (admitting the request) when `ContentLength` exceeded 64 KiB, when buffering failed, or when country/phase values were nested inside arrays, objects, CDISC USDM `Code`/`AliasCode` structures, or embedded JSON strings (`usdmJson`).
2. **Unmodified scalar columns on `EntityState.Modified` entries:** `StandaloneTenantSaveChangesInterceptor.EnforceEntityScopingCaps` skipped `Country`, `CountryCode`, `IsoCountryCode`, `StudyPhase`, and `Phase` properties on `EntityState.Modified` entries when `!prop.IsModified`, allowing bulk status transitions such as `StartupGreenlightApplicationService.BatchCertifyCountrySitesAsync` to mutate pre-existing out-of-scope records.
3. **Standalone row-count caps and concurrent races:** `ExecutionDbContext` did not enforce `TenantScopingCaps.ParticipantCount` on `ClinicalSubject` rows (including decentralized/siteless subjects where `SiteId` is `null`), and `CtmsDbContext` did not enforce `TenantScopingCaps.SiteCount` across distinct tenant site identifiers (`SiteId` and `SiteCode`). Without transaction-level serialization, concurrent enrollments or site-milestone writes could also race past contracted counts.
4. **Effectivity country scope defense in depth:** `KernelCommandPipeline.CheckSubscriptionScopingCapsAsync` checked study-duration horizons on `DeclareEffectivity` commands (`PRD-SYS-004`) but did not verify `DeclareEffectivity.Scope.Country` against `SubscriptionScoping.Countries`.

## 2. Decision Drivers & Constraints

- **Fail-Closed Commercial & Tenant Guardrails (`PRD-SYS-001`, `PRD-SYS-192`):** Oversized, unseekable, or malformed JSON mutation bodies on scoped tenants must never bypass country or phase enforcement.
- **Architectural Boundary (`K-XS-2`):** Standalone services (`apps/execution`, `apps/ctms`, `packages/database`, `packages/security`) must enforce `TenantScopingCaps` exclusively from the gateway-signed principal or `ITenantScope.BindScoping` without querying `kernel.subscription_periods`.
- **Binary Upload Preservation:** Non-JSON binary streams such as DICOM (`application/dicom`, `multipart/related`) on `/api/v1/imaging` must stream unimpeded without JSON buffering unless a JSON media type (`application/json`, `text/json`, `*+json`) is declared.
- **Regulated Read & Closeout Exemptions:** Safe `GET`/`HEAD` reads, regulated `etmf_document:export` archives, and `[AllowExpiredTenantWrite]` closeout routes must remain exempt.
- **Concurrency Safety on PostgreSQL 18:** Standalone participant and site count checks must serialize concurrent writers per tenant without cross-tenant lock contention.

## 3. Options Considered

### Option 1: Endpoint-Bounded Recursive JSON Inspection + Advisory-Locked SaveChanges Row Caps + Kernel Effectivity Check (Selected)

- **Overview:**
  - Update `SubscriptionScopingGuardMiddleware` to inspect only JSON media types (`application/json`, `text/json`, `*+json`), resolve the active endpoint's request body limit (`IRequestSizeLimitMetadata` / `IHttpMaxRequestBodySizeFeature`, defaulting to 30 MB), buffer up to `maxBytes + 1` in pooled chunks, recurse through nested objects, arrays, USDM `Code`/`AliasCode` decode nodes, and embedded JSON strings, and fail closed with `403 K.Commercial.ScopingCapExceeded` on buffering/limit/parse failures.
  - Update `StandaloneTenantSaveChangesInterceptor.EnforceEntityScopingCaps` to validate current or original `Country`, `CountryCode`, `IsoCountryCode`, `StudyPhase`, and `Phase` scalar values on both `Added` and `Modified` entries regardless of `prop.IsModified`.
  - Enforce serialized per-tenant row caps in `StandaloneTenantSaveChangesInterceptor` (wrapped in an ambient or `CadenceTransactions.ExecuteSaveChangesInTransactionAsync` transaction on `ExecutionDbContext` and `CtmsDbContext`) using `pg_advisory_xact_lock(hashtext(tenant_id), hashtext(domain))` on Npgsql before counting `ClinicalSubject` rows against `ParticipantCount` and distinct operational CTMS site identifiers (`SiteId` / `SiteCode`) against `SiteCount`.
  - Validate `DeclareEffectivity.Scope.Country` against `SubscriptionScoping.Countries` in `KernelCommandPipeline.CheckSubscriptionScopingCapsAsync`.
- **Pros:**
  - Satisfies `PRD-SYS-001`, `PRD-SYS-004`, and `PRD-SYS-192` across all 20 `/api/v1/<surface>` backend surfaces.
  - Preserves `K-XS-2` by keeping standalone services decoupled from kernel persistence.
  - Eliminates concurrent TOCTOU enrollment and site-creation races on PostgreSQL via transaction-scoped advisory locks keyed per tenant and cap domain.
  - Leaves binary DICOM/multipart streams untouched.
- **Cons:**
  - Adds bounded pooled buffering for JSON requests on scoped tenants and a single parameterized `UNION` count query when adding/modifying CTMS site-bearing rows or enrolling subjects.

### Option 2: Fixed 64 KiB Cap with Optimistic Post-Commit Reconciliation

- **Overview:** Reject any JSON body above 64 KiB and reconcile participant/site counts asynchronously after commit.
- **Pros:**
  - Avoids advisory locks during `SaveChangesAsync`.
- **Cons:**
  - Breaks legitimate multi-hundred-kilobyte USDM protocol imports within contracted scopes and permits transient GxP record creation past contracted `ParticipantCount` and `SiteCount` caps.

## 4. Decision Outcome

- **Chosen Option:** Option 1
- **Justification:** Option 1 closes every identified bypass fail-closed at both the HTTP edge and EF Core / Kernel persistence layers while honoring endpoint upload limits, binary DICOM streaming, regulated closeout/export exemptions, and `K-XS-2` service autonomy.

## 5. Consequences & Trade-offs

- **Positive Impact:** Oversized or nested JSON payloads cannot smuggle uncontracted countries or phases; pre-existing out-of-scope entities cannot be mutated via status-only updates; concurrent standalone enrollments and CTMS site creations serialize cleanly per tenant; and kernel `DeclareEffectivity` commands enforce country caps alongside duration caps.
- **Negative Impact / Technical Debt:** `ExecutionDbContext.SaveChangesAsync` and `CtmsDbContext.SaveChangesAsync` open an execution-strategy transaction when no ambient transaction exists so `pg_advisory_xact_lock` is held through commit.
- **Mitigation Strategy:** Reuse `CadenceTransactions.ExecuteSaveChangesInTransactionAsync` (`clearChangeTrackerOnRetry: false`) when `CurrentTransaction` is null, and verify concurrent race serialization against PostgreSQL 18 (`cadence_app`, `NOSUPERUSER NOBYPASSRLS`).

## 6. Implementation & Verification

- **Affected Repositories / Services:**
  - `packages/security/src/Authentication/SubscriptionScopingGuardMiddleware.cs`
  - `packages/database/src/Tenancy/StandaloneTenantSaveChangesInterceptor.cs`
  - `packages/database/src/Tenancy/ICurrentTenantAccessor.cs`
  - `packages/database/src/CadenceTransactions.cs`
  - `apps/execution/src/Infrastructure/Persistence/ExecutionDbContext.cs`
  - `apps/ctms/src/Infrastructure/Persistence/CtmsDbContext.cs`
  - `packages/kernel/src/Cadence.Kernel.Application/Commands/KernelCommandPipeline.cs`
- **Verification Plan:**
  - Unit tests in `CadenceSecurityUnitTests`, `ExpiredSubscriptionStandaloneServicesTests` (all 20 backend surfaces + end-to-end verification harness), and `CommercialAndOnboardingUnitTests`.
  - PostgreSQL 18 integration tests in `StandaloneScopingRowCapsPostgresTests` verifying `pg_advisory_xact_lock` serialization under concurrent `Task.WhenAll` bursts.
  - Architecture boundary suite (`Cadence.ArchitectureTests`, `K-XS-2`) and `./bin/cadence check` quality gates.

## Amendment (2026-12-01)

Require the same fail-closed request and SQL scope checks under actual runtime roles. The target schema architecture follows the product boundary restrictions.

See the [Product Taxonomy and Branding ADR](../platform/2026-12-01-product-taxonomy-and-branding.md) for target ownership and migration sequencing.
