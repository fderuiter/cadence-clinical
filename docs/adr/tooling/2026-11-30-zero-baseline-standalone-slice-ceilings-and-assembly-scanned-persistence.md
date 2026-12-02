# ADR-TOOLING-20261130-zero-baseline-standalone-slice-ceilings-and-assembly-scanned-persistence: Zero-Baseline Standalone Slice Ceilings and Assembly-Scanned Persistence

- **ID:** ADR-TOOLING-20261130-zero-baseline-standalone-slice-ceilings-and-assembly-scanned-persistence
- **Date:** 2026-11-30
- **Last-Revised:** 2026-12-01
- **Status:** Accepted
- **Category:** tooling
- **Scope:** Cross-Cutting
- **GxP-Impact:** Data Integrity
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** None
- **Enforced-By:** tests/Cadence.ArchitectureTests/Architecture/PackageFileSizeSentinelTests.cs, tests/Cadence.ArchitectureTests/ArchitectureSentinelTests.PersistenceAndSlices.cs
- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

While `PackageFileSizeSentinelTests` previously enforced a 500 non-empty-line ceiling across `packages/tooling_core`, `packages/cli`, and `packages/compliance`, standalone clinical hosts under `apps/*/src/` and shared libraries under `packages/security/src/` and `packages/deid/src/` remained uncovered. As a result, 20 C# services and static registries grew past 500 non-empty lines (including `KnowledgeCatalogSeeder.cs` at 1,899 non-empty lines, `ReceiptOcrEngine.cs` at 1,316, `DicomIngestionService.cs` at 977, `DevelopmentDemoData.cs` at 805, `PermissionMatrix.cs` at 790, `ClinicalScopeGuard.cs` at 751, `PngReceiptDecoder.cs` at 732, and `TrialOnboardingService.cs` at 729), while 15 standalone `Domain/*Entities.cs` grab-bags and 18 `Infrastructure/Persistence/Configurations/*Configurations.cs` files bundled dozens of aggregates and manual `modelBuilder.ApplyConfiguration(...)` calls per `DbContext`. Parallel feature branches appending SOP seeds, RBAC grants, endpoint handlers, or entity mappings collided at shared bottom-of-file choke points, directly impacting velocity and reviewability under PRD-SYS-001 and PRD-SEC-001.

## 2. Decision Drivers & Constraints

- **Eliminate Shared Merge Hotspots:** Concurrent branches adding domain entities, EF Core configurations, SOP seeds, or RBAC rules must merge cleanly with `git merge-file` without colliding in multi-entity registries or 1,000-line coordinators (PRD-SYS-001).
- **Zero-Exemption 500-Line Ceiling:** Every non-migration C# source file across standalone `apps/*/src/` hosts and non-kernel `packages/*/src/` libraries must stay at or below 500 non-empty lines (`!string.IsNullOrWhiteSpace(line)`) without introducing new exemption lists beyond the two existing CLI declarative registries (`QualityGates.cs` and `CiPlan.cs`).
- **Preserve EF Core Schema, RBAC, and IL Ratchets:** Persistence decomposition and `ApplyConfigurationsFromAssembly` registration must produce zero EF Core model diffs (`Database.HasPendingModelChanges() == false`), preserve 21 CFR Part 11 audit/tenancy configuration ordering, and keep `PermissionMatrix` contract generation and Mono.Cecil IL ratchets intact (PRD-SEC-001).
- **Explicit Scope Boundaries:** Keep `packages/kernel`, `packages/ddf`, `apps/execution/module`, generated EF Core `Migrations/`, and frontend UI code out of scope.

## 3. Options Considered

### Option 1: Cohesive Vertical Slices, Per-Aggregate Persistence Files, Assembly Scanning, and Zero-Baseline Sentinels (Selected)

- **Overview:** Split all oversized standalone host and non-kernel package C# monoliths into cohesive `partial` vertical slice files (`<= 500` non-empty lines), decompose all 15 `*Entities.cs` and multi-mapping configuration files into one file per entity and one `IEntityTypeConfiguration<T>` per file, switch all 15 standalone `*DbContext.cs` classes to `modelBuilder.ApplyConfigurationsFromAssembly(typeof(<Service>DbContext).Assembly)` (retaining explicit `ApplyConfiguration(...)` calls solely for shared `Cadence.Database` tables and parameterized configurations), and enforce zero-baseline sentinels in `Cadence.ArchitectureTests`.
- **Pros:**
  - Satisfies PRD-SYS-001 and PRD-SEC-001 with zero schema drift (`HasPendingModelChanges() == false`) and zero new file-size exemptions.
  - Eliminates manual `DbContext.OnModelCreating` registration conflicts when parallel branches introduce parameterless entity configurations.
  - Preserves public namespaces, DI registrations, frontend `generate-canvas-contracts.js` parsing, and IL call-site ratchets.
- **Cons:**
  - Increases file count across standalone `Domain/` and `Infrastructure/Persistence/Configurations/` directories.

### Option 2: Add Legacy Baseline Exemption Lists and Keep Manual `ApplyConfiguration` Lists

- **Overview:** Record existing >500-line services in a grandfather allowlist and enforce slice ceilings only on net-new files while keeping multi-entity `*Entities.cs` and `*Configurations.cs` files intact.
- **Pros:**
  - Smaller initial diff.
- **Cons:**
  - Leaves the highest-traffic merge hotspots (`KnowledgeCatalogSeeder.cs`, `PermissionMatrix.cs`, `*Entities.cs`, `*Configurations.cs`, and `*DbContext.cs`) unresolved and encourages continued accretion inside grandfathered files.

## 4. Decision Outcome

- **Chosen Option:** Option 1
- **Justification:** Enforcing a true zero-baseline 500-non-empty-line ceiling alongside per-aggregate persistence files and `ApplyConfigurationsFromAssembly` eliminates existing merge hotspots immediately and prevents regression across every standalone `apps/*/src/` host and non-kernel `packages/*/src/` package without compromising PRD-SYS-001 or PRD-SEC-001 invariants.

## 5. Consequences & Trade-offs

- **Positive Impact:** Every non-migration, non-exempt C# file in standalone `apps/*/src/` and non-kernel `packages/*/src/` is at or below 500 non-empty lines; new standalone EF Core configurations are discovered automatically by assembly scanning; and endpoint `DbContext` bans cover all standalone host assemblies (`Cadence.Apps.*`, `Cadence.Modules.Intelligence`, `Cadence.Kernel.Host`).
- **Negative Impact / Technical Debt:** Parameterized `IEntityTypeConfiguration<T>` implementations (such as `IFieldEncryptor` or bitemporal `DbContext`-bound configurations) lack parameterless constructors and therefore remain explicitly registered in `OnModelCreating`.
- **Mitigation Strategy:** `ArchitectureSentinelTests` explicitly verifies both `ApplyConfigurationsFromAssembly` presence, absence of parameterless local `ApplyConfiguration(new ...())` calls, and `Database.HasPendingModelChanges() == false` across all 15 standalone `DbContext` types.

## 6. Implementation & Verification

- **Affected Repositories / Services:** Standalone `apps/*/src/` hosts (`ctms`, `econsent`, `eisf`, `etmf`, `execution`, `fileshare`, `imaging`, `interop`, `kernel-api`, `knowledge`, `notifications`, `org`, `payments`, `quality`, `safety`, `tickets`), `packages/security`, `packages/deid`, `packages/tooling_core`, `tests/Cadence.ArchitectureTests`, and `tests/Cadence.UnitTests`.
- **Verification Plan:** Verified via `PackageFileSizeSentinelTests`, `ArchitectureSentinelTests` (including `StandaloneEndpoints_MustNotDependOn_DbContext`, `StandalonePersistence_MustNotContain_MultiEntityOrMultiConfigurationRegistries`, `StandaloneDbContexts_MustUse_ApplyConfigurationsFromAssembly_WithoutRedundantManualRegistrations`, and `StandaloneDbContexts_MustHave_ZeroPendingEfCoreModelChanges`), 10 `git merge-file` scenarios in `StandaloneSliceAndPersistenceMergeTests`, Native AOT publish of `Cadence.Cli`, and `pnpm cadence check`.
