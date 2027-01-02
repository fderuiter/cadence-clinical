# ADR-PLATFORM-20270102-canonical-kernel-first-enrollment-authority: Canonical Kernel-First Enrollment Authority, Legacy Core Backfill, and Split-Host Fail-Closed Guard

- **ID:** ADR-PLATFORM-20270102-canonical-kernel-first-enrollment-authority
- **Date:** 2027-01-02
- **Last-Revised:** 2027-01-02
- **Status:** Accepted
- **Category:** platform
- **Scope:** Cross-Cutting
- **GxP-Impact:** 21 CFR Part 11, ICH E6(R3), Blinding/RLS, Data Integrity
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** ADR-PLATFORM-20261202-gxp-product-audited-write-transaction
- **Related-ADRs:** ADR-107, ADR-2453, ADR-PLATFORM-20261204-folio-ecrf-kernel-module-boundary
- **Enforced-By:** tests/Cadence.IntegrationTests/PlatformHost/PlatformHostKernelEnrollmentE2EPostgresTests.cs, tests/Cadence.IntegrationTests/PlatformHost/PlatformHostLegacyEnrollmentMigrationPostgresTests.cs, tests/Cadence.UnitTests/PlatformHost/PlatformHostKernelWiringTests.cs, tests/architecture/Cadence.Architecture.Tests.csproj
- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

Prior to this decision, `Cadence.Platform.Host` registered `PostgresGxPEnrollmentService` (via `AddCoreGxPDurableAuthority`) persisting enrollments in `core.enrollments` and sequencing numbers in `core.study_enrollment_sequences`, while the Clinical Kernel and `Cadence.Products.Folio.Ecrf` read and wrote canonical enrollments in `kernel.enrollments`.

This split-brain created three operational and compliance defects (`PRD-SYS-001`, `FOLI-FEAT-704`, `FOLI-FEAT-719`, `FOLI-FEAT-722`, `FOLI-NFR-701`, `FOLI-NFR-710`):

1. **Disconnected eCRF execution and lock readiness:** Subjects screened via Folio (`POST /api/v1/folio/subjects/screen`) did not exist in `kernel.enrollments`, causing `Cadence.Products.Folio.Ecrf` (`POST /api/v1/execution/forms`) to fail with `CollectionErrors.EnrollmentUnknown` and splitting `ASSURE.SCREENING_ENROLLMENTS` counts.
2. **Legacy data stranding on upgrade:** Simply replacing `PostgresGxPEnrollmentService` with `KernelGxPEnrollmentService` on an upgraded database would strand existing `core.enrollments` rows (dropping them from Folio subject lists, answering `404` on status changes, and restarting `kernel.enrollments` numbering at `1`, colliding with immutable numbers relied upon by targeted SDV sampling per ADR 2026-07-30).
3. **Topology-dependent dual source of truth:** Leaving `PostgresGxPEnrollmentService` active when `KERNEL_SERVICE_URL` is configured on `Cadence.Platform.Host` would silently write to `core.enrollments` in split-host deployments while local-kernel deployments write to `kernel.enrollments`.

## 2. Decision Drivers & Constraints

- **Single Canonical Source of Truth (`K-TRUTH-1`, `PRD-SYS-001`):** `kernel.enrollments` is the sole authoritative store for participant enrollments across all topologies.
- **Immutable Gap-Free Enrollment Numbers (`ADR-2026-07-30`, `K-ENR`):** Existing enrollment numbers assigned in `core.enrollments` must remain intact and new enrollments must continue numbering from `MAX(enrollment_number) + 1`.
- **Zero Cross-Schema SQL Joins & Forced Tenant RLS (`PLAT-UNIQUE-001`, `ADR-2250`, `K-ID-2`):** Migration reads `core.enrollments` through `CoreAuthorityDbContext` under `ITenantScope` and writes `kernel.*` strictly through `KernelTenantDbContextFactory` per tenant without disabling RLS or triggers (`trg_enrollments_lifecycle`).
- **Fail-Closed Split-Host Topology (`K-AUTH-1`, `K-SCOPE-1`):** Split-host `Platform.Host` deployments with `KERNEL_SERVICE_URL` configured must never silently fall back to `core.enrollments`.

## 3. Options Considered

### Option 1: Keep dual-read fallback to `core.enrollments` indefinitely

- **Overview:** Read `kernel.enrollments` first and fall back to `core.enrollments` on misses.
- **Cons:**
  - ❌ Leaves two active enrollment stores in production, complicating `Folio.Ecrf` (`kernel.enrollments`-only) and `NextEnrollmentNumberAsync` uniqueness guarantees.
  - ❌ Legacy subjects still cannot open `Folio.Ecrf` forms until migrated into `kernel.enrollments`.

### Option 2: Canonical `kernel.enrollments` authority with idempotent startup backfill and fail-closed split-host guard (Selected)

- **Overview:** Make `kernel.enrollments` the single canonical enrollment store via `KernelGxPEnrollmentService` + `IKernelEnrollmentReader`; run an idempotent startup backfill (`CoreToKernelEnrollmentBackfillHostedService` + `IKernelLegacyEnrollmentMigrator`) migrating legacy `core.enrollments` rows into `kernel.participants`, `kernel.enrollments`, and `kernel.enrollment_status_periods` while replaying `trg_enrollments_lifecycle` transitions and preserving immutable `enrollment_number` values; and replace `IGxPEnrollmentService` with `RemoteKernelEnrollmentUnavailableService` whenever `KERNEL_SERVICE_URL` is configured on `Platform.Host`.
- **Pros:**
  - ✅ Single canonical enrollment store (`kernel.enrollments`) across Folio, Folio.Ecrf, Core, Assure, and Beacon.
  - ✅ Existing `core.enrollments` subjects remain visible, transitionable, eCRF-eligible, and preserve immutable enrollment numbers with contiguous numbering (`MAX + 1`).
  - ✅ Zero cross-schema SQL joins, forced Tenant RLS preserved, and no silent split-brain fallback on `KERNEL_SERVICE_URL` hosts.

## 4. Decision Outcome

- **Chosen Option:** Option 2
- **Key Architectural Contracts:**
  - `kernel.enrollments` is the canonical authoritative enrollment store across all topologies (`K-TRUTH-1`).
  - `IKernelEnrollmentReader` (`Cadence.Kernel.Abstractions`) and `KernelEnrollmentReader` (`Cadence.Kernel.Persistence`) provide tenant-RLS read-only access strictly within the `kernel` schema.
  - `IKernelLegacyEnrollmentMigrator` (`Cadence.Kernel.Abstractions`), `KernelLegacyEnrollmentMigrator` (`Cadence.Kernel.Persistence`), and `CoreToKernelEnrollmentBackfillHostedService` (`Cadence.Platform.Host`) idempotently migrate legacy `core.enrollments` rows into `kernel.enrollments` on local-kernel startup without cross-schema SQL joins or trigger bypasses.
  - `RemoteKernelEnrollmentUnavailableService` (`Cadence.Core.GxP`), registered by `KernelHttpBridgesHostCapabilityRegistrar` when `KERNEL_SERVICE_URL` is set, fails closed rather than silently reading or writing `core.enrollments` until a dedicated remote Kernel HTTP enrollment bridge is introduced.

## 5. Consequences & Trade-offs

- **Positive:** Upgraded deployments seamlessly retain all legacy subjects in Folio, allow status transitions and `Folio.Ecrf` form opens on migrated enrollments, and guarantee immutable gap-free numbering continuity. Split-host topologies cannot silently diverge into `core.enrollments`.
- **Trade-offs:** Legacy `Withdrawn` rows in `core.enrollments` that lack a Kernel `withdrawal_attestation_id` are skipped with a warning log rather than forging an unsigned attestation. Split-host `Platform.Host` deployments with `KERNEL_SERVICE_URL` configured must route enrollment operations through the Kernel host directly until an HTTP enrollment bridge is implemented.

## 6. Implementation & Verification

- **Kernel Ports & Migration:** `packages/kernel/src/Cadence.Kernel.Abstractions/Execution/IKernelEnrollmentReader.cs`, `IKernelLegacyEnrollmentMigrator.cs`, `packages/kernel/src/Cadence.Kernel.Persistence/Execution/KernelEnrollmentReader.cs`, `KernelLegacyEnrollmentMigrator.cs`, `ExecutionAndProtocolPersistenceSlice.cs`.
- **Core & Host Wiring:** `platform/core/Cadence.Core.GxP/Execution/KernelGxPEnrollmentService.cs`, `RemoteKernelEnrollmentUnavailableService.cs`, `GxPEnrollmentRecordScopeFilter.cs`, `platform/host/Cadence.Platform.Host/CoreToKernelEnrollmentBackfillHostedService.cs`, `PlatformHostKernelExtensions.cs`, `Capabilities/KernelHttpBridgesHostCapabilityRegistrar.cs`.
- **Verification:** `tests/Cadence.IntegrationTests/PlatformHost/PlatformHostKernelEnrollmentE2EPostgresTests.cs`, `tests/Cadence.IntegrationTests/PlatformHost/PlatformHostLegacyEnrollmentMigrationPostgresTests.cs`, and `tests/Cadence.UnitTests/PlatformHost/PlatformHostKernelWiringTests.cs`.
