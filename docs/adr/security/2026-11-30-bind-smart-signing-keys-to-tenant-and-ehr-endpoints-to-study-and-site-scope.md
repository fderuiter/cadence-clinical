# ADR-SECURITY-20261130-bind-smart-signing-keys-to-tenant-and-ehr-endpoints-to-study-and-site-scope: Bind SMART signing keys to tenant and EHR endpoints to study and site scope

- **ID:** ADR-SECURITY-20261130-bind-smart-signing-keys-to-tenant-and-ehr-endpoints-to-study-and-site-scope
- **Date:** 2026-11-30
- **Last-Revised:** 2026-12-01
- **Status:** Amended
- **Category:** security
- **Scope:** Core, Folio, Beacon
- **GxP-Impact:** Blinding/RLS
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** ADR-2517
- **Related-ADRs:** ADR-PLATFORM-20261201-product-taxonomy-and-branding
- **Enforced-By:** Scheduled: Phase 5

> [!NOTE]
> The 2026-12-01 amendment below governs target implementation. Earlier sections record the original decision and its implementation context.

- **Authors:** @fderuiter
- **Deciders:** @fderuiter
- **Requirements:** PRD-SYS-001, PRD-SYS-053, PRD-ESR-001

---

## 1. Context & Problem Statement

Following `ADR-2517`, `apps/interop` signs SMART Backend Services client assertions (`POST /api/v1/interop/esource/smart/assertion`) and verifies them (`POST /api/v1/interop/esource/smart/verify`) exclusively using server-side RSA private keys named by an `EhrEndpointRecord.SigningKeyRef`, rather than accepting private keys in request payloads.

However, two scope gaps remained in the `apps/interop` eSource endpoint and SMART signing surface:

1. `ConfigurationSmartSigningKeys.TryGetPrivateKey` (`apps/interop/src/Infrastructure/Security/SmartSigningKeys.cs`) resolved `SmartSigningKeys:<keyRef>` globally without binding lookup to the caller's verified workspace tenant (`Principal.TenantId`), allowing a caller in another tenant to register an `EhrEndpointRecord` naming a foreign tenant's `SigningKeyRef` and mint RS384 assertions with caller-chosen `ClientId`, `TokenUrl`, and `SigningKeyId` claims.
2. `EhrEndpointRecord` (`apps/interop/src/Domain/InteropEntities.cs`) lacked `StudyId` and optional `SiteId` ownership fields, and `EsourceIngestionService` (`ListEhrEndpointsAsync`, `RegisterEhrEndpointAsync`, `GenerateClientAssertionAsync`, `VerifyClientAssertionAsync`) did not enforce `ClinicalScopeGuard` tenant, study, and site scope checks. In addition, `GenerateClientAssertionAsync` disposed per-call `RSA` instances while leaving `SigningCredentials` signature-provider caching enabled.

## 2. Decision Drivers & Constraints

- **Fail-Closed Tenant Key Isolation (`ADR-2256`, `ADR-2517`, `PRD-SYS-001`):** Private signing keys configured for SMART Backend Services must be partitioned by verified workspace tenant (`SmartSigningKeys:<tenantId>:<keyRef>`), rejecting blank, malformed, or section-delimiter-injecting tenant identifiers fail-closed.
- **Least-Privilege Study and Site Ownership (`ADR-2516`, `PRD-SYS-053`, `PRD-ESR-001`):** Every `EhrEndpointRecord` must belong to a specific `StudyId` and an optional `SiteId` (`null` for study-wide endpoints). Endpoint registration, listing, and assertion minting/verification must enforce caller study and site scope while keeping study-wide (`SiteId == null`) endpoints accessible to assigned site staff in that study.
- **Disposed-Key Safety Under Repeated Signing (`ADR-2517`):** Disposing per-call `RSA` instances in `using (rsa)` blocks must never leave cached `SignatureProvider` instances referencing disposed keys across repeated assertion calls.

## 3. Options Considered

### Option 1: Tenant-Partitioned `ISmartSigningKeys` and Study/Site-Scoped `EhrEndpointRecord` (Selected)

- **Overview:** Require `tenantId` in `ISmartSigningKeys.TryGetPrivateKey` and resolve PEM keys only from `SmartSigningKeys:<tenantId>:<keyRef>` (`SmartSigningKeys__<tenantId>__<keyRef>`); add indexed `StudyId` (required) and `SiteId` (nullable) columns to `ehr_endpoints` (`AddEhrEndpointStudyAndSiteScope`); extend `ClinicalScopeGuard.NarrowToScope` with an opt-in `allowUnassignedSiteForScopedCaller` flag for study-wide rows; enforce `ClinicalScopeGuard.RequireTenant`, `RequireStudyAndOptionalSite`, and `NarrowToScope` across all EHR endpoint and SMART routes (returning `404` when minting or verifying an out-of-scope endpoint); and set `CryptoProviderFactory = new CryptoProviderFactory { CacheSignatureProviders = false }` when signing and verifying assertions.
- **Pros:**
  - Prevents cross-tenant signing key references from resolving (`422 Unprocessable Entity`) and fails closed on missing or invalid tenant identifiers.
  - Enforces study and site isolation on EHR endpoint registration (`403`), listing (filtered via `NarrowToScope`), and SMART assertion generation/verification (`404` outside study/site scope), while allowing assigned site staff to list and use study-wide (`SiteId == null`) endpoints in their assigned study.
  - Preserves `ADR-2517` RS384 claims, 2048-bit RSA key minimums, and 300-second maximum assertion lifetimes while eliminating `ObjectDisposedException` under repeated signing.
- **Cons:**
  - Requires updating SMART key environment variable names to `SmartSigningKeys__<tenantId>__<ref>` and applying an `InteropDbContext` schema migration.

### Option 2: Store Tenant Prefix Inside `SigningKeyRef` Without Changing `ISmartSigningKeys`

- **Overview:** Prefix `SigningKeyRef` values on endpoint registration with the caller's tenant code while keeping `ISmartSigningKeys.TryGetPrivateKey(string? keyRef, ...)` unscoped.
- **Pros:**
  - Avoids changing the `ISmartSigningKeys` interface signature.
- **Cons:**
  - Leaves `ISmartSigningKeys` unsafe by construction if any future caller passes an unprefixed `SigningKeyRef`, and does not address study or site scoping on `EhrEndpointRecord`.

## 4. Decision Outcome

- **Chosen Option:** Option 1
- **Justification:** Requiring a verified `tenantId` directly on `ISmartSigningKeys.TryGetPrivateKey` makes cross-tenant key access impossible at the secret-provider boundary, while persisting `StudyId` and optional `SiteId` on `EhrEndpointRecord` brings EHR endpoint and SMART assertion routes into full parity with `ClinicalScopeGuard` (`ADR-2516`, `ADR-2661`).

## 5. Consequences & Trade-offs

- **Positive Impact:** Eliminates cross-tenant SMART assertion signing and cross-study/cross-site EHR endpoint enumeration or assertion minting, while keeping study-wide EHR endpoints usable by assigned site staff and safe across repeated signing operations.
- **Negative Impact / Technical Debt:** Adds `StudyId` and `SiteId` string scope properties on `EhrEndpointRecord` and `EhrEndpointCreateRequest` in `Cadence.Apps.Interop` until Interop eSource entities adopt typed kernel identifiers (`#4781`).
- **Mitigation Strategy:** Recorded in `Cadence.Apps.Interop.baseline.txt` and covered by unit, HTTP pipeline, and architecture boundary tests.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `apps/interop`, `packages/security`, `apps/web/src/api/generated/interop.ts`, `docs/ENVIRONMENT_VARIABLES.md`, `docs/openapi/`, `docs/schema/interop.md`, `docs/adr/security/`.
- **Verification Plan:** Execute `EsourceReconciliationTests` and `CadenceSecurityUnitTests` (covering cross-tenant `422` key denial, invalid tenant IDs, cross-study/site list narrowing, cross-study/site `404` assertion responses, study-wide `SiteId == null` access, and repeated signing), `Cadence.ArchitectureTests`, `cadence migrations verify interop`, `pnpm typecheck`, and `pnpm cadence check`.

## Amendment (2026-12-01)

Preserve tenant-bound signing material and study/site-bound EHR scope through authorized product contracts and product-specific routes.

See the [Product Taxonomy and Branding ADR](../platform/2026-12-01-product-taxonomy-and-branding.md) for target ownership and migration sequencing.
