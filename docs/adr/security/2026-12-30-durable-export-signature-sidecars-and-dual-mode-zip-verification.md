# ADR-SECURITY-20261230-durable-export-signature-sidecars-and-dual-mode-zip-verification: Durable Export Signature Sidecars and Dual-Mode ZIP Archive Verification

- **ID:** ADR-SECURITY-20261230-durable-export-signature-sidecars-and-dual-mode-zip-verification
- **Date:** 2026-12-30
- **Last-Revised:** 2026-12-30
- **Status:** Accepted
- **Category:** security
- **Scope:** Core, Workspace
- **GxP-Impact:** 21 CFR Part 11, Blinding/RLS, Data Integrity
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-2455, ADR-KERNEL-20261209-version-bound-signature-linkage-and-export-manifestation, ADR-SECURITY-20261212-asymmetric-audit-checkpoints-and-unified-legal-hold-guard
- **Enforced-By:** tests/Cadence.UnitTests/Kernel/ExportSignatureSidecarAndDualModeZipTests.cs, tests/Cadence.IntegrationTests/Kernel/ExportSignatureSidecarPostgresTests.cs
- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

Following deterministic study ZIP exports (`embedManifestSignature: false`) under `PRD-SYS-001`, `CORE-NFR-710`, and `PLAT-NFR-702`, two integrity and durability gaps remained:

1. **Volatile In-Memory Sidecar Storage:** Detached study export signature sidecars were held only in process memory (`KernelExportSignatureSidecarStore.Shared`), causing `GET /api/v1/kernel/studies/{studyRef}/exports/{versionId}/signature` to lose sidecar provenance across host restarts or multi-instance deployments.
2. **Detached ZIP Verification Parity:** `AsymmetricProtectedExportVerifier.VerifyZipArchive`, `POST /api/v1/kernel/exports/verify`, and offline `cadence verify-export` only supported legacy ZIP archives containing an embedded `manifest.sig.json` entry, rejecting deterministic study ZIPs verified alongside their detached `.sig.json` sidecar envelope.

## 2. Decision Drivers & Constraints

- **GxP Immutability & Tenant Isolation (`PRD-SYS-001`, `K-XS-2`):** Persisted export signature sidecars must be insert-only (PostgreSQL `UPDATE`/`DELETE` guards), tenant-isolated via forced Row-Level Security (`EnableTenantIsolation`), and timestamped exclusively via `IClock`.
- **Deterministic Archive Bytes:** Study ZIP exports (`sas_bundle`, `r_bundle`, `study_archive`) must keep `embedManifestSignature: false` so identical study cuts produce byte-identical archives with stable SHA-256 digests.
- **Backward Compatibility & Tamper Rejection:** Dual-mode ZIP verification must verify detached-envelope signatures over raw ZIP bytes plus every `manifest.json` member SHA-256 (rejecting unlisted or tampered members) while preserving legacy embedded-signature verification unchanged.

## 3. Options Considered

### Option 1: Durable PostgreSQL Sidecar Store + Dual-Mode ZIP Verifier (Selected)

- **Overview:** Define `IExportSignatureSidecarStore` (`K-XS-2` port) backed by `kernel.export_signature_sidecars` with forced tenant RLS and insert-only triggers, and add detached-envelope `VerifyZipArchive` overloads across `Cadence.Security.Exports`, `KernelExportVerificationEndpoints`, `CliExportVerifier`, and Workspace UI.
- **Pros:**
  - Survives host restarts and scales across replicas without mutating deterministic ZIP bytes.
  - Provides identical cryptographic verification across online API and offline CLI.
  - Preserves legacy embedded-signature ZIP verification with zero breaking changes.
- **Cons:**
  - Adds a new immutable Kernel table (`kernel.export_signature_sidecars`) and migration.

### Option 2: Re-Embed `manifest.sig.json` Inside Study ZIP Archives

- **Overview:** Revert `embedManifestSignature: false` so signatures live inside the ZIP.
- **Pros:**
  - No sidecar persistence table needed.
- **Cons:**
  - Breaks byte-level determinism of study ZIP exports because signature timestamps/nonces change on each generation.

## 4. Decision Outcome

- **Chosen Option:** Option 1
- **Justification:** Option 1 preserves deterministic ZIP archives while closing restart durability and online/offline detached-sidecar verification parity under `CORE-NFR-710` and `PLAT-NFR-702`.

1. **Durable Sidecar Store (`kernel.export_signature_sidecars`):**
   - `IExportSignatureSidecarStore` (`StoreAsync`, `TryGetAsync`) is defined in `Cadence.Kernel.Abstractions` and implemented by `PostgresExportSignatureSidecarStore` using idempotent `ON CONFLICT (tenant_id, study_id, artifact_version_id) DO NOTHING`, `IClock`, and transaction-local `cadence.tenant_id`.
   - EF Core migration `AddExportSignatureSidecars` enforces `EnableTenantIsolation` (forced RLS) and `CreateInsertOnlyGuards` (`UPDATE`/`DELETE` triggers).
2. **Dual-Mode ZIP Archive Verification:**
   - `AsymmetricProtectedExportVerifier` / `AsymmetricProtectedExportVerifier.Detached.cs` hashes raw ZIP bytes, verifies the detached `ExportSignatureEnvelope` and `PayloadSha256`, validates `manifest.json` and every listed member SHA-256, and rejects unlisted entries.
   - `KernelExportVerificationEndpoints.VerifyAsync` accepts `zip_archive_base64` + `envelope` for dual-mode verification while still rejecting `zip_archive_base64` + `payload_base64` and `payload_base64` without `envelope`.
   - `CliExportVerifier.VerifyFile` routes `--metadata <sig.json>` on ZIP files (`.zip` or `PK\x03\x04` magic bytes) to dual-mode `VerifyZipArchive`.
3. **Workspace UI Export Provenance:**
   - `ExportsSection.vue` and `ExportOutcomeBanner.vue` capture `x-export-version-id` and expose a WCAG 2.2 AA `"Download signature (.sig.json)"` action backed by `GET /api/v1/kernel/studies/{studyRef}/exports/{versionId}/signature`.

## 5. Consequences & Trade-offs

- **Positive Impact:** Study export signatures are durably retrievable across restarts under forced PostgreSQL RLS, and both online and offline verifiers validate detached sidecars over deterministic ZIPs.
- **Negative Impact / Technical Debt:** Operators verifying deterministic ZIPs offline must retain both the `.zip` archive and its `.sig.json` sidecar file.
- **Mitigation Strategy:** Workspace surfaces the `Export Version ID` and one-click `.sig.json` download alongside the export outcome banner, and `kernel.export_signature_sidecars` retains the sidecar durably for re-download.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `packages/kernel/src/Cadence.Kernel.Abstractions`, `packages/kernel/src/Cadence.Kernel.Persistence`, `packages/security`, `packages/cli`, `apps/kernel-api`, `apps/web`, `docs/schema/kernel.md`.
- **Verification Plan:** Verified via `tests/Cadence.UnitTests/Kernel/ExportSignatureSidecarAndDualModeZipTests.cs`, `tests/Cadence.IntegrationTests/Kernel/ExportSignatureSidecarPostgresTests.cs` (live PostgreSQL 18 RLS, insert-only triggers, and host-restart durability), `apps/web/tests/views/StudyCanvasLocksAndExports.spec.ts`, and `cadence check`.
