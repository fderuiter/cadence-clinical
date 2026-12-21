# ADR-PLATFORM-20261220-blueprint-terminology-registration-lifecycle: Blueprint Terminology Staging and Authoritative Core Kernel Registration Lifecycle

- **ID:** ADR-PLATFORM-20261220-blueprint-terminology-registration-lifecycle
- **Date:** 2026-12-20
- **Last-Revised:** 2026-12-20
- **Status:** Accepted
- **Category:** platform
- **Scope:** Core, Blueprint
- **GxP-Impact:** 21 CFR Part 11, USDM/DDF, Blinding/RLS, Data Integrity
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-PLATFORM-20261220-blueprint-immutable-compilation-artifacts-and-kernel-promotion, ADR-PLATFORM-20261202-gxp-product-audited-write-transaction
- **Enforced-By:** products/blueprint/tests/Cadence.Products.Blueprint.UnitTests/BlueprintTerminologyStagingTests.cs, products/blueprint/tests/Cadence.Products.Blueprint.IntegrationTests/BlueprintTerminologyLifecyclePostgresTests.cs, tests/architecture/Cadence.Architecture.Tests.csproj
- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

Cadence Blueprint compiles USDM v4 and ODM v1.3.2 XML protocols into canonical `CollectionSpecification` artifacts containing `CodeSystemVersionId` references for codelists (`CAD-3347`, linked to `CAD-3262`). Previously, `BlueprintDesignCompilationPipeline` synthesized deterministic RFC 4122 v5 `CodeSystemVersionId` values without resolving existing tenant terminology in Core Kernel or registering new `CodeSystem` and `CodeSystemVersion` packages during promotion. When promoted protocols were subsequently submitted via `SubmitProtocolVersionForReview`, Core Kernel's fail-closed reference validation (`K-SEM-1`) rejected them with `K.Protocol.ReferenceUnknown` (`422`).

## 2. Decision Drivers & Constraints

- **Core Kernel Terminology Ownership (`PRD-SYS-001`, `PRD-SYS-004`, `K-SEM-1`, `K-SEM-2`, `K-TRUTH-1`):** Core Kernel (`packages/kernel`) must remain the sole authoritative owner of `CodeSystem`, `CodeSystemVersion`, and `CodeSystemEntry` persistence, immutability, license enforcement, tenant RLS (`K-SCOPE-1`, `BLUE-NFR-714`), Merkle audit (`K-TX-1`), and fail-closed `K.Protocol.ReferenceUnknown` validation.
- **Read-Only Compile Time & 2+8 Module Boundary (`K-XS-2`, `BLUE-NFR-715`):** Blueprint compilation must never mutate Core Kernel tables or issue cross-schema SQL. Blueprint interacts with Core Kernel exclusively via `IConceptRegistry` and `IKernelCommandSender` in `Cadence.Kernel.Abstractions`.
- **Fail-Closed Conflict Detection & Content-Addressed Identity (`BLUE-NFR-704`):** Standard terminologies (CDISC CT in any compiler-mapped form and all `KnownCodeSystems`: NCI Thesaurus, LOINC, UCUM, SNOMED CT, RxNorm, ICD-10, ICD-11, MedDRA, WHODrug) must resolve strictly to the tenant's registered version in Core Kernel at the exact version named by the protocol and fail closed at compile time if missing, unregistered, or mismatched — never falling back to placeholder `urn:cadence:terminology:protocol-codelists*` staging and never binding unrestricted when a named codelist is absent from the registered version (`422 BLUEPRINT.TERMINOLOGY_UNREGISTERED`) or when enumerated entries are supplied without a codelist code and do not uniquely equal a single registered group (`422 BLUEPRINT.TERMINOLOGY_UNREGISTERED`). The same fail-closed `422 BLUEPRINT.TERMINOLOGY_UNREGISTERED` rule applies when a protocol names a codelist absent from a tenant-registered non-standard system without supplying inline entries. Sponsor-extended standard codelists (extra or modified entries against a registered standard codelist) fail closed with `409 Conflict` (`BLUEPRINT.TERMINOLOGY_CONFLICT`) instructing authors to move extended value sets to a sponsor-local codelist URI. Sponsor-local codelists (any other URI or name, including non-standard `http(s)` URIs) use content-addressed staging (`urn:cadence:terminology:protocol-codelists`) where the canonical entry serialization includes code, display, group, submission value, definition, and sorted synonyms (SHA-256 digest covers all entry fields including synonyms): identical codelists resolve to the same `CodeSystemVersionId`, revised codelists (including synonym edits) produce distinct immutable versions preserving historical interpretation, and any conflicting definition fails closed with `409 Conflict` (`BLUEPRINT.TERMINOLOGY_CONFLICT`).
- **21 CFR Part 11 Promotion Integrity & Auditability (`PRD-SYS-001`):** Terminology registration executes within the Part 11-signed promotion flow (`BlueprintPromotionService.PromoteBuildAsync`) before `CreateProtocolDraft`/`ImportProtocolDraft`, with dual Core Kernel and Blueprint Merkle audit evidence. At compile time, Blueprint records `StagedTerminologySha256` on `BlueprintProtocolBuild` covering the entire `StagedTerminologyJson` payload (including `ReleasedOn` and all descriptor metadata), and migration `20261221034500_AddBlueprintStagedTerminologySha256` backfills existing builds from `StagedTerminologyJson` (temporarily lifting and restoring `FORCE ROW LEVEL SECURITY` on `blueprint_protocol_builds` and `blueprint_compilation_artifacts` inside the migration transaction so `NOSUPERUSER NOBYPASSRLS` schema-owner migration roles backfill all tenant rows). Before dispatching any Core Kernel write command, promotion requires a non-null `StagedTerminologySha256` matching persisted `StagedTerminologyJson` (treating NULL as a mismatch), then recomputes each staged descriptor's SHA-256 digest from its `Entries` (including sorted synonyms) using the compile-time serializer and verifies `Package.Sha256`, `Package.ByteLength`, `VersionLabel` digest-prefix suffix, deterministic `CodeSystemVersionId`, `ReleasedOn <= CompiledAtUtc`, and pinned sponsor-local constants (`SystemUri`, `License == Open`, `SystemName`, `Publisher`, `Package.SourceUri`, `Package.FileName`, `Package.Format`), rejecting any mismatch with `422 Unprocessable Entity` (`BLUEPRINT.ARTIFACT_INTEGRITY_MISMATCH`) with zero side effects.

## 3. Options Considered

### Option 1: Relax Core Kernel `K.Protocol.ReferenceUnknown` validation for Blueprint-promoted protocols

- **Overview:** Allow `SubmitProtocolVersionForReview` to accept unregistered `CodeSystemVersionId` references when a protocol originates from Blueprint.
- **Pros:**
  - Avoids staging terminology descriptors in Blueprint.
- **Cons:**
  - Violates `K-SEM-1` and `K-TRUTH-1`, allowing dangling terminology references into regulated clinical protocols.
  - Breaks downstream provenance and controlled terminology lookup.

### Option 2: Compile-time read-only resolution and immutable staging with promotion-time Core Kernel command registration (Selected)

- **Overview:** Extend `IConceptRegistry` (with default interface methods implemented in `KernelConceptRegistry` under tenant RLS) with `FindCodeSystemAsync` and `GetCodeSystemVersionAsync`. During Blueprint compilation, `BlueprintTerminologyResolutionSession` resolves standard terminologies strictly against the tenant's registered Core Kernel versions at the exact protocol-named version (failing closed with `422 BLUEPRINT.TERMINOLOGY_UNREGISTERED`, `409 BLUEPRINT.TERMINOLOGY_CONFLICT`, or `503 BLUEPRINT.TERMINOLOGY_UNAVAILABLE` without staging a replacement), and stages only sponsor-local codelists as content-addressed SHA-256 packages in `blueprint.blueprint_compilation_artifacts.StagedTerminologyJson` (using the compile date from `IGxPClock` when no `yyyy-MM-dd` release date is provided). During Part 11-signed promotion, `BlueprintPromotionTerminologyRegistrar` first verifies every staged descriptor's recomputed SHA-256 digest, version label suffix, deterministic `CodeSystemVersionId`, and licence class (rejecting mismatches with `422 BLUEPRINT.ARTIFACT_INTEGRITY_MISMATCH` before any write), fails fast with `503 BLUEPRINT.TERMINOLOGY_UNAVAILABLE` if `IConceptRegistry` is absent, then dispatches `RegisterCodeSystem` and `ImportCodeSystemVersion` via `IKernelCommandSender`, verifies exact provenance on pre-existing or concurrent `K.AlreadyExists` outcomes, and records registered `CodeSystemVersionId`s in the `PROMOTE_TO_KERNEL` audit payload.
- **Pros:**
  - Preserves Core Kernel's strict fail-closed `K-SEM-1` validation and single-owner terminology authority without weakening any `K-*` invariant.
  - Keeps compilation read-only toward Core Kernel while guaranteeing immutable staged provenance in `blueprint.blueprint_compilation_artifacts`.
  - Handles idempotent retries, cross-study reuse, concurrent promotions, and revised codelists deterministically.
- **Cons:**
  - Adds `StagedTerminologyJson` persistence to `blueprint.blueprint_compilation_artifacts` and requires promotion callers to hold `code_system.register` / `code_system.import_version` authority when registering new terminology.

## 4. Decision Outcome

- **Chosen Option:** Option 2
- **Justification:** Staging content-addressed terminology descriptors at compile time and registering them through Core Kernel's authoritative `RegisterCodeSystem` / `ImportCodeSystemVersion` command pipeline at promotion time closes the `K.Protocol.ReferenceUnknown` defect while preserving every Core Kernel semantic, isolation, and 21 CFR Part 11 audit guarantee.

## 5. Consequences & Trade-offs

- **Positive Impact:** Both USDM v4 and ODM v1.3.2 protocols compiled and promoted from Blueprint pass Core Kernel `SubmitProtocolVersionForReview` (`K-SEM-1`) with full SHA-256 package provenance, strict fail-closed standard terminology binding, promotion-time staged-artifact integrity verification (`CAD-3348`), idempotent sponsor-local codelist registration, fail-closed conflict detection, and cross-tenant RLS isolation.
- **Approved Trade-off — Partial Failure Recovery (`CAD-3347` / `CAD-3348`):** Because `RegisterCodeSystem` / `ImportCodeSystemVersion` commit in Core Kernel before `CreateProtocolDraft` / `ImportProtocolDraft` executes, correctly registered sponsor-local terminology may remain in Core Kernel if the subsequent protocol draft write fails. This trade-off is explicitly approved: registered `CodeSystemVersion` records are immutable, content-addressed, and tenant-scoped, so leaving a valid registration in Core Kernel preserves audit integrity. On retry, `BlueprintPromotionTerminologyRegistrar` detects and verifies the already-registered `CodeSystem` and `CodeSystemVersion` via `IConceptRegistry` and reuses them without dispatching duplicate Core Kernel write commands or producing duplicate audit events.
- **Negative Impact / Technical Debt:** Pre-existing Blueprint compilation artifacts created prior to migration `20261220232357_AddBlueprintStagedTerminologyJson` default to `"[]"` in `StagedTerminologyJson` and require recompilation if they depend on unregistered inline codelists.
- **Mitigation Strategy:** Promotion fails closed through Core Kernel's existing `K.Protocol.ReferenceUnknown` check if an older artifact references unregistered terminology, ensuring zero silent data integrity degradation.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `packages/kernel/src/Cadence.Kernel.Abstractions`, `packages/kernel/src/Cadence.Kernel.Persistence`, `products/blueprint/Cadence.Products.Blueprint`, `products/blueprint/tests/Cadence.Products.Blueprint.UnitTests`, `products/blueprint/tests/Cadence.Products.Blueprint.IntegrationTests`.
- **Verification Plan:**
  - Unit tests (`BlueprintTerminologyStagingTests`) covering read-only resolution, reuse, conflict detection, deterministic content addressing, and promotion registration command dispatch.
  - Real PostgreSQL integration tests (`BlueprintTerminologyLifecyclePostgresTests`) with `NOSUPERUSER NOBYPASSRLS` role verifying `K.Protocol.ReferenceUnknown` reproduction, USDM + ODM end-to-end compile/promote/submit, existing CT reuse, idempotent retries and concurrent promotions, compile/promotion conflict fail-closed `409`, authorization denial `403`, and cross-tenant RLS isolation.
  - Architecture boundary tests (`Cadence.Architecture.Tests`, `Cadence.ArchitectureTests`), `node scripts/generate-adr-register.mjs --dry-run`, and full Repository Quality & Sentinel Checks.
