# ADR-KERNEL-20261209-version-bound-signature-linkage-and-export-manifestation: Version-Bound Electronic Signature Linkage and Export Manifestation

- **ID:** ADR-KERNEL-20261209-version-bound-signature-linkage-and-export-manifestation
- **Date:** 2026-12-09
- **Last-Revised:** 2026-12-09
- **Status:** Accepted
- **Category:** kernel
- **Scope:** Core
- **GxP-Impact:** 21 CFR Part 11, Data Integrity
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-2481, ADR-2664
- **Enforced-By:** tests/Cadence.UnitTests/Kernel/Bc06EvidenceAndSignatureTests.cs
- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

`CORE-FEAT-745` and `CORE-AMB-712` require that electronic signatures (`Attestation`) bind unambiguously to the exact clinical record version that was signed, remain linked to that historical version after subsequent amendments create newer versions, and manifest that version linkage in human- and machine-readable clinical exports (Casebook JSON, HTML, PDF, and CDISC ODM v1.3.2 XML).

## 2. Decision Drivers & Constraints

- **21 CFR 11.70 Signature/Record Linking:** Electronic signatures must be permanently linked to their respective electronic record versions so an amendment can never silently inherit or overwrite a prior version's signature.
- **Backward Compatibility:** Pre-existing attestations without a recorded `TargetVersion` must continue to verify and export cleanly.
- **Export Parity:** Casebook JSON/HTML/PDF and CDISC ODM XML exports must surface the versioned `NodeRef` (`<kind>:<id>@<version>`) consistently.

## 3. Options Considered

### Option 1: Link signatures only by `(TargetKind, TargetId, TargetContentHash)` without storing `TargetVersion`

- **Pros:** No schema change on `kernel.attestations`.
- **Cons:** Exports cannot distinguish `@1` vs `@2` without reconstructing historical content hashes, and ODM XML grouping collapses signatures across amendments.

### Option 2: Persist `TargetVersion` on `Attestation` and manifest `@<version>` across Casebook and ODM XML exports (Selected)

- **Pros:** Guarantees explicit version-bound linkage across amendments, rejects version mismatches in `Attestation.Mismatch(...)`, and surfaces `TargetRef` (`kind:id@version`) and `cadence:TargetVersion` in exports.
- **Cons:** Adds nullable `target_version` (`bigint`) and index `(tenant_id, target_kind, target_id, target_version)` to `kernel.attestations`.

## 4. Decision Outcome

1. **Version-Bound Attestation Model (`CORE-FEAT-745`, `CORE-AMB-712`):**
   - `AttestationTarget` carries an optional `long? Version = null`.
   - `Attestation` persists `TargetVersion` and checks `TargetVersion != target.Version` inside `Attestation.Mismatch(...)`, ensuring a signature created on version `1` never satisfies version `2` even under identical content hashes.
   - Amending a clinical record creates a new aggregate version while leaving prior-version attestations intact and permanently linked to their original `TargetVersion`.
2. **Export Manifestation:**
   - `ExportAttestationSnapshot` carries `TargetVersion` populated directly from `kernel.attestations`.
   - `KernelExportStreamer` projects `TargetRef` using `new NodeRef(a.TargetKind, a.TargetId, a.TargetVersion).ToString()` (emitting `@<version>` when present) across Casebook JSON, HTML, PDF, and ODM XML (`cadence:TargetRef`).
   - Study ODM XML groups attestations by `(TargetId, TargetVersion)` and emits `cadence:TargetRef` and `cadence:TargetVersion` attributes on `<Signature>` elements.

## 5. Consequences & Trade-offs

- **Positive Impact:** Makes signature-to-version linkage independently readable in every clinical export format and verifiable across amendments and restores (`PRD-SYS-001`).
- **Trade-off:** Callers signing versioned aggregates should pass `Version` on `AttestationTarget` so new signatures always capture explicit version linkage.

## 6. Implementation & Verification

- **Implementation:** `AttestationTarget.cs`, `Attestation.cs`, `ProtocolConfigurations.cs`, `IKernelExportReader.cs`, `KernelExportReader.cs`, `KernelExportStreamer.cs`, and EF Core migration `20261209215722_AddBc06EvidenceSignaturesAndNotifications`.
- **Verification:** `tests/Cadence.UnitTests/Kernel/Bc06EvidenceAndSignatureTests.cs` verifies version-bound signature mismatch rejection, preservation across amendments, and `@<version>` manifestation in Casebook and CDISC ODM XML exports.
